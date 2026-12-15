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

public sealed record FemLoadCase(string Name, NodalLoad BeamNeg, NodalLoad BeamPos, double LoadFactor = 1.0);

public sealed record FemMaterials(SteelGrade Plate, double PlateT, SteelGrade Beam, double BeamT,
    SteelGrade Column, double ColumnT, double BoltRadius);

/// <summary>
/// Writes a CalculiX input deck: S4 shells, B31 bolts, GAPUNI contact, rigid bodies, bilinear
/// elastic-plastic steel (EN 1993-1-5 Annex C.6: hardening slope E/1000), one nonlinear static step.
/// </summary>
public static class CalculixDeck
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v) => v.ToString("0.######E+00", Inv);

    public static string Write(CapPlateMesher.Result model, FemMaterials mat, FemLoadCase load,
        double gapStiffness = 1e6)
    {
        var m = model.Mesh;
        var sb = new StringBuilder();
        sb.AppendLine("** Steel connections plugin: cap plate under continuous beam");
        sb.AppendLine($"** Load case: {load.Name}, factor {load.LoadFactor.ToString(Inv)}");
        sb.AppendLine("*NODE, NSET=NALL");
        for (int i = 1; i <= m.NodeCount; i++)
        {
            var p = m.Nodes[i];
            sb.AppendLine($"{i}, {F(p.X)}, {F(p.Y)}, {F(p.Z)}");
        }

        foreach (var grp in m.Elements.GroupBy(e => (e.Kind, e.Set)))
        {
            string type = grp.Key.Kind switch
            {
                ElementKind.Shell4 => "S4",
                ElementKind.Beam2 => "B31",
                ElementKind.Gap => "GAPUNI",
                _ => throw new NotSupportedException()
            };
            sb.AppendLine($"*ELEMENT, TYPE={type}, ELSET={grp.Key.Set}");
            foreach (var e in grp) sb.AppendLine($"{e.Id}, {string.Join(", ", e.Nodes)}");
        }

        var shellSets = m.ShellSections.Select(s => s.ElementSet).Distinct().ToList();
        sb.AppendLine("*ELSET, ELSET=SHELLS");
        foreach (var chunk in Chunk(shellSets, 8)) sb.AppendLine(string.Join(", ", chunk));

        foreach (var ns in m.NodeSets)
        {
            sb.AppendLine($"*NSET, NSET={ns.Key}");
            foreach (var chunk in Chunk(ns.Value.Select(x => x.ToString(Inv)), 12)) sb.AppendLine(string.Join(", ", chunk));
        }
        foreach (var rb in m.RigidBodies)
        {
            sb.AppendLine($"*NSET, NSET={rb.Name}_BODY");
            foreach (var chunk in Chunk(rb.Nodes.Select(x => x.ToString(Inv)), 12)) sb.AppendLine(string.Join(", ", chunk));
            sb.AppendLine($"*RIGID BODY, NSET={rb.Name}_BODY, REF NODE={rb.RefNode}, ROT NODE={rb.RotNode}");
        }

        WriteSteel(sb, "PLATESTEEL", mat.Plate, mat.PlateT);
        WriteSteel(sb, "BEAMSTEEL", mat.Beam, mat.BeamT);
        WriteSteel(sb, "COLSTEEL", mat.Column, mat.ColumnT);
        sb.AppendLine("*MATERIAL, NAME=BOLTSTEEL");
        sb.AppendLine("*ELASTIC");
        sb.AppendLine($"{F(SteelGrade.E)}, 0.3");

        foreach (var s in m.ShellSections)
        {
            sb.AppendLine($"*SHELL SECTION, ELSET={s.ElementSet}, MATERIAL={s.Material}");
            sb.AppendLine(F(s.Thickness));
        }
        sb.AppendLine("*BEAM SECTION, ELSET=BOLTS, MATERIAL=BOLTSTEEL, SECTION=CIRC");
        sb.AppendLine($"{F(mat.BoltRadius)}, {F(mat.BoltRadius)}");
        sb.AppendLine("1., 0., 0.");
        sb.AppendLine("*GAP, ELSET=CONTACT");
        sb.AppendLine($"0., 0., 0., 1., , {F(gapStiffness)}, 1.E-3");

        sb.AppendLine("*BOUNDARY");
        sb.AppendLine("COLREF, 1, 3");
        sb.AppendLine("COLREF_ROT, 1, 3");

        sb.AppendLine("*STEP, INC=200");
        sb.AppendLine("*STATIC");
        sb.AppendLine("0.1, 1.0, 1.E-5, 0.2");
        sb.AppendLine("*CLOAD");
        WriteLoad(sb, "BEAMREF_NEG", load.BeamNeg, load.LoadFactor);
        WriteLoad(sb, "BEAMREF_POS", load.BeamPos, load.LoadFactor);
        sb.AppendLine("*NODE FILE, OUTPUT=2D");
        sb.AppendLine("U");
        sb.AppendLine("*EL FILE, OUTPUT=2D");
        sb.AppendLine("S, E, PEEQ");
        sb.AppendLine("*EL PRINT, ELSET=SHELLS");
        sb.AppendLine("PEEQ");
        sb.AppendLine("*EL PRINT, ELSET=BOLTS");
        sb.AppendLine("S");
        sb.AppendLine("*NODE PRINT, NSET=COLREF, TOTALS=ONLY");
        sb.AppendLine("RF");
        sb.AppendLine("*END STEP");
        return sb.ToString();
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

    private static void WriteLoad(StringBuilder sb, string refSet, NodalLoad l, double k)
    {
        void Line(string set, int dof, double v) { if (Math.Abs(v) > 1e-9) sb.AppendLine($"{set}, {dof}, {F(v * k)}"); }
        Line(refSet, 1, l.Fx); Line(refSet, 2, l.Fy); Line(refSet, 3, l.Fz);
        Line(refSet + "_ROT", 1, l.Mx); Line(refSet + "_ROT", 2, l.My); Line(refSet + "_ROT", 3, l.Mz);
    }

    private static IEnumerable<List<string>> Chunk(IEnumerable<string> items, int n)
    {
        var buf = new List<string>();
        foreach (var it in items) { buf.Add(it); if (buf.Count == n) { yield return buf; buf = new List<string>(); } }
        if (buf.Count > 0) yield return buf;
    }
}
