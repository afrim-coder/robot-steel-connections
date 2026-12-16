using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.BasePlate;

public sealed class BasePlateType : IConnectionType
{
    public string Name => "Column base plate";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        reason = "";
        if (joint.Support is null) return Fail("the node has no support", out reason);
        if (joint.Members.Count != 1) return Fail($"expected only a column at the support, found {joint.Members.Count} bar ends", out reason);
        var c = joint.Members[0];
        if (c.Dz < 0.9999) return Fail("the bar does not stand upright on the support", out reason);
        if (c.Section.Shape != SectionShape.Box) return Fail($"the column {c.Section.Name} is not a square or rectangular hollow section", out reason);
        if (Math.Abs(c.Section.Tw - c.Section.Tf) > 0.01) return Fail("the column walls have different thicknesses", out reason);
        if (c.Forces.Count == 0) return Fail("there are no ULS combinations", out reason);
        SteelGrade steel;
        try { steel = SteelGrade.Parse(c.Material); }
        catch (ArgumentException ex) { return Fail(ex.Message, out reason); }

        // Plate x = the column's local z (its depth H), y = local y. So x takes Vz and My.
        var members = new BasePlateMembers(new RhsSection(c.Section.Name, c.Section.H, c.Section.B, c.Section.Tw), steel);
        var forces = c.Forces.Select(f => new BasePlateForces(f.CaseName, f.N, f.Vz, f.Vy, f.Mz, f.My)).ToList();
        return new BasePlateCase(this, c, joint.Support, members, forces);
    }

    private static ConnectionCase? Fail(string why, out string reason) { reason = why; return null; }
}

public sealed class BasePlateCase : ConnectionCase
{
    private static readonly Concrete[] Classes = { Concrete.C20_25, Concrete.C25_30, Concrete.C30_37, new("C35/45", 35) };
    private readonly JointMember _column;
    private readonly string _support;

    public BasePlateCase(IConnectionType type, JointMember column, string support, BasePlateMembers members, IReadOnlyList<BasePlateForces> forces)
    { Type = type; _column = column; _support = support; Members = members; ColumnForces = forces; }

    public override IConnectionType Type { get; }
    public BasePlateMembers Members { get; }
    public IReadOnlyList<BasePlateForces> ColumnForces { get; }

    public override string Title => "Pinned column base plate";
    public override string Describe()
    {
        var down = ColumnForces.OrderBy(f => f.N).First();
        var up = ColumnForces.OrderByDescending(f => f.N).First();
        return $"Column {_column.Bar}, {MemberText.Of(_column.Section)}, on a concrete foundation. Support in Robot: {_support}." + Environment.NewLine
            + (down.N < 0 ? $"Largest compression: {K(-down.N)} kN ({down.CaseName})." : "No compression.")
            + (up.N > 0 ? $" Largest uplift: {K(up.N)} kN ({up.CaseName})." : "");
    }
    public override string Bars => "column " + _column.Bar;
    public override IReadOnlyList<string> CaseNames => ColumnForces.Select(f => f.CaseName).ToList();
    public override ForceTable Forces => new("N positive in tension. x is along the column's local z axis, y along its local y axis. A pinned base carries no moments.",
        new[] { "Combination", "N (kN)", "V along x (kN)", "V along y (kN)", "M along x (kNm)", "M along y (kNm)" },
        ColumnForces.Select(f => (IReadOnlyList<string>)new[] { f.CaseName, K(f.N), K(f.Vx), K(f.Vy), M(f.My), M(f.Mx) }).ToList());

    public override ConnectionDesign Design(NationalAnnex na) => new BasePlateResult(this, BasePlateDesigner.Design(Members, ColumnForces, na), na);
    public override IConnectionGeometry StartSizes(NationalAnnex na) => BasePlateDesigner.Design(Members, Array.Empty<BasePlateForces>(), na).Geometry;
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na) =>
        new BasePlateResult(this, BasePlateDesigner.Verify(Members, (BasePlateGeometry)geometry, ColumnForces, na), na);

    protected override IReadOnlyList<PartSlot> MakeSlots()
    {
        string column = $"column {_column.Bar}";
        return new[]
        {
            new PartSlot("plate:base", column, $"Base plate under {column}", "lp", "bp", "tp", "steel"),
            new PartSlot("weld:base", column, $"Weld between the base plate and {column}", "a") { On = new[] { "plate:base" }, Without = new Dictionary<string, object> { ["a"] = 0.0 } },
            new PartSlot("anchors:base", column, "Anchors in the foundation", "anchor", "anchorGrade", "px", "py", "concrete", "grout", "fl", "fb") { On = new[] { "plate:base" }, Without = new Dictionary<string, object> { ["grout"] = 0.0 } },
        };
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (BasePlateGeometry)geometry;
        const string anchors = "Anchors (4), mm", plate = "Base plate, mm", weld = "Column weld, mm", concrete = "Foundation, mm";
        return new[]
        {
            FieldOf.Bolt(anchors, "anchor", "Size", g.Anchor), FieldOf.BoltClass(anchors, "anchorGrade", "Grade", g.AnchorGrade),
            FieldOf.Text(anchors, "x, y between anchors"),
            FieldOf.Number(anchors, "px", "x", g.Px, 20, 1500, 5), FieldOf.Number(anchors, "py", "y", g.Py, 20, 1500, 5),
            FieldOf.Number(plate, "lp", "Length x", g.Lp, 50, 2000, 5), FieldOf.Number(plate, "bp", "Width y", g.Bp, 50, 2000, 5),
            FieldOf.Number(plate, "tp", "Thickness", g.Tp, 5, 80), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(weld, "a", "Throat a", g.WeldThroat, 3, 20),
            FieldOf.Choice(concrete, "concrete", "Concrete", g.Concrete.Name, Classes.Select(c => c.Name)),
            FieldOf.Number(concrete, "grout", "Grout", g.GroutThickness, 0, 100, 5), FieldOf.Text(concrete, "Size 0 = not known"),
            FieldOf.Number(concrete, "fl", "Size x", g.FoundationL ?? 0, 0, 10000, 50), FieldOf.Number(concrete, "fb", "Size y", g.FoundationB ?? 0, 0, 10000, 50),
        };
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        double? Known(string key) => N(key) > 0 ? N(key) : null;
        return new BasePlateGeometry(N("tp"), N("lp"), N("bp"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["anchor"]), BoltGrade.Parse((string)v["anchorGrade"]),
            N("px"), N("py"), N("a"), Classes.First(c => c.Name == (string)v["concrete"]), N("grout"), Known("fl"), Known("fb"));
    }
}

/// <summary>A base plate design as the window and the report see it.</summary>
public sealed class BasePlateResult : ConnectionDesign
{
    private readonly BasePlateCase _case;
    public BasePlateResult(BasePlateCase c, BasePlateDesign design, NationalAnnex na) { _case = c; Design = design; Annex = na; }

    public BasePlateDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Design.Geometry;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing => Design.Outcome.Governing;
    public override IReadOnlyList<string> Warnings => Design.Warnings;
    public override IReadOnlyList<string> EarlyWarnings => Array.Empty<string>();   // all of them come from the forces

    private bool SizeKnown => Design.Geometry is { FoundationL: not null, FoundationB: not null };

    public override string NotChecked => "Not checked: the foundation itself, the anchor length in the concrete and buckling of the column.";
    public override string Codes => "EN 1993-1-8, EN 1992-1-1";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The foundation itself (bending, shear, punching, soil) is not checked.",
        "The anchor length and the hold of the anchors in the concrete (EN 1992-4) are not checked. The length in the drawing is only an example.",
        SizeKnown
            ? "The concrete strength includes load spread (α). This needs a column in the middle of the foundation, and a foundation deep enough for EN 1992-1-1 §6.7."
            : "The foundation size is not given, so no extra concrete strength from load spread is used (α = 1).",
        "The grout must be strong enough for βj = 2/3 (EN 1993-1-8 §6.2.5(7)).",
        "Buckling of the column is not checked.",
    };

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var (c, g) = (Design.Members.Column, Design.Geometry);
            return new[]
            {
                ("Column", $"{c.Name}, {Design.Members.ColumnSteel}: {c.H:0.#} mm along x, {c.B:0.#} mm along y, t = {c.T:0.#} mm"),
                ("Base plate", $"{g.Lp:0.#} × {g.Bp:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}"),
                ("Anchors", $"4 × {g.Anchor} {g.AnchorGrade}, {g.Px:0.#} mm apart along x, {g.Py:0.#} mm along y"),
                ("Column weld", $"Fillet weld all round, throat a = {g.WeldThroat:0.#} mm"),
                ("Foundation", $"{g.Concrete.Name}, " + (SizeKnown ? $"{g.FoundationL:0} × {g.FoundationB:0} mm" : "size not given")),
                ("Grout", $"{g.GroutThickness:0.#} mm under the plate"),
            };
        }
    }

    public override IReadOnlyList<View> Views() => BasePlateViews.All(Design);
    public override View View3D(double yaw = 35, double pitch = 18) => BasePlateViews.Create3D(Design, yaw, pitch);
}
