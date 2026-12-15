using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Reporting;
using SteelConnections.Fem;

namespace SteelConnections.Reporting;

/// <summary>Project data printed in the report.</summary>
/// <param name="EditedByUser">True if the geometry is the user's own version, not the program's proposal.</param>
/// <param name="Warnings">Warnings from reading the model, e.g. results out of date.</param>
public sealed record ReportInfo(string Project, string ModelFile, int Node, string BeamBars, int ColumnBar, DateTime Date,
    string RobotVersion, string PluginVersion, string PreparedBy, bool EditedByUser, IReadOnlyList<string> Warnings);

/// <summary>Full PDF calculation report for a cap plate connection.</summary>
public static class CapPlateReport
{
    private static readonly Color Red = Color.FromRgb(185, 25, 25), Green = Color.FromRgb(20, 110, 50), Grey = Color.FromRgb(235, 238, 242);

    /// <summary>What this calculation does not cover. Also the place to add a new limitation.</summary>
    public static readonly string[] Limitations =
    {
        "Preliminary: an engineer must check this design before it is used for fabrication or construction.",
        "The Netherlands National Annex values must still be verified against the current official text.",
        "Only the manual ULS combinations in the Robot model are used. Robot's automatic code combinations are not read.",
        "Buckling of the column is not checked.",
        "Lateral torsional buckling of the beam is not checked.",
        "The beam is only checked in bending with shear at this column, not along its length.",
    };

    public static void Save(string path, CapPlateDesign d, IReadOnlyList<CapPlateForces> forces, ReportInfo info,
        CapPlateFemResult? fem = null)
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        string sketch = Path.Combine(Path.GetTempPath(), "SteelConnections-" + Guid.NewGuid().ToString("N") + ".pdf"), colours = Path.ChangeExtension(sketch, ".fem.pdf");
        try
        {
            SaveSketch(sketch, CapPlateViews.All(d).Concat(new[] { CapPlate3D.Create(d) with { Title = "3D view" } }).ToList(), 2, 190);
            if (fem != null)
                SaveSketch(colours, new[] { FemPlot.Create(fem, FemMap.Stress), FemPlot.Create(fem, FemMap.PlasticStrain), FemPlot.Create(fem, FemMap.Displacement) }, 1, 225);
            var renderer = new PdfDocumentRenderer { Document = Build(d, forces, info, sketch, fem, colours) };
            renderer.RenderDocument();
            renderer.PdfDocument.Save(path);
        }
        finally { foreach (string f in new[] { sketch, colours }) if (File.Exists(f)) File.Delete(f); }
    }

    private static void SaveSketch(string path, IReadOnlyList<View> views, int columns, double heightMm)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = XUnit.FromMillimeter(170); page.Height = XUnit.FromMillimeter(heightMm);
        using (var g = XGraphics.FromPdfPage(page))
        {
            double w = page.Width.Point / columns, h = page.Height.Point / Math.Ceiling(views.Count / (double)columns);
            for (int i = 0; i < views.Count; i++)
            {
                var cell = new XRect(i % columns * w, i / columns * h, w, h);
                g.DrawRectangle(new XPen(XColors.LightGray, 0.5), cell);
                PdfViews.Draw(g, views[i], cell);
            }
        }
        doc.Save(path);
    }

    private static Document Build(CapPlateDesign d, IReadOnlyList<CapPlateForces> forces, ReportInfo info, string sketch,
        CapPlateFemResult? fem, string colours)
    {
        var doc = new Document();
        doc.Info.Title = $"Cap plate connection, node {info.Node}, {info.Project}";
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Arial"; normal.Font.Size = 9; normal.ParagraphFormat.SpaceAfter = 3;
        var h1 = doc.Styles[StyleNames.Heading1]!;
        h1.Font.Size = 13; h1.Font.Bold = true; h1.ParagraphFormat.SpaceBefore = 12; h1.ParagraphFormat.SpaceAfter = 5; h1.ParagraphFormat.KeepWithNext = true;

        var s = doc.AddSection();
        s.PageSetup = doc.DefaultPageSetup.Clone();
        s.PageSetup.PageFormat = PageFormat.A4;
        s.PageSetup.LeftMargin = s.PageSetup.RightMargin = "20mm"; s.PageSetup.TopMargin = "22mm"; s.PageSetup.BottomMargin = "20mm";
        var header = s.Headers.Primary.AddParagraph($"{info.Project}  |  Node {info.Node}  |  Cap plate connection");
        header.Format.Font.Size = 8; header.Format.Borders.Bottom.Width = 0.5;
        var footer = s.Footers.Primary.AddParagraph("PRELIMINARY, not for construction.  Page ");
        footer.AddPageField(); footer.AddText(" of "); footer.AddNumPagesField();
        footer.Format.Font.Size = 8; footer.Format.Alignment = ParagraphAlignment.Center;

        Front(s, d, info);
        s.AddPageBreak();
        s.AddParagraph("1. Connection", StyleNames.Heading1);
        s.AddParagraph((info.EditedByUser ? "Geometry entered by the user: " : "Geometry proposed by the program: ") + d.Geometry.Describe()
            + (d.Geometry.Stiffeners is null ? "." : $", stiffener welds a = {d.Geometry.StiffenerWeldThroat:0}.") + " Parts drawn in red fail a check.");
        var image = s.AddImage(sketch);
        image.Width = "170mm"; image.LockAspectRatio = true;

        s.AddPageBreak();
        Input(s, d, forces, info);
        Summary(s, d);
        s.AddParagraph("6. Checks in detail", StyleNames.Heading1);
        foreach (var c in ByUtilization(d)) Detail(s, c);
        Detailing(s, d);
        if (fem != null) Fem(s, fem, colours);
        return doc;
    }

    /// <summary>FEM results as text: name, value, limit, result.</summary>
    public static IEnumerable<(string[] Cells, bool Passes)> FemRows(CapPlateFemResult f)
    {
        yield return (new[] { "Load carried", f.LoadFactor.ToString("P0"), "100 %", f.FullLoad ? "OK" : "FAILS" }, f.FullLoad);
        yield return (new[] { $"Largest plastic strain ({f.MaxStrainPart})", (f.MaxPlasticStrain * 100).ToString("0.00") + " %", "5 %", f.StrainCheck.Passes ? "OK" : "FAILS" }, f.StrainCheck.Passes);
        yield return (new[] { $"Largest stress ({f.MaxStressPart})", f.MaxStress.ToString("0") + " N/mm²", "", "" }, true);
        yield return (new[] { "Largest displacement", f.MaxDisplacement.ToString("0.0") + " mm", "", "" }, true);
        foreach (var b in f.Bolts)
            yield return (new[] { $"Bolt at x = {b.X:0}, y = {b.Y:0} mm", $"tension {Math.Max(0, b.Axial) / 1e3:0.0} kN, shear {b.Shear / 1e3:0.0} kN", "", "" }, true);
        foreach (var (name, b, c) in f.BoltChecks)
            yield return (new[] { $"FEM bolt forces: {name} (bolt x = {b.X:0}, y = {b.Y:0})",
                c.Unit == "N" ? $"{c.Ed / 1e3:0.0} kN, {c.Utilization:P0} used" : $"{c.Utilization:P0} used",
                c.Unit == "N" ? $"{c.Rd / 1e3:0.0} kN" : "100 %", c.Passes ? "OK" : "FAILS" }, c.Passes);
        bool balanced = Math.Abs(f.EquilibriumError) < 0.02;
        yield return (new[] { "Column force, FEM against Robot", $"{f.ColumnReaction / 1e3:0.0} kN / {f.RobotColumnForce / 1e3:0.0} kN", "2 % difference", balanced ? "OK" : "FAILS" }, balanced);
    }

    /// <summary>What to know before using the FEM numbers.</summary>
    public static readonly string[] FemNotes =
    {
        "Solid elements with yielding steel (hardening E/1000). Beam and cap plate press on each other but can separate.",
        "Displacements are relative to the column end of the model, not to the building.",
        "Welds are not modelled. They are checked in section 6.",
        "Bolts are elastic and not tightened. They start in the middle of normal holes (EN 1090-2) and carry shear only after the hole clearance is used up.",
        "There is no friction between beam and cap plate. FEM bolt tension already includes prying. The bolts are checked with EN 1993-1-8 Table 3.4.",
        "Close to failure the strain grows very fast with the load, so its value there is approximate. The load carried is the result to use.",
        "The root radius of the beam is left out, which makes the beam slightly weaker.",
    };

    private static void Fem(Section s, CapPlateFemResult f, string colours)
    {
        s.AddPageBreak();
        s.AddParagraph("8. FEM calculation", StyleNames.Heading1);
        s.AddParagraph($"Elastic-plastic FEM of the connection, solved with CalculiX, for {f.CaseName}. EN 1993-1-5 Annex C limits the plastic strain to 5 %. "
            + (f.Passes ? "The full load is carried within this limit. " : $"The full load is not carried. {f.StopReason}. ") + $"The values below are at {f.LoadFactor:P0} of the load.");
        var t = Table(s, 62, 62, 26, 20);
        Head(t, "Result", "Value", "Limit", "Result");
        foreach (var (cells, passes) in FemRows(f))
        {
            var row = Cells(t, cells);
            row.Cells[3].Format.Font.Bold = true; row.Cells[3].Format.Font.Color = passes ? Green : Red;
        }
        s.AddParagraph().Format.SpaceAfter = 0;
        foreach (string n in FemNotes)
        {
            var p = s.AddParagraph("•\t" + n);
            p.Format.LeftIndent = "5mm"; p.Format.FirstLineIndent = "-5mm"; p.Format.TabStops.AddTabStop("5mm");
        }
        s.AddPageBreak();
        var image = s.AddImage(colours);
        image.Width = "170mm"; image.LockAspectRatio = true;
    }

    private static void Front(Section s, CapPlateDesign d, ReportInfo info)
    {
        var title = s.AddParagraph("Steel connection calculation");
        title.Format.Font.Size = 20; title.Format.Font.Bold = true; title.Format.SpaceAfter = 2;
        var sub = s.AddParagraph($"Cap plate under a continuous beam, node {info.Node}");
        sub.Format.Font.Size = 12; sub.Format.SpaceAfter = 10;

        var t = Table(s, 45, 125);
        Pair(t, "Project", info.Project); Pair(t, "Robot model", info.ModelFile);
        Pair(t, "Node", info.Node.ToString()); Pair(t, "Beam bars / column bar", $"{info.BeamBars} / {info.ColumnBar}");
        Pair(t, "Code", "EN 1993-1-8, EN 1993-1-1, EN 1993-1-5"); Pair(t, "National annex", $"{d.Annex.Name}: {d.Annex.Reference}");
        Pair(t, "Date", info.Date.ToString("yyyy-MM-dd HH:mm")); Pair(t, "Prepared by", info.PreparedBy);
        Pair(t, "Robot version", info.RobotVersion); Pair(t, "Plugin version", info.PluginVersion);
        s.AddParagraph();

        var critical = d.CriticalConnectionCheck;
        Box(s, d.ConnectionPasses ? Green : Red, d.ConnectionPasses ? "CONNECTION PASSES THE CHECKS IN THIS REPORT" : "CONNECTION FAILS",
            critical is null ? "" : $"Highest utilization {critical.Utilization:P0}: {critical.Name}, combination {critical.GoverningCombination}.");
        if (!d.BeamMemberPasses)
        {
            var b = d.Outcome.Governing.First(CapPlateDesign.IsMemberCheck);
            var (ed, rd, unit) = CheckFormat.Values(b);
            Box(s, Red, "THE BEAM ITSELF IS OVERLOADED AT THIS COLUMN",
                $"Bending {ed} {unit} against a resistance of {rd} {unit}: {b.Utilization:P0}. No connection can fix this. The beam or the loads must change, and the connection must then be designed again.");
        }
        foreach (string w in info.Warnings) Box(s, Red, "WARNING", w);

        s.AddParagraph("Limitations", StyleNames.Heading1);
        foreach (string l in Limitations)
        {
            var p = s.AddParagraph("•\t" + l);
            p.Format.LeftIndent = "5mm"; p.Format.FirstLineIndent = "-5mm"; p.Format.TabStops.AddTabStop("5mm");
        }
    }

    private static void Input(Section s, CapPlateDesign d, IReadOnlyList<CapPlateForces> forces, ReportInfo info)
    {
        var (b, c, g) = (d.Members.Beam, d.Members.Column, d.Geometry);
        s.AddParagraph("2. Members and materials", StyleNames.Heading1);
        var t = Table(s, 45, 125);
        Pair(t, "Beam", $"{b.Name}, {d.Members.BeamSteel}: h = {b.H:0.#}, b = {b.B:0.#}, tw = {b.Tw:0.#}, tf = {b.Tf:0.#}, r = {b.R:0.#} mm. Wpl,y = {b.WplY / 1e3:0.0} cm³");
        Pair(t, "Column", $"{c.Name}, {d.Members.ColumnSteel}: {c.H:0.#} mm along the beam, {c.B:0.#} mm across, t = {c.T:0.#} mm");
        Pair(t, "Cap plate", $"{g.Lp:0.#} × {g.Bp:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}");
        Pair(t, "Bolts", $"4 × {g.Bolt} {g.BoltGrade}, p = {g.P:0.#} mm along the beam, g = {g.G:0.#} mm across. Holes {g.Bolt.D0:0.#} mm. e1 = {g.E1:0.#}, e2 = {g.E2Plate:0.#} mm");
        Pair(t, "Column weld", $"Fillet weld all round, throat a = {g.ColumnWeldThroat:0.#} mm." + (g.ContactBearing ? " Column end machined: compression goes through contact." : ""));
        Pair(t, "Beam stiffeners", g.Stiffeners is { } st
            ? $"One each side of the web: {st.Bs:0.#} × {st.Ts:0.#} mm, {g.PlateSteel}, corner cut {st.Snipe:0.#} mm, fillet welds to the web a = {g.StiffenerWeldThroat:0.#} mm" : "None");

        s.AddParagraph("3. Partial factors", StyleNames.Heading1);
        s.AddParagraph($"γM0 = {d.Annex.GammaM0:0.00},  γM1 = {d.Annex.GammaM1:0.00},  γM2 = {d.Annex.GammaM2:0.00}.  {d.Annex.Name}: {d.Annex.Reference}.");

        s.AddParagraph("4. Design forces at the node", StyleNames.Heading1);
        s.AddParagraph($"Read from Robot for each ULS combination ({forces.Count}). N positive in tension. \"In plane\" is bending or shear along the beam. Beam values are the largest of both sides.");
        var f = Table(s, 44, 18, 18, 18, 18, 18, 18, 18);
        Head(f, "Combination", "Column N (kN)", "V in plane (kN)", "V across (kN)", "M in plane (kNm)", "M across (kNm)", "Beam M (kNm)", "Beam V (kN)");
        foreach (var x in forces)
            Cells(f, x.CaseName, K(x.NColumn), K(x.Vx), K(x.Vy), M(x.MAboutY), M(x.MAboutX), M(x.MBeam), K(x.VBeam));
        for (int i = 1; i < 8; i++) f.Columns[i].Format.Alignment = ParagraphAlignment.Right;

        static string K(double n) => (n / 1e3).ToString("0.0");
        static string M(double nmm) => (nmm / 1e6).ToString("0.0");
    }

    private static void Summary(Section s, CapPlateDesign d)
    {
        s.AddParagraph("5. Summary of checks", StyleNames.Heading1);
        var t = Table(s, 72, 20, 20, 14, 16, 14, 14);
        Head(t, "Check", "Design value", "Resistance", "Unit", "Utilization", "Result", "Section");
        foreach (var c in ByUtilization(d).Concat(d.Detailing.OrderByDescending(c => c.Utilization)))
        {
            var (ed, rd, unit) = CheckFormat.Values(c);
            var row = Cells(t, c.Name, ed, rd, unit, c.Utilization.ToString("0.00"), c.Passes ? "PASS" : "FAIL", d.Detailing.Contains(c) ? "7" : "6");
            row.Cells[5].Format.Font.Bold = true;
            row.Cells[5].Format.Font.Color = c.Passes ? Green : Red;
        }
        foreach (int i in new[] { 1, 2, 4 }) t.Columns[i].Format.Alignment = ParagraphAlignment.Right;
    }

    private static void Detail(Section s, CheckResult c)
    {
        var (ed, rd, unit) = CheckFormat.Values(c);
        var t = Table(s, 28, 142);
        var head = t.AddRow();
        head.Cells[0].MergeRight = 1; head.Shading.Color = Grey; head.KeepWith = 5;
        head.Cells[0].AddParagraph(c.Name).Format.Font.Bold = true;
        Pair(t, "Clause", c.Clause); Pair(t, "Formula", c.Formula); Pair(t, "Values", c.Substitution);
        Pair(t, "Combination", c.GoverningCombination ?? "All");
        var result = Pair(t, "Result", $"{ed}{With(unit)} against {rd}{With(unit)}: utilization {c.Utilization:0.00}, {(c.Passes ? "PASS" : "FAIL")}");
        result.Cells[1].Format.Font.Bold = true; result.Cells[1].Format.Font.Color = c.Passes ? Green : Red;
        s.AddParagraph().Format.SpaceAfter = 0;

        static string With(string unit) => unit == "-" ? "" : " " + unit;
    }

    private static void Detailing(Section s, CapPlateDesign d)
    {
        s.AddParagraph("7. Spacing and clearances", StyleNames.Heading1);
        var t = Table(s, 60, 34, 30, 16, 16, 14);
        Head(t, "Check", "Rule", "Clause", "Required (mm)", "Provided (mm)", "Result");
        foreach (var c in d.Detailing)
        {
            var (ed, rd, _) = CheckFormat.Values(c);
            var row = Cells(t, c.Name.Replace("Detailing: ", ""), c.Formula, c.Clause, ed, rd, c.Passes ? "PASS" : "FAIL");
            row.Cells[5].Format.Font.Bold = true; row.Cells[5].Format.Font.Color = c.Passes ? Green : Red;
        }
    }

    private static IEnumerable<CheckResult> ByUtilization(CapPlateDesign d) => d.Outcome.Governing.OrderByDescending(c => c.Utilization);

    // ---- layout helpers

    private static Table Table(Section s, params double[] widthsMm)
    {
        var t = s.AddTable();
        t.Borders.Width = 0.4; t.Borders.Color = Color.FromRgb(190, 195, 200);
        t.TopPadding = t.BottomPadding = 1.5; t.Format.SpaceAfter = 0; t.Format.Font.Size = 8.5;
        foreach (double w in widthsMm) t.AddColumn(Unit.FromMillimeter(w));
        return t;
    }
    private static Row Cells(Table t, params string[] text)
    {
        var r = t.AddRow();
        for (int i = 0; i < text.Length; i++) r.Cells[i].AddParagraph(text[i]);
        return r;
    }
    private static void Head(Table t, params string[] text)
    {
        var r = Cells(t, text);
        r.HeadingFormat = true; r.Format.Font.Bold = true; r.Shading.Color = Grey;
    }
    private static Row Pair(Table t, string name, string value)
    {
        var r = Cells(t, name, value);
        r.Cells[0].Format.Font.Color = Color.FromRgb(90, 95, 105);
        return r;
    }
    private static void Box(Section s, Color color, string title, string text)
    {
        var p = s.AddParagraph();
        p.AddFormattedText(title, TextFormat.Bold).Color = color;
        if (text != "") { p.AddLineBreak(); p.AddText(text); }
        p.Format.Borders.Width = 1.2; p.Format.Borders.Color = color; p.Format.Borders.Distance = 5;
        p.Format.SpaceBefore = 8; p.Format.SpaceAfter = 8; p.Format.LeftIndent = p.Format.RightIndent = 6;
    }
}
