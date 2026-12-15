using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.FinPlate;

public sealed class FinPlateType : IConnectionType
{
    public string Name => "Fin plate";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        if (BeamIntoBeam.TryCreate(joint.Members, out reason) is not { } found) return null;
        try { return new FinPlateCase(this, found); }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
    }
}

public sealed class FinPlateCase : ConnectionCase
{
    /// <summary>End moments above this part of the beam's plastic moment get a warning: the connection is designed as a hinge.</summary>
    private const double SmallMoment = 0.05;

    public FinPlateCase(IConnectionType type, BeamIntoBeam joint)
    {
        Type = type; Joint = joint;
        static ISection Section(SectionSize s) => new(s.Name, s.H, s.B, s.Tw, s.Tf, s.R);
        Members = new FinPlateMembers(Section(joint.Primary.Section), SteelGrade.Parse(joint.Primary.Material),
            Section(joint.Secondary.Section), SteelGrade.Parse(joint.Secondary.Material));
        EndForces = joint.Forces.Select(f => new FinPlateForces(f.CaseName, f.V, f.N)).ToList();
    }

    public override IConnectionType Type { get; }
    public BeamIntoBeam Joint { get; }
    public FinPlateMembers Members { get; }
    public IReadOnlyList<FinPlateForces> EndForces { get; }

    public override string Title => "Fin plate, beam into the side of a beam";
    public override string Describe()
    {
        var most = EndForces.OrderByDescending(f => Math.Abs(f.V)).First();
        return $"Beam {Joint.Secondary.Bar}, {MemberText.Of(Joint.Secondary.Section)}, ends against beam {Joint.Primary.Bar}, {MemberText.Of(Joint.Primary.Section)}."
            + Environment.NewLine + $"Largest shear: {K(Math.Abs(most.V))} kN ({most.CaseName}).";
    }
    public override string Bars => $"beam that ends here {Joint.Secondary.Bar}; beam that runs on {Joint.Primary.Bar}";
    public override IReadOnlyList<string> CaseNames => EndForces.Select(f => f.CaseName).ToList();
    public override ForceTable Forces => new("End forces of the beam that ends here. N positive in tension. The fin plate is designed for V and for tension N. V sideways and M are not designed for.",
        new[] { "Combination", "V (kN)", "N (kN)", "V sideways (kN)", "M (kNm)" },
        Joint.Forces.Select(f => (IReadOnlyList<string>)new[] { f.CaseName, K(f.V), K(f.N), K(f.Vy), M(f.My) }).ToList());

    public override IReadOnlyList<string> Warnings
    {
        get
        {
            var list = Joint.Warnings.ToList();
            var (s, steel) = (Members.Secondary, Members.SecondarySteel);
            foreach (var f in Joint.Forces.Where(f => Math.Abs(f.My) > SmallMoment * s.WplY * steel.Fy(s.Tf)))
                list.Add($"{f.CaseName}: the beam end carries {M(Math.Abs(f.My))} kNm in Robot, but a fin plate works as a hinge. Add a release in the model or use a stiffer connection.");
            if (Math.Abs(Members.Primary.H - s.H) > 0.5)
                list.Add("The beams have different depths. The design puts their tops at one level; in Robot their centre lines are at one level.");
            return list;
        }
    }

    public override ConnectionDesign Design(NationalAnnex na) => new FinPlateResult(this, FinPlateDesigner.Design(Members, EndForces, na), na);
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na) =>
        new FinPlateResult(this, FinPlateDesigner.Verify(Members, (FinPlateGeometry)geometry, EndForces, na), na);

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (FinPlateGeometry)geometry;
        const string bolts = "Bolts, mm", plate = "Fin plate, mm", end = "Beam end, mm", notch = "Notches, mm";
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "rows", "Rows", g.Rows, 1, 12),
            FieldOf.Number(bolts, "p1", "Pitch p1", g.P1, 20, 300, 5), FieldOf.Number(bolts, "first", "First bolt", g.FirstBoltFromTop, 10, 1000, 5), FieldOf.Text(bolts, "from beam top"),
            FieldOf.Number(plate, "tp", "Thickness", g.Tp, 4, 40), FieldOf.Number(plate, "e1", "Edge e1", g.E1Plate, 10, 200, 5), FieldOf.Number(plate, "e2", "Edge e2", g.E2Plate, 10, 200, 5),
            FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel), FieldOf.Number(plate, "a", "Weld a", g.WeldThroat, 3, 20),
            FieldOf.Number(end, "gap", "Gap", g.Gap, 0, 100), FieldOf.Number(end, "e2b", "Bolt to end", g.E2Beam, 10, 200, 5),
            FieldOf.Number(notch, "nt", "Top", g.NotchTop, 0, 500, 5), FieldOf.Number(notch, "nb", "Bottom", g.NotchBottom, 0, 500, 5), FieldOf.Number(notch, "nl", "Length", g.NotchLength, 0, 1000, 5),
        };
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        return new FinPlateGeometry(N("tp"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), (int)Math.Round(N("rows")), N("p1"),
            N("first"), N("e1"), N("gap"), N("e2b"), N("e2"), N("a"), N("nt"), N("nb"), N("nl"));
    }
}

/// <summary>A fin plate design as the window and the report see it.</summary>
public sealed class FinPlateResult : ConnectionDesign
{
    private readonly FinPlateCase _case;
    public FinPlateResult(FinPlateCase c, FinPlateDesign design, NationalAnnex na) { _case = c; Design = design; Annex = na; }

    public FinPlateDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Design.Geometry;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing => Design.Outcome.Governing;

    /// <summary>When the web left between the notches fails, no bolts or plate can repair it: say what can.</summary>
    public override IReadOnlyList<string> Warnings =>
        Design.Geometry is { NotchTop: > 0 } or { NotchBottom: > 0 } && Governing.Any(c => !c.Passes && c.Name.StartsWith("Secondary", StringComparison.Ordinal))
            ? new[] { $"The notched web of beam {_case.Joint.Secondary.Bar} is too weak for this force. Consider a web doubler plate, a full-depth end plate with the flanges cut back, or a lower beam {_case.Joint.Secondary.Bar}." }
            : Array.Empty<string>();

    public override string NotChecked => "Not checked: twisting of the beam that runs on, and lateral and local buckling of the notched beam.";
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, SCI P358";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The connection is designed as a hinge. The end moment and the sideways shear from Robot are not designed for.",
        "The tops of both beams are taken at one level. Check this against the drawings.",
        "Twisting of the beam that runs on is not checked. The load comes from one side only.",
        "Lateral buckling and local buckling of the notched beam are not checked.",
    };

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var (m, g) = (Design.Members, Design.Geometry);
            static string Beam(ISection s, SteelGrade steel) => $"{s.Name}, {steel}: h = {s.H:0.#}, b = {s.B:0.#}, tw = {s.Tw:0.#}, tf = {s.Tf:0.#}, r = {s.R:0.#} mm";
            return new[]
            {
                ("Beam that ends here (secondary)", Beam(m.Secondary, m.SecondarySteel)),
                ("Beam that runs on (primary)", Beam(m.Primary, m.PrimarySteel)),
                ("Fin plate", $"{g.Hp:0.#} × {g.PlateWidth:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}. e1 = {g.E1Plate:0.#}, e2 = {g.E2Plate:0.#} mm. Top {g.PlateTopFromBeamTop:0.#} mm below the beam top"),
                ("Bolts", $"{g.Rows} × {g.Bolt} {g.BoltGrade}" + (g.Rows > 1 ? $", p1 = {g.P1:0.#} mm" : "") + $". First bolt {g.FirstBoltFromTop:0.#} mm below the beam top. Holes {g.Bolt.D0:0.#} mm"),
                ("Beam end", $"Gap {g.Gap:0.#} mm, bolts {g.E2Beam:0.#} mm from the beam end, {g.Z:0.#} mm from the weld"),
                ("Weld", $"Fillet weld both sides, throat a = {g.WeldThroat:0.#} mm"),
                ("Notches", $"Top {g.NotchTop:0.#} mm, bottom {g.NotchBottom:0.#} mm, length {g.NotchLength:0.#} mm"),
            };
        }
    }

    public override IReadOnlyList<View> Views() => FinPlateViews.All(Design);
    public override View View3D(double yaw = 35, double pitch = 18) => FinPlateViews.Create3D(Design, yaw, pitch);
}
