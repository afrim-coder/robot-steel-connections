using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Connections.Cleat;

public sealed class AngleCleatType : IConnectionType
{
    public string Name => "Clip angle";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        try
        {
            if (joint.Members.All(m => Math.Abs(m.Dz) < 0.5))
                return BeamIntoBeam.TryCreate(joint.Members, out reason) is { } beams ? WithRoom(new AngleCleatCase(this, beams), ref reason) : null;
            if (BeamToColumn.TryCreate(joint.Members, out reason) is not { } found) return null;
            if (found.Opposite != null) { reason = "beams end on both sides of the column. This type is only designed for one side"; return null; }
            return WithRoom(new AngleCleatCase(this, BeamIntoBeam.AtColumn(found.ColumnBelow, found.Beam, found.Warnings)), ref reason);
        }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
    }

    /// <summary>The engine has no proposal at all when two bolts do not fit on the beam web.</summary>
    private static AngleCleatCase? WithRoom(AngleCleatCase c, ref string reason)
    {
        try { c.StartSizes(NationalAnnex.Netherlands); return c; }
        catch (InvalidOperationException) { reason = "the beam web has no room for two angles with two rows of bolts"; return null; }
    }
}

/// <summary>Two angles that hold the web of a beam: against the web of a beam that runs on, or against a column flange.</summary>
public sealed class AngleCleatCase : BeamIntoBeamCase
{
    /// <summary>Tension above this part of the shear gets a warning: nothing is checked for it.</summary>
    private const double SmallTension = 0.05;

    public AngleCleatCase(IConnectionType type, BeamIntoBeam joint) : base(type, joint)
    {
        Members = new AngleCleatMembers(Primary, PrimarySteel, Secondary, SecondarySteel);
        EndForces = joint.Forces.Select(f => new AngleCleatForces(f.CaseName, f.V, f.N)).ToList();
    }

    public AngleCleatMembers Members { get; }
    public IReadOnlyList<AngleCleatForces> EndForces { get; }
    /// <summary>The angles are on a column flange, not on the web of a beam.</summary>
    public bool OnColumn => Joint.OnColumn;
    private string Support => OnColumn ? $"the flange of column {Joint.Primary.Bar}" : $"the web of {On}";

    public override string Title => OnColumn ? "Clip angles, beam to a column flange" : "Clip angles, beam into the side of a beam";
    protected override string ForceNote => "The clip angles are designed for V only.";
    public override string Describe() => !OnColumn ? base.Describe()
        : $"Beam {Joint.Secondary.Bar}, {MemberText.Of(Joint.Secondary.Section)}, ends against a flange of column {Joint.Primary.Bar}, {MemberText.Of(Joint.Primary.Section)}."
            + Environment.NewLine + $"Largest shear: {K(EndForces.Max(f => Math.Abs(f.V)))} kN.";
    public override string Bars => OnColumn ? $"beam {Joint.Secondary.Bar}; column {Joint.Primary.Bar}" : base.Bars;
    public override IReadOnlyList<string> Warnings => base.Warnings.Concat(EndForces.Where(f => f.N > SmallTension * Math.Abs(f.V))
        .Select(f => $"{f.CaseName}: the beam pulls with {K(f.N)} kN. The clip angles are not checked for that.")).ToList();

    public override ConnectionDesign Design(NationalAnnex na) => new AngleCleatResult(this, AngleCleatDesigner.Design(Members, EndForces, na, 0, OnColumn), na);
    public override IConnectionGeometry StartSizes(NationalAnnex na) => AngleCleatDesigner.Design(Members, Array.Empty<AngleCleatForces>(), na, 0, OnColumn).Geometry;
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na) =>
        new AngleCleatResult(this, AngleCleatDesigner.Verify(Members, (AngleCleatGeometry)geometry, EndForces, na), na);

    protected override IReadOnlyList<PartSlot> MakeSlots()
    {
        var angles = new[] { "plate:angle" };
        var slots = new List<PartSlot>
        {
            new("plate:angle", End, $"Two angles on the web of {End}", "angle", "steel", "top", "e1"),
            new("bolts:web", End, $"Bolts through the web of {End}", "bolt", "boltGrade", "rows", "p1", "g2") { On = angles },
            new("bolts:support", OnColumn ? $"column {Joint.Primary.Bar}" : On, $"Bolts through {Support}", "bolt", "boltGrade", "rows", "p1", "g1") { On = angles },
        };
        if (OnColumn) slots.Add(new PartSlot(PartSlot.Members, "", "Members", "gap"));
        else
        {
            slots.AddRange(Cuts("", null));
            slots.Add(new PartSlot("stiffener:notch", End, $"Notch stiffeners on {End}", "bs", "ts") { Required = false, Toggle = "stiff", On = new[] { "cut:top", "cut:bottom" } });
            slots.Add(new PartSlot("plate:doubler", End, $"Web doubler plate on {End}", "td") { Required = false, Without = new Dictionary<string, object> { ["td"] = 0.0 }, Start = new Dictionary<string, object> { ["td"] = 8.0 } });
            slots.Add(new PartSlot(PartSlot.Members, "", "Members", "gap", "drop"));
        }
        return slots;
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (AngleCleatGeometry)geometry;
        const string bolts = "Bolts, mm", angles = "Angles, mm", end = "Beam end, mm", extra = "Strengthening, mm";
        var list = new List<InputField>
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "rows", "Rows", g.Rows, 2, 12),   // one row cannot carry the moment
            FieldOf.Number(bolts, "p1", "Pitch p1", g.P1, 20, 300, 5), FieldOf.Number(bolts, "g2", "Heel to bolt g2", g.G2, 15, 200, 5), FieldOf.Number(bolts, "g1", "Heel to bolt g1", g.G1, 15, 200, 5),
            FieldOf.Choice(angles, "angle", "Size", g.Angle.Name, AngleSection.Standard.Select(a => a.Name)), FieldOf.Steel(angles, "steel", "Steel", g.AngleSteel),
            FieldOf.Number(angles, "top", "Top", g.CleatTopFromBeamTop, 0, 1000, 5), FieldOf.Text(angles, "from beam top"), FieldOf.Number(angles, "e1", "Bolt to end e1", g.E1, 10, 200, 5),
        };
        if (!OnColumn)
            list.AddRange(new[] { FieldOf.Number(end, "nt", "Notch top", g.NotchTop, 0, 500, 5), FieldOf.Number(end, "nb", "bottom", g.NotchBottom, 0, 500, 5), FieldOf.Number(end, "nl", "length", g.NotchLength, 0, 1000, 5) });
        list.Add(FieldOf.Number(end, "gap", "Gap", g.Gap, 0, 50));
        if (!OnColumn)
            list.AddRange(new[]
            {
                FieldOf.Number(end, "drop", "Level drop", g.SecondaryTopDrop, 0, 1000, 5), FieldOf.Check(extra, "stiff", "Notch stiffeners", g.HasNotchStiffeners),
                FieldOf.Number(extra, "bs", "Width", g.HasNotchStiffeners ? g.NotchStiffenerOutstand : Math.Floor(((Secondary.B - Secondary.Tw) / 2 - 10) / 5) * 5, 10, 500, 5, "stiff"),
                FieldOf.Number(extra, "ts", "Thickness", g.HasNotchStiffeners ? g.NotchStiffenerThickness : 8, 4, 60, 1, "stiff"),
                FieldOf.Number(extra, "td", "Web doubler", g.WebDoublerThickness, 0, 40), FieldOf.Text(extra, "0 = none"),
            });
        return list;
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        double Beam(string key) => OnColumn ? 0 : N(key);   // no notches and level at a column
        bool stiff = !OnColumn && (bool)v["stiff"];
        return new AngleCleatGeometry(AngleSection.Standard.First(a => a.Name == (string)v["angle"]), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]),
            (int)Math.Round(N("rows")), N("p1"), N("e1"), N("top"), N("g1"), N("g2"), N("gap"), Beam("nt"), Beam("nb"), Beam("nl"), Beam("drop"), OnColumn,
            stiff ? N("bs") : 0, stiff ? N("ts") : 0, Beam("td"));
    }
}

/// <summary>A clip angle design as the window and the report see it.</summary>
public sealed class AngleCleatResult : ConnectionDesign
{
    private readonly AngleCleatCase _case;
    public AngleCleatResult(AngleCleatCase c, AngleCleatDesign design, NationalAnnex na)
    {
        _case = c; Design = design; Annex = na;
    }

    public AngleCleatDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Design.Geometry;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing => Design.Outcome.Governing;

    public override IReadOnlyList<string> EarlyWarnings => Array.Empty<string>();   // all of them come from the forces
    public override IReadOnlyList<string> Warnings => _case.OnColumn ? EarlyWarnings
        : new[] { BeamIntoBeamCase.Twist(_case.Joint.Primary.Bar, _case.EndForces.Max(f => Math.Abs(f.V)) * Design.Members.Support.Tw / 2) };

    public override string NotChecked => _case.OnColumn ? "Not checked: the column itself, and tension in the beam." : "Not checked: twisting of the beam that runs on, buckling of the notched beam, and tension in the beam.";
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, SCI P358";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The connection is designed as a hinge. The end moment, the axial force and the sideways shear from Robot are not designed for.",
        "Both angles are equal and bolted to both members. Welded angles and a single angle are not calculated.",
    }.Concat(_case.OnColumn
        ? new[] { "The column itself is not checked. The shear acts at its flange. If Robot has the joint at the centre line of the column, the column also gets a bending moment of V · h / 2." }
        : new[]
        {
            BeamIntoBeamCase.Level(Design.Geometry.SecondaryTopDrop),
            "Twisting of the beam that runs on is not checked. The load comes from one side only.",
            "Lateral buckling and local buckling of the notched beam are not checked.",
        }).ToList();

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var (m, g) = (Design.Members, Design.Geometry);
            var list = new List<(string, string)>
            {
                ("Beam that ends here", BeamIntoBeamCase.Beam(m.Secondary, m.SecondarySteel)),
                (_case.OnColumn ? "Column" : "Beam that runs on", BeamIntoBeamCase.Beam(m.Support, m.SupportSteel)),
                ("Angles", $"2 × {g.Angle.Name}, {g.Lc:0.#} mm long, {g.AngleSteel}. Top {g.CleatTopFromBeamTop:0.#} mm below the beam top, e1 = {g.E1:0.#} mm"),
                ("Bolts, beam web", $"{g.Rows} {g.Bolt} {g.BoltGrade}, p1 = {g.P1:0.#} mm, {g.G2:0.#} mm from the heel. Holes {g.Bolt.D0:0.#} mm"),
                (_case.OnColumn ? "Bolts, column flange" : "Bolts, other beam", $"{g.Rows} rows × 2 {g.Bolt} {g.BoltGrade}, p1 = {g.P1:0.#} mm, {g.G1:0.#} mm from the heel. Holes {g.Bolt.D0:0.#} mm"),
                ("Gap", $"{g.Gap:0.#} mm between the beam end and the " + (_case.OnColumn ? "column" : "web of the other beam")),
            };
            if (!_case.OnColumn) list.Add(("Notches", $"Top {g.NotchTop:0.#} mm, bottom {g.NotchBottom:0.#} mm, length {g.NotchLength:0.#} mm"));
            if (g.HasNotchStiffeners) list.Add(("Notch stiffeners", $"Both sides of the web along each notch, {g.NotchStiffenerOutstand:0.#} × {g.NotchStiffenerThickness:0.#} mm, {m.SecondarySteel}, {g.NotchLength:0.#} mm past the notch"));
            if (g.WebDoublerThickness > 0) list.Add(("Web doubler", $"{g.WebDoublerThickness:0.#} mm on one side of the web, between the web and the angle, {m.SecondarySteel}, {g.NotchLength:0.#} mm past the notch"));
            return list;
        }
    }

    public override IReadOnlyList<View> Views() => AngleCleatViews.All(Design);
    public override View View3D(double yaw = 35, double pitch = 18) => AngleCleatViews.Create3D(Design, yaw, pitch);
}
