using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Fem;

namespace SteelConnections.Reporting;

/// <summary>Separate PDF that shows step by step how the FEM calculation was solved.</summary>
public static class FemReport
{
    public static void Save(string path, ConnectionDesign d, ReportInfo info, CapPlateFemResult f)
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        string start = Path.Combine(Path.GetTempPath(), "SteelConnections-" + Guid.NewGuid().ToString("N"));
        var files = new[] { start + ".mesh.pdf", start + ".charts.pdf", start + ".results.pdf" };
        try
        {
            ConnectionReport.SaveSketch(files[0], new[] { FemPlot.Mesh(f) }, 1, 95);
            ConnectionReport.SaveSketch(files[1], Charts(f), 1, 125);
            ConnectionReport.SaveSketch(files[2], new[] { FemPlot.Create(f, FemMap.Displacement), FemPlot.Create(f, FemMap.Stress), FemPlot.Create(f, FemMap.PlasticStrain) }, 1, 225);
            var renderer = new PdfDocumentRenderer { Document = Build(d, info, f, files) };
            renderer.RenderDocument();
            renderer.PdfDocument.Save(path);
        }
        finally { foreach (string file in files) if (File.Exists(file)) File.Delete(file); }
    }

    private static Document Build(ConnectionDesign d, ReportInfo info, CapPlateFemResult f, string[] pictures)
    {
        var (doc, s) = ConnectionReport.NewDocument($"FEM calculation, node {info.Node}, {info.Project}", $"{info.Project}  |  Node {info.Node}  |  FEM calculation");
        Front(s, d, info, f);
        s.AddPageBreak();
        ModelSection(s, f, pictures[0]);
        s.AddPageBreak();
        Steps(s, f, pictures[1]);
        s.AddPageBreak();
        Results(s, f, pictures[2]);
        s.AddPageBreak();
        Checks(s, d, f);
        Notes(s, f);
        return doc;
    }

    private static string Percent(double v) => (v * 100).ToString("0.#") + " %";
    private static string At(CapPlateFemResult f) => f.FullLoad ? "the full load" : Percent(f.LoadFactor) + " of the load";

    private static void Front(Section s, ConnectionDesign d, ReportInfo info, CapPlateFemResult f)
    {
        var title = s.AddParagraph("FEM calculation, step by step");
        title.Format.Font.Size = 20; title.Format.Font.Bold = true; title.Format.SpaceAfter = 2;
        var sub = s.AddParagraph($"{d.Case.Title}, node {info.Node}");
        sub.Format.Font.Size = 12; sub.Format.SpaceAfter = 10;

        var t = ConnectionReport.Table(s, 45, 125);
        void Pair(string name, string value) => ConnectionReport.Pair(t, name, value);
        Pair("Project", info.Project); Pair("Robot model", info.ModelFile);
        Pair("Node", info.Node.ToString()); Pair("Bars", d.Case.Bars);
        Pair("Load combination", f.CaseName); Pair("Connection", d.Geometry.Describe());
        Pair("Code", "EN 1993-1-5 Annex C (FEM), EN 1993-1-8 (bolts)"); Pair("National annex", $"{d.Annex.Name}: {d.Annex.Reference}");
        Pair("Date", info.Date.ToString("yyyy-MM-dd HH:mm")); Pair("Prepared by", info.PreparedBy);
        Pair("Sizes", info.EditedByUser ? "Changed by the user" : "Proposed by the program"); if (info.Saved != "") Pair("Connection file", info.Saved);
        Pair("Robot version", info.RobotVersion); Pair("Plugin version", info.PluginVersion);
        s.AddParagraph();

        ConnectionReport.Box(s, f.Passes, f.Passes ? "THE FULL LOAD IS CARRIED" : f.FullLoad ? "A CHECK FAILS" : "THE FULL LOAD IS NOT CARRIED",
            (f.Passes || f.FullLoad ? "" : f.StopReason + ". ") + $"At {At(f)}: plastic strain {f.MaxPlasticStrain * 100:0.00} % (limit 5 %), largest stress {f.MaxStress:0} N/mm², largest displacement {f.MaxDisplacement:0.0} mm.");
        if (d.MemberWarning != "") ConnectionReport.Box(s, false, "MEMBER OVERLOADED", d.MemberWarning);
        foreach (string w in info.Warnings) ConnectionReport.Box(s, false, "WARNING", w);

        s.AddParagraph("How it works", StyleNames.Heading1);
        foreach (string line in new[]
        {
            "The connection is divided into small solid elements (section 1).",
            "The bar forces from Robot are put on it in small steps, from 0 to 100 %. In every step CalculiX looks for the balance between loads and stresses (section 2).",
            "Steel that reaches its yield strength gives way and passes load on to the steel around it. This shows as plastic strain.",
            "The calculation stops at 100 % of the load, or earlier when the plastic strain passes 5 %.",
            "Strain and bolts are checked at the last step within the limit (sections 3 and 4).",
        }) Bullet(s, line);
    }

    private static void ModelSection(Section s, CapPlateFemResult f, string picture)
    {
        var (g, m, mesh) = (f.Geometry, f.Materials, f.Model.Mesh);
        s.AddParagraph("1. Model", StyleNames.Heading1);
        var image = s.AddImage(picture);
        image.Width = "170mm"; image.LockAspectRatio = true;
        s.AddParagraph().Format.SpaceAfter = 0;

        var parts = ConnectionReport.Table(s, 34, 70, 22, 22, 22);
        ConnectionReport.Head(parts, "Part", "Size in the model (mm)", "Steel", "fy (N/mm²)", "Elements");
        void Part(string name, string set, string size, SteelGrade grade, double t)
        {
            int n = mesh.InSet(set).Count();
            if (n > 0) ConnectionReport.Cells(parts, name, size, grade.ToString(), grade.Fy(t).ToString("0"), n.ToString());
        }
        string Box(string set)
        {
            var p = mesh.InSet(set).SelectMany(e => e.Nodes).Select(n => mesh.Nodes[n]).ToList();
            return $"{p.Max(q => q.X) - p.Min(q => q.X):0.#} × {p.Max(q => q.Y) - p.Min(q => q.Y):0.#} × {p.Max(q => q.Z) - p.Min(q => q.Z):0.#}";
        }
        Part("Top flange", "TFLANGE", Box("TFLANGE"), m.Beam, m.BeamT);
        Part("Beam web", "WEB", Box("WEB"), m.Beam, m.BeamT);
        Part("Bottom flange", "BFLANGE", Box("BFLANGE"), m.Beam, m.BeamT);
        Part("Stiffeners", "STIFF", g.Stiffeners is { } st ? $"2 × {st.Bs:0.#} × {st.Ts:0.#}, full height between the flanges" : "", m.Plate, m.PlateT);
        Part("Cap plate", "PLATE", Box("PLATE"), m.Plate, m.PlateT);
        Part("Column", "COLWALL", $"{Box("COLWALL")}, wall {m.ColumnT:0.#}", m.Column, m.ColumnT);
        ConnectionReport.Cells(parts, "Bolts", $"{f.Model.Bolts.Count} × {g.Bolt}, stress area {g.Bolt.As:0} mm² each", g.BoltGrade.ToString(), "elastic",
            mesh.Elements.Count(e => mesh.Materials.TryGetValue(e.Set, out var mat) && mat == "BOLTSTEEL").ToString());
        s.AddParagraph().Format.SpaceAfter = 0;

        var t = ConnectionReport.Table(s, 45, 125);
        void Pair(string name, string value) => ConnectionReport.Pair(t, name, value);
        int Count(ElementKind k) => mesh.Elements.Count(e => e.Kind == k);
        Pair("Elements", $"{Count(ElementKind.Solid8)} solid elements with 8 nodes (CalculiX type C3D8I), {mesh.NodeCount} nodes");
        Pair("Element size", $"About {f.ElementSize:0.#} mm at the connection, up to {2.5 * f.ElementSize:0.#} mm along the beam further away. {f.PlateLayers} layers through the cap plate and the bottom flange.");
        Pair("Steel of the parts", $"E = {SteelGrade.E:0} N/mm², Poisson's ratio 0.3. Yields at fy, then hardens with E/1000 = {SteelGrade.E / 1000:0} N/mm² (EN 1993-1-5 Annex C.6). No partial factor: γM0 = {f.Annex.GammaM0:0.00}.");
        Pair("Strain limit", "5 % plastic strain (EN 1993-1-5 Annex C.8)");
        Pair("Beam on plate", $"{mesh.InSet("CONTACT").Count()} contact points that press but do not pull" + (f.Friction > 0 ? $", friction {f.Friction:0.##}" : ", without friction"));
        Pair("Bolts", $"Loose in the hole, not tightened. Head and nut press on the steel and can slide. The shank touches the hole edge after {(g.Bolt.D0 - g.Bolt.D) / 2:0.#} mm."
            + $" {Count(ElementKind.Gap) - mesh.InSet("CONTACT").Count()} contact points.");
        Pair("Welds", "Not in the model: welded parts are joined over their full touching area. The welds are checked by hand formulas in the connection report.");
        Pair("Where the model is cut", $"Beam at {f.Model.BeamHalfLength:0} mm from the column centre" + (mesh.Ends.ContainsKey("BEAM_NEG") ? ", on both sides" : "") + $". Column at {f.Model.ColumnLength:0} mm below the cap plate.");
        Pair("Support", "The bottom cut of the column is held in all directions.");

        s.AddParagraph("Loads at 100 %", StyleNames.Heading1).Format.KeepWithNext = true;
        s.AddParagraph($"From Robot, {f.CaseName}, at the cuts. x runs along the beam, y across it, z up.").Format.KeepWithNext = true;
        var l = ConnectionReport.Table(s, 50, 20, 20, 20, 20, 20, 20);
        ConnectionReport.Head(l, "On the model at", "Fx (kN)", "Fy (kN)", "Fz (kN)", "Mx (kNm)", "My (kNm)", "Mz (kNm)");
        void Load(string name, NodalLoad? q)
        {
            if (q is null) return;
            ConnectionReport.Cells(l, new[] { name }.Concat(new[] { q.Fx / 1e3, q.Fy / 1e3, q.Fz / 1e3, q.Mx / 1e6, q.My / 1e6, q.Mz / 1e6 }.Select(v => (Math.Abs(v) < 0.005 ? 0 : v).ToString("0.00"))).ToArray());
        }
        if (mesh.Ends.ContainsKey("BEAM_NEG")) Load("Beam cut, −x side", f.Loads.Case.BeamNeg);
        Load("Beam cut, +x side", f.Loads.Case.BeamPos);
        Load("Line load on the beam, −x side", f.Loads.Case.LineNeg);
        Load("Line load on the beam, +x side", f.Loads.Case.LinePos);
        Load("Column (to compare with)", f.Loads.Column);
        for (int i = 1; i < 7; i++) l.Columns[i].Format.Alignment = ParagraphAlignment.Right;
    }

    private static void Steps(Section s, CapPlateFemResult f, string charts)
    {
        s.AddParagraph("2. Solution, step by step", StyleNames.Heading1);
        s.AddParagraph("One row per load step. Iterations are the rounds that CalculiX needed to find balance. "
            + (f.Steps.Any(t => t.Cuts > 0) ? "A number behind + counts the tries without balance, after which the load step was made smaller. " : "")
            + "The marked row is used for the pictures and checks.");
        var t = ConnectionReport.Table(s, 11, 14, 17, 22, 18, 26, 17, 26, 19);
        ConnectionReport.Head(t, "Step", "Load", "Iterations", "Displacement (mm)", "Stress (N/mm²)", "in", "Plastic strain", "in", "Bolt tension / shear (kN)");
        foreach (var step in f.Steps)
        {
            var row = ConnectionReport.Cells(t, step.Number.ToString(), Percent(step.Load), step.Iterations + (step.Cuts > 0 ? " +" + step.Cuts : ""), step.MaxDisplacement.ToString("0.00"),
                step.MaxStress.ToString("0"), step.MaxStressPart, (step.MaxPlasticStrain * 100).ToString("0.00") + " %", step.MaxStrainPart, $"{step.MaxBoltTension / 1e3:0.0} / {step.MaxBoltShear / 1e3:0.0}");
            if (Math.Abs(step.Load - f.LoadFactor) < 1e-4) { row.Shading.Color = ConnectionReport.Grey; row.Format.Font.Bold = true; }
            if (!step.WithinLimit) row.Format.Font.Color = ConnectionReport.Red;
        }
        foreach (int i in new[] { 0, 1, 2, 3, 4, 6, 8 }) t.Columns[i].Format.Alignment = ParagraphAlignment.Right;
        if (f.StopReason != "") s.AddParagraph($"Why it stopped: {Lower(f.StopReason)}.").Format.SpaceBefore = 6;
        s.AddParagraph().Format.SpaceAfter = 0;
        var image = s.AddImage(charts);
        image.Width = "170mm"; image.LockAspectRatio = true;

        static string Lower(string text) => char.ToLowerInvariant(text[0]) + text.Substring(1);
    }

    private static IReadOnlyList<View> Charts(CapPlateFemResult f)
    {
        var start = new[] { (0.0, 0.0) };
        return new[]
        {
            Chart("Load against displacement", "largest displacement (mm)", "load (%)", start.Concat(f.Steps.Select(t => (t.MaxDisplacement, t.Load * 100))).ToList(), null, 100),
            Chart("Plastic strain against load", "load (%)", "plastic strain (%)", start.Concat(f.Steps.Select(t => (t.Load * 100, t.MaxPlasticStrain * 100))).ToList(), (5, "limit 5 %"), 5, 100),
        };
    }

    /// <summary>One line with a dot at every load step, on plain axes.</summary>
    private static View Chart(string title, string across, string up, IReadOnlyList<(double X, double Y)> points, (double Y, string Text)? limit, double atLeastY, double atLeastX = 0)
    {
        const double w = 420, h = 130, text = 11;
        const int blue = 0x2A6FBB, grid = 0xE1E4E8;
        var (stepX, topX) = Axis(Math.Max(atLeastX, points.Max(p => p.X)));
        var (stepY, topY) = Axis(Math.Max(atLeastY, points.Max(p => p.Y)));
        double X(double x) => x / topX * w;
        double Y(double y) => y / topY * h;
        var v = new ViewBuilder { Text = text };
        void Bar(Pt a, Pt b, double width, int colour)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, n = Math.Sqrt(dx * dx + dy * dy);
            if (n < 1e-9) return;
            double ox = -dy / n * width / 2, oy = dx / n * width / 2;
            v.Add(new Polygon(new[] { new Pt(a.X + ox, a.Y + oy), new Pt(b.X + ox, b.Y + oy), new Pt(b.X - ox, b.Y - oy), new Pt(a.X - ox, a.Y - oy) }, Tone.None, Stroke.None, 1, colour));
        }
        for (double y = 0; y <= topY + 1e-9; y += stepY)
        {
            if (y > 0) Bar(new Pt(0, Y(y)), new Pt(w, Y(y)), 0.3, grid);
            v.Add(new Label(new Pt(-6, Y(y)), y.ToString("0.##"), 1, text));
        }
        for (double x = 0; x <= topX + 1e-9; x += stepX) v.Add(new Label(new Pt(X(x), -10), x.ToString("0.##"), 0, text));
        v.Line(0, 0, w, 0, Stroke.Solid);
        v.Line(0, 0, 0, h, Stroke.Solid);
        v.Add(new Label(new Pt(w / 2, -26), across, 0, text));
        v.Add(new Label(new Pt(-38, h / 2), up, 0, text, Vertical: true));
        if (limit is { } l)
        {
            v.Line(0, Y(l.Y), w, Y(l.Y), Stroke.Fail);
            v.Add(new Label(new Pt(4, Y(l.Y) - 9), l.Text, -1, text));
        }
        for (int i = 1; i < points.Count; i++) Bar(new Pt(X(points[i - 1].X), Y(points[i - 1].Y)), new Pt(X(points[i].X), Y(points[i].Y)), 1.4, blue);
        foreach (var p in points.Skip(1))
            v.Add(new Polygon(Enumerable.Range(0, 12).Select(i => new Pt(X(p.X) + 2.6 * Math.Cos(i * Math.PI / 6), Y(p.Y) + 2.6 * Math.Sin(i * Math.PI / 6))).ToArray(), Tone.None, Stroke.None, 1, blue));
        return v.Build(title);
    }

    /// <summary>Round steps, about five, that end above the highest value.</summary>
    private static (double Step, double Top) Axis(double highest)
    {
        double raw = Math.Max(1e-6, highest) / 5, power = Math.Pow(10, Math.Floor(Math.Log10(raw))), f = raw / power;
        double step = (f <= 1 + 1e-9 ? 1 : f <= 2 + 1e-9 ? 2 : f <= 5 + 1e-9 ? 5 : 10) * power;
        return (step, Math.Ceiling(highest / step - 1e-9) * step);
    }

    private static void Results(Section s, CapPlateFemResult f, string pictures)
    {
        s.AddParagraph($"3. Results at {At(f)}", StyleNames.Heading1);
        var image = s.AddImage(pictures);
        image.Width = "170mm"; image.LockAspectRatio = true;
    }

    private static void Checks(Section s, ConnectionDesign d, CapPlateFemResult f)
    {
        s.AddParagraph($"Bolt forces at {At(f)}", StyleNames.Heading1);
        var b = ConnectionReport.Table(s, 70, 33, 33, 34);
        ConnectionReport.Head(b, "Bolt", "Tension (kN)", "Shear along the beam (kN)", "Shear across the beam (kN)");
        foreach (var bolt in f.Bolts)
            ConnectionReport.Cells(b, $"x = {bolt.X:0}, y = {bolt.Y:0} mm", (Math.Max(0, bolt.Axial) / 1e3).ToString("0.0"), (Math.Abs(bolt.ShearX) / 1e3).ToString("0.0"), (Math.Abs(bolt.ShearY) / 1e3).ToString("0.0"));
        for (int i = 1; i < 4; i++) b.Columns[i].Format.Alignment = ParagraphAlignment.Right;

        s.AddParagraph("4. Checks with the FEM results", StyleNames.Heading1);
        var t = ConnectionReport.Table(s, 62, 62, 26, 20);
        ConnectionReport.Head(t, "Check", "Value", "Limit", "Result");
        foreach (var (cells, passes) in ConnectionReport.FemRows(f).Where(r => r.Cells[3] != ""))
        {
            var row = ConnectionReport.Cells(t, cells);
            row.Cells[3].Format.Font.Bold = true; row.Cells[3].Format.Font.Color = passes ? ConnectionReport.Green : ConnectionReport.Red;
        }

        s.AddParagraph("Comparison with the hand formulas", StyleNames.Heading1);
        s.AddParagraph($"The connection report checks each part with the formulas of EN 1993 at 100 % of the load, in the combination that is worst for that part. The FEM results below are for {f.CaseName} at {At(f)}. "
            + "The two methods are independent and simplify in different ways, so bolt forces can differ a lot.");
        var c = ConnectionReport.Table(s, 62, 54, 54);
        ConnectionReport.Head(c, "", "Hand formulas", "FEM");
        static string Load(CheckResult r) => r.Utilization < 0.5 ? "More than twice the load" : $"About {1 / r.Utilization:P0} of the load";
        if (d.Governing.Where(d.IsMemberCheck).OrderByDescending(r => r.Utilization).FirstOrDefault() is { } member)
            ConnectionReport.Cells(c, "Load the beam can carry", $"{Load(member)} ({member.Utilization:P0} used)", f.FullLoad ? "The full load or more" : $"{Percent(f.LoadFactor)}, most strain in the {f.MaxStrainPart}");
        if (d.Governing.Where(r => !d.IsMemberCheck(r)).OrderByDescending(r => r.Utilization).FirstOrDefault() is { } part)
            ConnectionReport.Cells(c, "Load the connection can carry", $"{Load(part)} ({part.Name})", f.FullLoad ? "The full load or more" : "See the line above: the whole model stops at the same load");
        foreach (var (name, _, check) in f.BoltChecks)
        {
            string start = name switch { "tension" => "Bolt tension (", "shear" => "Bolt shear (", _ => "Bolt shear + tension (" };
            var hand = d.Governing.Where(r => r.Name.StartsWith(start)).OrderByDescending(r => r.Utilization).FirstOrDefault();
            static string Used(CheckResult r) => (r.Unit == "N" ? $"{r.Ed / 1e3:0.0} kN, " : "") + $"{r.Utilization:P0} used";
            ConnectionReport.Cells(c, "Bolts: " + name, hand is null ? "Not governing" : Used(hand), Used(check));
        }
    }

    private static void Notes(Section s, CapPlateFemResult f)
    {
        s.AddParagraph("5. Notes and solver", StyleNames.Heading1);
        foreach (string n in ConnectionReport.FemNotes.Select(n => n.Replace("in section 6", "in the connection report"))
            .Append("The beam is not held sideways by friction. At low load it can slide until the bolts touch the hole edges, so the displacement grows quickly in the first steps.")
            .Append("Preliminary: an engineer must check this calculation before it is used.")) Bullet(s, n);
        s.AddParagraph().Format.SpaceAfter = 0;
        var t = ConnectionReport.Table(s, 45, 125);
        ConnectionReport.Pair(t, "Solver", f.SolverVersion);
        ConnectionReport.Pair(t, "Calculation time", $"{f.Seconds / 60:0.0} min");
        ConnectionReport.Pair(t, "Load steps", $"{f.Steps.Count} solved, {f.Steps.Sum(x => x.Iterations)} iterations, {f.Steps.Sum(x => x.Cuts)} tries without balance");
        ConnectionReport.Pair(t, "Balance", $"Column force {f.ColumnReaction / 1e3:0.0} kN in the model, {f.RobotColumnForce / 1e3:0.0} kN in Robot: {f.EquilibriumError * 100:0.00} % difference");
        ConnectionReport.Pair(t, "Solver warnings", f.SolverWarnings.Count == 0 ? "None" : string.Join("\n", f.SolverWarnings.Distinct().Take(8)) + (f.SolverWarnings.Count > 8 ? $"\n{f.SolverWarnings.Count} in total" : ""));
    }

    private static void Bullet(Section s, string text) => ConnectionReport.Bullet(s, text);
}
