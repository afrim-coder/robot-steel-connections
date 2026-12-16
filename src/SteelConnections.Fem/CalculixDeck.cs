using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SteelConnections.Core.Materials;

namespace SteelConnections.Fem;

/// <summary>Concentrated load (N) and moment (N·mm) at a reference node, in FE global axes.</summary>
public sealed record NodalLoad(double Fx, double Fy, double Fz, double Mx, double My, double Mz)
{
    public static NodalLoad Zero { get; } = new(0, 0, 0, 0, 0, 0);
}

/// <param name="LineNeg">Total line load on the beam between the column and the cut at x = −Ls (forces only).</param>
/// <param name="LinePos">The same for x = +Ls. Both act on the top flange above the web.</param>
public sealed record FemLoadCase(string Name, NodalLoad BeamNeg, NodalLoad BeamPos, double LoadFactor = 1.0,
    NodalLoad? LineNeg = null, NodalLoad? LinePos = null);

/// <param name="Steels">Steel and the thickness that fy belongs to, by the name of the material in the mesh.</param>
public sealed record FemMaterials(IReadOnlyDictionary<string, (SteelGrade Grade, double T)> Steels)
{
    /// <summary>Of a cap plate.</summary>
    public FemMaterials(SteelGrade plate, double plateT, SteelGrade beam, double beamT, SteelGrade column, double columnT)
        : this(new Dictionary<string, (SteelGrade, double)> { ["PLATESTEEL"] = (plate, plateT), ["BEAMSTEEL"] = (beam, beamT), ["COLSTEEL"] = (column, columnT) }) { }
}

/// <summary>
/// Writes a CalculiX input deck: C3D8I solids, GAPUNI contact, elastic-plastic steel (EN 1993-1-5
/// Annex C.6: hardening slope E/1000), one nonlinear static step. The support is fixed node by node
/// and the beam end forces are spread over the cut section.
/// </summary>
public static class CalculixDeck
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v) => v.ToString("0.######E+00", Inv);

    public static string Write(FemModel model, FemMaterials mat, FemLoadCase load,
        double friction = 0)
    {
        var m = model.Mesh;
        var sb = new StringBuilder();
        sb.AppendLine("** Steel connections plugin");
        sb.AppendLine($"** Load case: {load.Name}, factor {load.LoadFactor.ToString(Inv)}");
        sb.AppendLine("*NODE, NSET=NALL");
        for (int i = 1; i <= m.NodeCount; i++)
        {
            var p = m.Nodes[i];
            sb.AppendLine($"{i}, {F(p.X)}, {F(p.Y)}, {F(p.Z)}");
        }

        foreach (var grp in m.Elements.Where(e => friction == 0 || e.Set != "CONTACT").GroupBy(e => (e.Kind, e.Set)))
        {
            sb.AppendLine($"*ELEMENT, TYPE={grp.Key.Kind switch { ElementKind.Gap => "GAPUNI", ElementKind.Spring => "SPRING2", _ => "C3D8I" }}, ELSET={grp.Key.Set}");
            foreach (var e in grp) sb.AppendLine($"{e.Id}, {string.Join(", ", e.Nodes)}");
        }
        var sets = m.Elements.Select(e => e.Set).Distinct().ToList();
        sb.AppendLine("*ELSET, ELSET=STEEL");
        foreach (string set in sets.Where(x => m.Materials.TryGetValue(x, out var mt) && mt != "BOLTSTEEL")) sb.AppendLine(set);
        sb.AppendLine("*ELSET, ELSET=SHANKS");
        foreach (var b in model.Bolts) sb.AppendLine(b.Set);
        sb.AppendLine($"*NSET, NSET={model.Held}");
        foreach (var chunk in Chunk(m.Ends[model.Held].Nodes.Select(x => x.ToString(Inv)), 12)) sb.AppendLine(string.Join(", ", chunk));

        foreach (var steel in mat.Steels) WriteSteel(sb, steel.Key, steel.Value.Grade, steel.Value.T);
        sb.AppendLine("*MATERIAL, NAME=BOLTSTEEL");
        sb.AppendLine("*ELASTIC");
        sb.AppendLine($"{F(SteelGrade.E)}, 0.3");

        foreach (string set in sets.Where(m.Materials.ContainsKey)) sb.AppendLine($"*SOLID SECTION, ELSET={set}, MATERIAL={m.Materials[set]}");
        foreach (var gap in m.Gaps.Where(x => friction == 0 || x.Key != "CONTACT"))
        {
            sb.AppendLine($"*GAP, ELSET={gap.Key}");
            sb.AppendLine($"{F(gap.Value.Clearance)}, {F(gap.Value.Direction.X)}, {F(gap.Value.Direction.Y)}, {F(gap.Value.Direction.Z)}, , {F(GapStiffness)}, 1.E-3");
        }
        if (sets.Contains("LOOSE"))
        {
            int next = m.Elements.Max(e => e.Id);
            var (first, second) = model.BoltAxis == 0 ? (2, 3) : (1, 2);   // the directions square to the bolts
            sb.AppendLine("*SPRING, ELSET=LOOSE").AppendLine($"{first}, {first}").AppendLine($"{LooseStiffness.ToString("0.0", Inv)}, 0.");
            sb.AppendLine("*ELEMENT, TYPE=SPRING2, ELSET=LOOSEY");
            foreach (var e in m.InSet("LOOSE")) sb.AppendLine($"{++next}, {string.Join(", ", e.Nodes)}");
            sb.AppendLine("*SPRING, ELSET=LOOSEY").AppendLine($"{second}, {second}").AppendLine($"{LooseStiffness.ToString("0.0", Inv)}, 0.");
        }
        if (friction > 0) WriteFriction(sb, m, friction);

        sb.AppendLine("*BOUNDARY");
        sb.AppendLine($"{model.Held}, 1, 3");

        // CalculiX must stop at each of these loads, so that two runs can be compared at the same one.
        sb.AppendLine("*TIME POINTS, NAME=LOADS");
        foreach (var chunk in Chunk(LoadSteps.Select(x => x.ToString("0.00", Inv)), 8)) sb.AppendLine(string.Join(", ", chunk));
        sb.AppendLine("*STEP, INC=200");
        sb.AppendLine("*STATIC");
        sb.AppendLine("0.05, 1.0, 1.E-4, 0.05");
        // Contact settles slowly: allow more iterations before CalculiX cuts the load step.
        sb.AppendLine("*CONTROLS, PARAMETERS=TIME INCREMENTATION");
        sb.AppendLine("10, 20, 9, 40, 20, 4, , 10, ,");
        sb.AppendLine("0.5, 0.5, 0.75, 0.85, , , 1.5,");
        sb.AppendLine("*CLOAD");
        if (m.Ends.ContainsKey("BEAM_NEG")) WriteEndLoad(sb, m, "BEAM_NEG", load.BeamNeg, load.LoadFactor);
        WriteEndLoad(sb, m, "BEAM_POS", load.BeamPos, load.LoadFactor);
        WriteLineLoad(sb, m, load.LineNeg, -1, load.LoadFactor);
        WriteLineLoad(sb, m, load.LinePos, 1, load.LoadFactor);
        sb.AppendLine("*NODE FILE, TIME POINTS=LOADS");
        sb.AppendLine("U");
        sb.AppendLine("*EL PRINT, ELSET=STEEL");
        sb.AppendLine("PEEQ, S");
        sb.AppendLine("*EL PRINT, ELSET=SHANKS");
        sb.AppendLine("S");
        sb.AppendLine($"*NODE PRINT, NSET={model.Held}, TOTALS=ONLY");
        sb.AppendLine("RF");
        sb.AppendLine("*END STEP");
        return sb.ToString();
    }

    /// <summary>Loads where results are taken: every 5 %, and every 2 % from 80 % on, where the steel may start to give way.</summary>
    internal static readonly double[] LoadSteps = Enumerable.Range(1, 16).Select(i => i * 0.05).Concat(Enumerable.Range(1, 10).Select(i => 0.8 + i * 0.02)).ToArray();

    /// <summary>Contact stiffness per node pair, N/mm.</summary>
    internal const double GapStiffness = 1e6;
    /// <summary>Holds loose bolts sideways, N/mm per node pair: well under 1 kN per bolt for 1 mm of slip.</summary>
    private const double LooseStiffness = 5;

    /// <summary>Surface contact with friction between plate and beam, in place of the frictionless gaps.</summary>
    private static void WriteFriction(StringBuilder sb, FeMesh m, double mu)
    {
        foreach (var (name, set, face, level) in new[] { ("LOWER", "PLATE", "S2", 4), ("UPPER", "BFLANGE", "S1", 0) })
        {
            sb.AppendLine($"*SURFACE, NAME={name}, TYPE=ELEMENT");
            foreach (var e in m.InSet(set).Where(e => Math.Abs(m.Nodes[e.Nodes[level]].Z) < 1e-6)) sb.AppendLine($"{e.Id}, {face}");
        }
        sb.AppendLine("*SURFACE INTERACTION, NAME=RUB").AppendLine("*SURFACE BEHAVIOR, PRESSURE-OVERCLOSURE=LINEAR").AppendLine("1.E+04, 1.E-02");
        sb.AppendLine("*FRICTION").AppendLine($"{F(mu)}, 1.E+03");
        sb.AppendLine("*CONTACT PAIR, INTERACTION=RUB, TYPE=SURFACE TO SURFACE").AppendLine("UPPER, LOWER");
    }

    private static void WriteSteel(StringBuilder sb, string name, SteelGrade g, double t)
    {
        double fy = g.Fy(t);
        double hp = SteelGrade.E / 1000.0;                     // EN 1993-1-5 C.6 (4): slope E/100 permitted; E/1000 is the conservative choice
        sb.AppendLine($"*MATERIAL, NAME={name}");
        sb.AppendLine("*ELASTIC");
        sb.AppendLine($"{F(SteelGrade.E)}, 0.3");
        sb.AppendLine("*PLASTIC");
        sb.AppendLine($"{F(fy)}, 0.");
        sb.AppendLine($"{F(fy + hp * 0.05)}, 0.05");
        sb.AppendLine($"{F(fy + hp * 0.25)}, 0.25");
    }

    private static void WriteEndLoad(StringBuilder sb, FeMesh m, string end, NodalLoad load, double k)
    {
        foreach (var (node, f) in EndForces(m, end, load))
            foreach (var (dof, v) in new[] { (1, f.X), (2, f.Y), (3, f.Z) })
                if (Math.Abs(v) > 1e-9) sb.AppendLine($"{node}, {dof}, {F(v * k)}");
    }

    /// <summary>
    /// Node forces on a cut beam end with exactly the given force and moment about the centre of the section.
    /// Stresses vary linearly over the section; vertical shear goes to the web, sideways shear to the flanges.
    /// </summary>
    public static IReadOnlyList<(int Node, Vec3 Force)> EndForces(FeMesh m, string end, NodalLoad load)
    {
        var body = m.Ends[end];
        var at = new HashSet<int>(body.Nodes);
        var area = body.Nodes.ToDictionary(n => n, _ => new double[3]);   // area carrying x, y, z
        foreach (var (e, face) in m.Surface.Where(f => f.Nodes.All(at.Contains)))
        {
            double quarter = (m.Nodes[face[2]] - m.Nodes[face[0]]).Cross(m.Nodes[face[3]] - m.Nodes[face[1]]).Length / 8;
            foreach (int n in face) { area[n][0] += quarter; area[n][e.Set == "WEB" ? 2 : 1] += quarter; }
        }

        // f = w · (a + b × r); six equations for a and b
        var origin = body.Centre;
        var eq = new double[6, 7];
        double[,] Shape(int n)
        {
            var r = m.Nodes[n] - origin;
            return new[,] { { 1, 0, 0, 0, r.Z, -r.Y }, { 0, 1, 0, -r.Z, 0, r.X }, { 0, 0, 1, r.Y, -r.X, 0 } };
        }
        foreach (int n in body.Nodes)
        {
            var b = Shape(n);
            for (int i = 0; i < 6; i++) for (int j = 0; j < 6; j++) for (int c = 0; c < 3; c++) eq[i, j] += b[c, i] * area[n][c] * b[c, j];
        }
        double[] rhs = { load.Fx, load.Fy, load.Fz, load.Mx, load.My, load.Mz };
        for (int i = 0; i < 6; i++) eq[i, 6] = rhs[i];
        for (int p = 0; p < 6; p++)
        {
            int best = Enumerable.Range(p, 6 - p).OrderByDescending(i => Math.Abs(eq[i, p])).First();
            for (int j = 0; j < 7; j++) (eq[p, j], eq[best, j]) = (eq[best, j], eq[p, j]);
            for (int i = 0; i < 6; i++)
            {
                if (i == p) continue;
                double f = eq[i, p] / eq[p, p];
                for (int j = p; j < 7; j++) eq[i, j] -= f * eq[p, j];
            }
        }
        return body.Nodes.Select(n =>
        {
            var b = Shape(n);
            double V(int c) => area[n][c] * Enumerable.Range(0, 6).Sum(j => b[c, j] * eq[j, 6] / eq[j, j]);
            return (n, new Vec3(V(0), V(1), V(2)));
        }).ToList();
    }

    /// <summary>Spreads the load evenly over the top flange nodes above the web, on one side of the column.</summary>
    private static void WriteLineLoad(StringBuilder sb, FeMesh m, NodalLoad? load, int side, double k)
    {
        if (load is null) return;
        double top = m.Nodes.Max(p => p.Z), half = m.InSet("WEB").SelectMany(e => e.Nodes).Max(n => m.Nodes[n].Y) + 1e-6;
        var loaded = m.Surface.Where(f => f.Element.Set == "TFLANGE" && f.Nodes.All(n => m.Nodes[n].Z > top - 1e-6 && Math.Abs(m.Nodes[n].Y) < half)).ToList();
        var share = new Dictionary<int, double>();
        double total = 0;
        foreach (var (_, face) in loaded)
        {
            double x0 = face.Min(n => side * m.Nodes[n].X), x1 = face.Max(n => side * m.Nodes[n].X), y = face.Max(n => m.Nodes[n].Y) - face.Min(n => m.Nodes[n].Y);
            double from = Math.Max(0, x0);
            if (x1 <= from + 1e-9) continue;
            double area = (x1 - from) * y, mid = ((from + x1) / 2 - x0) / (x1 - x0);   // a face over the column counts for the part on this side
            total += area;
            foreach (int n in face) share[n] = (share.TryGetValue(n, out double v) ? v : 0) + area / 2 * (side * m.Nodes[n].X > (x0 + x1) / 2 ? mid : 1 - mid);
        }
        foreach (var n in share)
            foreach (var (dof, v) in new[] { (1, load.Fx), (2, load.Fy), (3, load.Fz) })
                if (Math.Abs(v) > 1e-9) sb.AppendLine($"{n.Key}, {dof}, {F(v * k * n.Value / total)}");
    }

    private static IEnumerable<List<string>> Chunk(IEnumerable<string> items, int n)
    {
        var buf = new List<string>();
        foreach (var it in items) { buf.Add(it); if (buf.Count == n) { yield return buf; buf = new List<string>(); } }
        if (buf.Count > 0) yield return buf;
    }
}
