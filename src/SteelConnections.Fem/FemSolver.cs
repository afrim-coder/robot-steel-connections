using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Fem;

/// <summary>Runs CalculiX on a model and reads the result. The same for every connection.</summary>
public static class FemSolver
{
    public static FemResult Run(FemModel model, FemMaterials materials, FemLoads loads, BoltSize bolt, BoltGrade grade, NationalAnnex na, double elementSize, int plateLayers,
        string ccxPath, string workDir, System.Diagnostics.Stopwatch clock, Action<double>? progress, CancellationToken cancel, double friction = 0)
    {
        var strains = new StrainWatch(Path.Combine(workDir, "capplate.dat"));
        var runner = new CalculixRunner(ccxPath, Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2)), TimeSpan.FromMinutes(30));
        var output = runner.Run(CalculixDeck.Write(model, materials, loads.Case, friction), workDir, onStep: load =>
        {
            progress?.Invoke(load);
            return !strains.Over(FemLimits.PlasticStrainLimit);   // no need to go on to collapse
        }, cancel: cancel);
        if (!File.Exists(output.DatPath) || !File.Exists(output.FrdPath)) throw new InvalidOperationException("CalculiX gave no results. " + LastError(output.Log));

        FrdResults frd; DatResults dat;
        using (var r = File.OpenText(output.FrdPath)) frd = FrdResults.Parse(r);
        using (var r = File.OpenText(output.DatPath)) dat = DatResults.Parse(r);
        var result = Read(model, bolt.As, loads, frd, dat, output, clock.Elapsed.TotalSeconds);
        (result.Annex, result.Bolt, result.BoltGrade) = (na, bolt, grade);
        (result.Materials, result.Loads, result.ElementSize, result.PlateLayers, result.Friction) = (materials, loads, elementSize, plateLayers, friction);
        return result;
    }

    /// <summary>Looks at the strains while CalculiX is still writing. Reads only what is new since the last time.</summary>
    internal sealed class StrainWatch
    {
        private readonly string _file;
        private long _read;
        private bool _strains, _over;
        public StrainWatch(string file) => _file = file;

        public bool Over(double limit)
        {
            try
            {
                using var file = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                file.Seek(_read, SeekOrigin.Begin);
                var bytes = new byte[1 << 20];
                int kept = 0;
                while (!_over && file.Read(bytes, kept, bytes.Length - kept) is > 0 and int n)
                {
                    int end = Array.LastIndexOf(bytes, (byte)'\n', kept + n - 1, kept + n) + 1;   // whole lines only
                    foreach (string line in System.Text.Encoding.ASCII.GetString(bytes, 0, end).Split('\n')) Look(line.TrimEnd(), limit);
                    _read += end;
                    kept = kept + n - end;
                    Array.Copy(bytes, end, bytes, 0, kept);
                }
            }
            catch (IOException) { /* look again after the next step */ }
            return _over;
        }

        private void Look(string line, double limit)
        {
            if (line.Contains("for set")) { _strains = line.Contains("equivalent plastic strain"); return; }
            if (!_strains || line.Length < 20) return;
            int cut = line.LastIndexOf(' ');
            if (cut > 0 && double.TryParse(line.Substring(cut), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double v) && v > limit) _over = true;
        }
    }

    private static FemResult Read(FemModel model, double boltArea, FemLoads loads, FrdResults frd, DatResults dat,
        CalculixRunner.RunOutput output, double seconds)
    {
        static List<double[]> Rows(Dictionary<(string, string), List<double[]>> t, string what, string set) => t.TryGetValue((what, set), out var r) ? r : new();
        const string strain = "equivalent plastic strain", stress = "stresses";
        double Highest(Dictionary<(string, string), List<double[]>> t) => Rows(t, strain, "STEEL").Select(r => r[r.Length - 1]).DefaultIfEmpty(0).Max();

        // Steps that are complete in both files, in order of load
        var steps = dat.ByTime.Where(s => Rows(s.Value, stress, "STEEL").Count > 0 && Rows(s.Value, strain, "STEEL").Count > 0
            && Rows(s.Value, "total force", model.Held).Count > 0 && frd.Displacements.Keys.Any(t => Math.Abs(t - s.Key) < 1e-4)).ToList();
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
        // Bolt forces where they cross from the one part to the other
        var crossing = new HashSet<int>(model.Bolts.SelectMany(b => model.Mesh.InSet(b.Set))
            .Where(e => e.Nodes.Any(n => Math.Abs(FemModel.Along(model.Mesh.Nodes[n], model.BoltAxis)) < 1e-6)).Select(e => e.Id));
        List<FemBolt> BoltsAt(Dictionary<(string, string), List<double[]>> t)
        {
            var shank = Rows(t, stress, "SHANKS").Where(r => crossing.Contains((int)r[0])).ToLookup(r => parts[(int)r[0]]);
            // Columns: element, point, then the stresses xx, yy, zz, xy, xz, yz
            var (axial, shearX, shearY) = model.BoltAxis == 0 ? (2, 5, 6) : (4, 6, 7);
            return model.Bolts.Select(b => new FemBolt(b.X, b.Y, shank[b.Set].Average(x => x[axial]) * boltArea,
                shank[b.Set].Average(x => x[shearX]) * boltArea, shank[b.Set].Average(x => x[shearY]) * boltArea)).ToList();
        }
        var reaction = Rows(tables, "total force", model.Held).LastOrDefault();
        var (topStress, topStrain) = (s1.OrderByDescending(x => x.Value).First(), pe.OrderByDescending(x => x.Value).First());

        // Largest values of every step. "ATT" in the status file ends in U for a try without balance.
        var tries = CalculixRunner.Tries(Path.Combine(output.WorkDir, output.Job + ".sta"));
        var all = steps.Select((s, i) =>
        {
            var st = Rows(s.Value, stress, "STEEL").Select(r => (Element: (int)r[0], Value: FrdResults.VonMises(new[] { r[2], r[3], r[4], r[5], r[7], r[6] }))).OrderByDescending(x => x.Value).First();
            var sn = Rows(s.Value, strain, "STEEL").Select(r => (Element: (int)r[0], Value: Math.Max(0, r[r.Length - 1]))).OrderByDescending(x => x.Value).First();
            var u = frd.Displacements.First(d => Math.Abs(d.Key - s.Key) < 1e-4).Value.Where(d => d.Key <= model.Mesh.NodeCount).Max(d => new Vec3(d.Value[0], d.Value[1], d.Value[2]).Length);
            var bolts = BoltsAt(s.Value);
            var (rounds, failed) = CalculixRunner.Between(tries, i == 0 ? 0 : steps[i - 1].Key, s.Key);
            return new FemStep(i + 1, s.Key, rounds, failed, u,
                st.Value, model.PartName(parts[st.Element]), sn.Value, sn.Value > 0 ? model.PartName(parts[sn.Element]) : "", Math.Max(0, bolts.Max(b => b.Axial)), bolts.Max(b => b.Shear));
        }).ToList();
        var log = output.Log.Split('\n').Select(l => l.Trim()).ToList();

        return new FemResult
        {
            Steps = all, SolverWarnings = log.Where(l => l.StartsWith("*WARNING")).ToList(),
            SolverVersion = log.FirstOrDefault(l => l.StartsWith("CalculiX Version")) is { } version ? version.Split(',')[0] : "CalculiX",
            CaseName = loads.Case.Name, Model = model, LoadFactor = Math.Min(1, time), Displacement = disp, Stress = s1, PlasticStrain = pe,
            NodeStress = FemSurface.AtNodes(model.Mesh, stresses), NodePlasticStrain = FemSurface.AtNodes(model.Mesh, strains),
            StopReason = time > 0.999 ? "" : within.Count < steps.Count || output.Stopped
                ? $"The strain passes 5 % {(within.Count < steps.Count ? $"between {time:P0} and {steps[within.Count].Key:P0}" : $"above {time:P0}")} of the load" : output.TimedOut ? $"The calculation took too long and was stopped at {time:P0} of the load. That says nothing about the steel: use a coarser mesh"
                : $"The steel gives way above {time:P0} of the load",
            MaxDisplacement = disp.Values.Max(v => v.Length), MaxStress = topStress.Value, MaxPlasticStrain = topStrain.Value,
            MaxStressPart = model.PartName(parts[topStress.Key]), MaxStrainPart = topStrain.Value > 0 ? model.PartName(parts[topStrain.Key]) : "no part", Bolts = BoltsAt(tables),
            BoltSteps = within.Select(s => (s.Key, (IReadOnlyList<FemBolt>)BoltsAt(s.Value))).ToList(),
            Reaction = reaction is null ? double.NaN : reaction[reaction.Length - 1], ExpectedReaction = loads.Support.Fz * time, Seconds = seconds,
        };
    }

    private static string LastError(string log) =>
        log.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("*ERROR")) ?? "See the CalculiX log.";
}
