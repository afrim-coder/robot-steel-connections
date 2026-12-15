using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Fem;

/// <summary>
/// Forces of one bar for one combination, as Robot gives them: the force and moment that the start side
/// puts on the end side, in the bar's local axes (Fx, Fy, Fz in N; Mx, My, Mz in N·mm; Fx positive in
/// compression). Checked on a real model: dMy/dx = Fz and dMz/dx = −Fy.
/// </summary>
/// <param name="X">Local x axis in global axes, start to end.</param>
/// <param name="AtNode">Values at the joint's node.</param>
/// <param name="AtCut">Values where the FEM model is cut.</param>
public sealed record BarCut(bool NodeIsStart, Vec3 X, Vec3 Y, Vec3 Z, double[] AtNode, double[] AtCut);

/// <summary>Loads on the FEM model and what Robot says the column must carry.</summary>
/// <param name="Column">Force and moment of the column on the model at its bottom cut, in FE axes.</param>
public sealed record CapPlateFemLoads(FemLoadCase Case, NodalLoad Column)
{
    /// <param name="pos">Beam part on the side of +x.</param>
    /// <param name="neg">The other part, or null if the beam ends on the column.</param>
    public static CapPlateFemLoads From(string name, BarCut pos, BarCut? neg, BarCut column)
    {
        double to = pos.NodeIsStart ? 1 : -1;
        double length = Math.Sqrt(pos.X.X * pos.X.X + pos.X.Y * pos.X.Y);
        var ex = new Vec3(to * pos.X.X / length, to * pos.X.Y / length, 0);
        var ey = new Vec3(-ex.Y, ex.X, 0);   // z × x

        NodalLoad InFeAxes(BarCut b, Func<int, double> value)
        {
            Vec3 Global(int i) => new(
                value(i) * b.X.X + value(i + 1) * b.Y.X + value(i + 2) * b.Z.X,
                value(i) * b.X.Y + value(i + 1) * b.Y.Y + value(i + 2) * b.Z.Y,
                value(i) * b.X.Z + value(i + 1) * b.Y.Z + value(i + 2) * b.Z.Z);
            static double Dot(Vec3 a, Vec3 c) => a.X * c.X + a.Y * c.Y + a.Z * c.Z;
            Vec3 f = Global(0), m = Global(3);
            return new NodalLoad(Dot(f, ex), Dot(f, ey), f.Z, Dot(m, ex), Dot(m, ey), m.Z);
        }
        // What lies beyond the cut acts on the model: with the node at the start, that is the end side.
        NodalLoad OnModel(BarCut b) => InFeAxes(b, i => (b.NodeIsStart ? -1 : 1) * b.AtCut[i]);
        // The change in shear between node and cut is the line load on that piece.
        NodalLoad Line(BarCut b) => InFeAxes(b, i => i > 2 ? 0 : (b.NodeIsStart ? 1 : -1) * (b.AtCut[i] - b.AtNode[i]));

        return new CapPlateFemLoads(new FemLoadCase(name, neg is null ? NodalLoad.Zero : OnModel(neg), OnModel(pos), LineNeg: neg is null ? null : Line(neg), LinePos: Line(pos)), OnModel(column));
    }
}

/// <summary>Forces in one bolt at the contact plane, N. Tension is positive; shear is along (x) and across (y) the beam.</summary>
public sealed record FemBolt(double X, double Y, double Axial, double ShearX, double ShearY)
{
    public double Shear => Math.Sqrt(ShearX * ShearX + ShearY * ShearY);
}

/// <summary>Result of the last load step within the 5 % strain limit.</summary>
public sealed class CapPlateFemResult
{
    public string CaseName { get; internal set; } = "";
    public CapPlateGeometry Geometry { get; internal set; } = null!;
    public CapPlateMesher.Result Model { get; internal set; } = null!;
    /// <summary>Part of the design load carried within the strain limit; 1 = all of it.</summary>
    public double LoadFactor { get; internal set; }
    public bool FullLoad => LoadFactor > 0.999;
    /// <summary>At full load (or at the last step) the strain went over the limit, or the model gave way.</summary>
    public string StopReason { get; internal set; } = "";
    /// <summary>Displacement per node, mm.</summary>
    public IReadOnlyDictionary<int, Vec3> Displacement { get; internal set; } = null!;
    /// <summary>Highest von Mises stress and equivalent plastic strain in each element.</summary>
    public IReadOnlyDictionary<int, double> Stress { get; internal set; } = null!;
    public IReadOnlyDictionary<int, double> PlasticStrain { get; internal set; } = null!;
    /// <summary>The same per part and node, averaged between the elements. Only for the colours: the largest values come from the elements.</summary>
    public IReadOnlyDictionary<(string Set, int Node), double> NodeStress { get; internal set; } = null!;
    public IReadOnlyDictionary<(string Set, int Node), double> NodePlasticStrain { get; internal set; } = null!;
    private FemSurface? _surface;
    internal FemSurface Surface => _surface ??= new FemSurface(this);
    public double MaxDisplacement { get; internal set; }
    public double MaxStress { get; internal set; }
    public double MaxPlasticStrain { get; internal set; }
    public string MaxStressPart { get; internal set; } = "";
    public string MaxStrainPart { get; internal set; } = "";
    public IReadOnlyList<FemBolt> Bolts { get; internal set; } = null!;
    /// <summary>Bolt forces at every load step up to the last one within the limit.</summary>
    public IReadOnlyList<(double Load, IReadOnlyList<FemBolt> Bolts)> BoltSteps { get; internal set; } = null!;

    /// <summary>Where the beam presses on the cap plate, and how hard (N). Only for runs without friction.</summary>
    public IEnumerable<(Vec3 At, double Force)> Contact() => Model.Mesh.InSet("CONTACT")
        .Select(e => (Model.Mesh.Nodes[e.Nodes[0]], CalculixDeck.GapStiffness * (Displacement[e.Nodes[0]].Z - Displacement[e.Nodes[1]].Z))).Where(c => c.Item2 > 0);
    /// <summary>Upward reaction under the column and Robot's column force at the same load, N.</summary>
    public double ColumnReaction { get; internal set; }
    public double RobotColumnForce { get; internal set; }
    public double EquilibriumError => RobotColumnForce == 0 ? 0 : ColumnReaction / RobotColumnForce - 1;
    public double Seconds { get; internal set; }

    public CheckResult StrainCheck => new("FEM: plastic strain", "EN 1993-1-5 Annex C.8", "εp,max ≤ 5 %",
        $"{MaxPlasticStrain:P2} in the {MaxStrainPart} at {LoadFactor:P0} of the load", MaxPlasticStrain, FemLimits.PlasticStrainLimit, "-", CaseName);
    public CheckResult LoadCheck => new("FEM: load carried", "EN 1993-1-5 Annex C.8", "Load carried within 5 % strain ≥ design load",
        StopReason == "" ? "The full load is carried" : StopReason, 1, LoadFactor, "-", CaseName);
    public NationalAnnex Annex { get; internal set; } = null!;
    /// <summary>The worst bolt for tension, shear and both together. FEM forces already include prying.</summary>
    public IReadOnlyList<(string Name, FemBolt Bolt, CheckResult Check)> BoltChecks
    {
        get
        {
            var r = new BoltResistance(Geometry.Bolt, Geometry.BoltGrade, Annex);
            (string, FemBolt, CheckResult) Worst(string name, Func<FemBolt, CheckResult> check) =>
                Bolts.Select(b => (name, b, check(b))).OrderByDescending(c => c.Item3.Utilization).First();
            return new[]
            {
                Worst("tension", b => r.Tension(Math.Max(0, b.Axial))), Worst("shear", b => r.Shear(b.Shear)),
                Worst("shear + tension", b => r.CombinedShearTension(b.Shear, Math.Max(0, b.Axial))),
            };
        }
    }
    public bool Passes => FullLoad && StrainCheck.Passes && BoltChecks.All(c => c.Check.Passes);
}

/// <summary>Meshes the cap plate connection, runs CalculiX and reads the result.</summary>
public static class CapPlateFem
{
    /// <summary>Cut positions that fit in the bars: beam half length and column length below the plate, mm.</summary>
    public static CapPlateMesher.Options Size(CapPlateMembers m, CapPlateGeometry g, double shortestBeam, double columnLength)
    {
        double beam = Math.Max(2 * m.Beam.H, g.Lp / 2 + m.Beam.H), column = Math.Max(2 * m.Column.H, 200);
        beam = Math.Min(beam, 0.95 * shortestBeam); column = Math.Min(column, 0.95 * columnLength - m.Beam.H / 2 - g.Tp);
        if (beam < g.Lp / 2 + 20 || column < 50) throw new InvalidOperationException("The bars at this node are too short for an FEM model.");
        return new CapPlateMesher.Options(ElementSize: 15, BeamHalfLength: beam, ColumnLength: column);
    }

    /// <summary>Distance along the column from the node to the bottom cut. The node is at mid-height of the beam.</summary>
    public static double ColumnCut(CapPlateMembers m, CapPlateGeometry g, CapPlateMesher.Options o) => m.Beam.H / 2 + g.Tp / 2 + o.ColumnLength!.Value;

    public static CapPlateFemResult Run(CapPlateMembers mem, CapPlateGeometry g, CapPlateMesher.Options size, CapPlateFemLoads loads, NationalAnnex na,
        string ccxPath, string workDir, Action<double>? progress = null, CancellationToken cancel = default, double friction = 0)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var model = CapPlateMesher.Build(mem, g, size);
        var materials = new FemMaterials(g.PlateSteel, g.Tp, mem.BeamSteel, mem.Beam.Tf, mem.ColumnSteel, mem.Column.T);
        var runner = new CalculixRunner(ccxPath, Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2)));
        var output = runner.Run(CalculixDeck.Write(model, materials, loads.Case, friction), workDir, onStep: load =>
        {
            progress?.Invoke(load);
            return !StrainOver(Path.Combine(workDir, "capplate.dat"), FemLimits.PlasticStrainLimit);   // no need to go on to collapse
        }, cancel: cancel);
        if (!File.Exists(output.DatPath) || !File.Exists(output.FrdPath)) throw new InvalidOperationException("CalculiX gave no results. " + LastError(output.Log));

        FrdResults frd; DatResults dat;
        using (var r = File.OpenText(output.FrdPath)) frd = FrdResults.Parse(r);
        using (var r = File.OpenText(output.DatPath)) dat = DatResults.Parse(r);
        var result = Read(model, g, loads, frd, dat, output, clock.Elapsed.TotalSeconds);
        result.Annex = na;
        return result;
    }

    /// <summary>Looks at the strains while CalculiX is still writing.</summary>
    private static bool StrainOver(string datFile, double limit)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(datFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            bool strains = false;
            while (reader.ReadLine() is { } line)
            {
                if (line.Contains("for set")) { strains = line.Contains("equivalent plastic strain"); continue; }
                if (!strains || line.Length < 20) continue;
                int cut = line.TrimEnd().LastIndexOf(' ');
                if (cut > 0 && double.TryParse(line.Substring(cut), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double v) && v > limit) return true;
            }
        }
        catch (IOException) { /* look again after the next step */ }
        return false;
    }

    private static CapPlateFemResult Read(CapPlateMesher.Result model, CapPlateGeometry g, CapPlateFemLoads loads, FrdResults frd, DatResults dat,
        CalculixRunner.RunOutput output, double seconds)
    {
        static List<double[]> Rows(Dictionary<(string, string), List<double[]>> t, string what, string set) => t.TryGetValue((what, set), out var r) ? r : new();
        const string strain = "equivalent plastic strain", stress = "stresses";
        double Highest(Dictionary<(string, string), List<double[]>> t) => Rows(t, strain, "STEEL").Select(r => r[r.Length - 1]).DefaultIfEmpty(0).Max();

        // Steps that are complete in both files, in order of load
        var steps = dat.ByTime.Where(s => Rows(s.Value, stress, "STEEL").Count > 0 && Rows(s.Value, strain, "STEEL").Count > 0
            && frd.Displacements.Keys.Any(t => Math.Abs(t - s.Key) < 1e-4)).ToList();
        if (steps.Count == 0) throw new InvalidOperationException("CalculiX found no balance for even the first load step. " + LastError(output.Log));
        var within = steps.TakeWhile(s => Highest(s.Value) <= FemLimits.PlasticStrainLimit).ToList();
        if (within.Count == 0) within.Add(steps[0]);
        var (time, tables) = (within[within.Count - 1].Key, within[within.Count - 1].Value);

        var parts = model.Mesh.Elements.ToDictionary(e => e.Id, e => e.Set);
        // Element, point in the element, value
        var stresses = Rows(tables, stress, "STEEL").Select(r => ((int)r[0], (int)r[1], FrdResults.VonMises(new[] { r[2], r[3], r[4], r[5], r[7], r[6] }))).ToList();
        var strains = Rows(tables, strain, "STEEL").Select(r => ((int)r[0], (int)r[1], Math.Max(0, r[r.Length - 1]))).ToList();
        var s1 = stresses.GroupBy(r => r.Item1).ToDictionary(e => e.Key, e => e.Max(r => r.Item3));
        var pe = strains.GroupBy(r => r.Item1).ToDictionary(e => e.Key, e => e.Max(r => r.Item3));
        var disp = frd.Displacements.First(d => Math.Abs(d.Key - time) < 1e-4).Value
            .Where(d => d.Key <= model.Mesh.NodeCount).ToDictionary(d => d.Key, d => new Vec3(d.Value[0], d.Value[1], d.Value[2]));
        // Bolt forces where they cross from the beam to the plate
        var crossing = new HashSet<int>(model.Bolts.SelectMany(b => model.Mesh.InSet(b.Set))
            .Where(e => e.Nodes.Any(n => Math.Abs(model.Mesh.Nodes[n].Z) < 1e-6)).Select(e => e.Id));
        List<FemBolt> BoltsAt(Dictionary<(string, string), List<double[]>> t)
        {
            var shank = Rows(t, stress, "SHANKS").Where(r => crossing.Contains((int)r[0])).ToLookup(r => parts[(int)r[0]]);
            return model.Bolts.Select(b => new FemBolt(b.X, b.Y, shank[b.Set].Average(x => x[4]) * g.Bolt.As,
                shank[b.Set].Average(x => x[6]) * g.Bolt.As, shank[b.Set].Average(x => x[7]) * g.Bolt.As)).ToList();
        }
        var reaction = Rows(tables, "total force", "COLUMN").LastOrDefault();
        var (topStress, topStrain) = (s1.OrderByDescending(x => x.Value).First(), pe.OrderByDescending(x => x.Value).First());

        return new CapPlateFemResult
        {
            CaseName = loads.Case.Name, Geometry = g, Model = model, LoadFactor = Math.Min(1, time), Displacement = disp, Stress = s1, PlasticStrain = pe,
            NodeStress = FemSurface.AtNodes(model.Mesh, stresses), NodePlasticStrain = FemSurface.AtNodes(model.Mesh, strains),
            StopReason = time > 0.999 ? "" : within.Count < steps.Count || output.Stopped
                ? $"The strain passes 5 % {(within.Count < steps.Count ? $"between {time:P0} and {steps[within.Count].Key:P0}" : $"above {time:P0}")} of the load" : $"The steel gives way above {time:P0} of the load",
            MaxDisplacement = disp.Values.Max(v => v.Length), MaxStress = topStress.Value, MaxPlasticStrain = topStrain.Value,
            MaxStressPart = PartName(parts[topStress.Key]), MaxStrainPart = PartName(parts[topStrain.Key]), Bolts = BoltsAt(tables),
            BoltSteps = within.Select(s => (s.Key, (IReadOnlyList<FemBolt>)BoltsAt(s.Value))).ToList(),
            ColumnReaction = reaction is null ? double.NaN : reaction[reaction.Length - 1], RobotColumnForce = loads.Column.Fz * time, Seconds = seconds,
        };
    }

    public static string PartName(string set) => set switch
    {
        "PLATE" => "cap plate", "BFLANGE" => "bottom flange", "TFLANGE" => "top flange", "WEB" => "beam web", "STIFF" => "stiffeners", "COLWALL" => "column", _ => set,
    };

    private static string LastError(string log) =>
        log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("*ERROR")) ?? "See the CalculiX log.";
}
