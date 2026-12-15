using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Connections.HeaderPlate;

public sealed class HeaderPlateType : IConnectionType
{
    public string Name => "Header plate";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        if (BeamIntoBeam.TryCreate(joint.Members, out reason) is not { } found) return null;
        try { return new HeaderPlateCase(this, found); }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
    }
}

public sealed class HeaderPlateCase : BeamIntoBeamCase
{
    /// <summary>Tension above this part of the shear gets a warning: only the weld is checked for it.</summary>
    private const double SmallTension = 0.05;

    public HeaderPlateCase(IConnectionType type, BeamIntoBeam joint) : base(type, joint)
    {
        Members = new HeaderPlateMembers(Primary, PrimarySteel, Secondary, SecondarySteel);
        EndForces = joint.Forces.Select(f => new HeaderPlateForces(f.CaseName, f.V, f.N)).ToList();
    }

    public HeaderPlateMembers Members { get; }
    public IReadOnlyList<HeaderPlateForces> EndForces { get; }

    public override string Title => "Header plate (short end plate), beam into the side of a beam";
    protected override string ForceNote => "The header plate is designed for V. N is only checked in the weld.";
    public override IReadOnlyList<string> Warnings => base.Warnings.Concat(EndForces.Where(f => f.N > SmallTension * Math.Abs(f.V))
        .Select(f => $"{f.CaseName}: the beam pulls with {K(f.N)} kN. Bolts and plate are not checked for that.")).ToList();

    public override ConnectionDesign Design(NationalAnnex na) => new HeaderPlateResult(this, HeaderPlateDesigner.Design(Members, EndForces, na), na);
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na) =>
        new HeaderPlateResult(this, HeaderPlateDesigner.Verify(Members, (HeaderPlateGeometry)geometry, EndForces, na), na);

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (HeaderPlateGeometry)geometry;
        const string bolts = "Bolts (2 columns), mm", plate = "Header plate, mm", notch = "Beam end, mm", extra = "Strengthening, mm";
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "rows", "Rows", g.Rows, 1, 12),
            FieldOf.Number(bolts, "p1", "Pitch p1", g.P1, 20, 300, 5), FieldOf.Number(bolts, "p3", "Gauge p3", g.P3, 20, 300, 5), FieldOf.Number(bolts, "e1", "Edge e1", g.E1, 10, 200, 5),
            FieldOf.Number(plate, "tp", "Thickness", g.Tp, 4, 40), FieldOf.Number(plate, "bp", "Width", g.Bp, 40, 500, 5), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(plate, "top", "Top", g.PlateTopFromBeamTop, 0, 1000, 5), FieldOf.Text(plate, "from beam top"), FieldOf.Number(plate, "a", "Weld a", g.WeldThroat, 3, 20),
            FieldOf.Number(notch, "nt", "Notch top", g.NotchTop, 0, 500, 5), FieldOf.Number(notch, "nb", "bottom", g.NotchBottom, 0, 500, 5), FieldOf.Number(notch, "nl", "length", g.NotchLength, 0, 1000, 5),
            FieldOf.Number(notch, "drop", "Level drop", g.SecondaryTopDrop, 0, 1000, 5),
            FieldOf.Check(extra, "stiff", "Notch stiffeners", g.HasNotchStiffeners),
            FieldOf.Number(extra, "bs", "Width", g.HasNotchStiffeners ? g.NotchStiffenerOutstand : Math.Floor(((Secondary.B - Secondary.Tw) / 2 - 10) / 5) * 5, 10, 500, 5, "stiff"),
            FieldOf.Number(extra, "ts", "Thickness", g.HasNotchStiffeners ? g.NotchStiffenerThickness : 8, 4, 60, 1, "stiff"),
            FieldOf.Number(extra, "td", "Web doubler", g.WebDoublerThickness, 0, 40), FieldOf.Text(extra, "0 = none"),
        };
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        bool stiff = (bool)v["stiff"];
        return new HeaderPlateGeometry(N("tp"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), (int)Math.Round(N("rows")), N("p1"), N("p3"),
            N("top"), N("e1"), N("bp"), N("a"), N("nt"), N("nb"), N("nl"), N("drop"), stiff ? N("bs") : 0, stiff ? N("ts") : 0, N("td"));
    }
}

/// <summary>A header plate design as the window and the report see it.</summary>
public sealed class HeaderPlateResult : ConnectionDesign
{
    /// <summary>How far stiffeners and doubler go on past the notch, mm. The calculation does not check it.</summary>
    internal const double PastNotch = 100;

    private readonly HeaderPlateCase _case;
    public HeaderPlateResult(HeaderPlateCase c, HeaderPlateDesign design, NationalAnnex na) { _case = c; Design = design; Annex = na; }

    public HeaderPlateDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Design.Geometry;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing => Design.Outcome.Governing;

    private bool Strengthened => Design.Geometry.HasNotchStiffeners || Design.Geometry.WebDoublerThickness > 0;

    public override IReadOnlyList<string> Warnings => DoublerWeld().Append(
        BeamIntoBeamCase.Twist(_case.Joint.Primary.Bar, _case.EndForces.Max(f => Math.Abs(f.V)) * (Design.Members.Primary.Tw / 2 + Design.Geometry.Tp))).ToList();

    /// <summary>With a doubler the weld check counts three weld lines, but the doubler lies against the web, so only two can be made.</summary>
    private IEnumerable<string> DoublerWeld()
    {
        var g = Design.Geometry;
        var weld = Governing.FirstOrDefault(c => c.Name.StartsWith("Secondary web to end plate welds", StringComparison.Ordinal));
        if (g.WebDoublerThickness <= 0 || weld is null) yield break;
        double force = weld.Ed * 3 * (g.Hp - 2 * g.WeldThroat), perThroat = weld.Rd / g.WeldThroat;
        bool Holds(double a) => force / (2 * (g.Hp - 2 * a)) <= perThroat * a;
        if (Holds(g.WeldThroat)) yield break;
        double need = Enumerable.Range(3, 18).Select(a => (double)a).FirstOrDefault(a => a > g.WeldThroat && Holds(a));
        yield return "The weld to the header plate is checked with 3 weld lines, but next to the web doubler only 2 can be made. With 2 lines "
            + (need > 0 ? $"it needs at least {need:0} mm (Weld a in the ribbon)." : "no weld size is enough.");
    }

    public override string NotChecked => "Not checked: twisting of the beam that runs on, buckling of the notched beam" + (Strengthened ? ", and the length and welds of the notch stiffeners and the web doubler." : ".");
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, SCI P358";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The connection is designed as a hinge. The end moment and the sideways shear from Robot are not designed for.",
        BeamIntoBeamCase.Level(Design.Geometry.SecondaryTopDrop),
        "Twisting of the beam that runs on is not checked. The load comes from one side only.",
        "Lateral buckling and local buckling of the notched beam are not checked.",
    }.Concat(Strengthened ? new[] { $"Notch stiffeners and web doubler are drawn {PastNotch:0} mm past the notch. This length and their welds are not checked." } : new string[0]).ToList();

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var (m, g) = (Design.Members, Design.Geometry);
            return new[]
            {
                ("Beam that ends here (secondary)", BeamIntoBeamCase.Beam(m.Secondary, m.SecondarySteel)),
                ("Beam that runs on (primary)", BeamIntoBeamCase.Beam(m.Primary, m.PrimarySteel)),
                ("Header plate", $"{g.Hp:0.#} × {g.Bp:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}. e1 = {g.E1:0.#}, e2 = {g.E2:0.#} mm. Top {g.PlateTopFromBeamTop:0.#} mm below the beam top"),
                ("Bolts", $"{g.Rows} rows × 2 {g.Bolt} {g.BoltGrade}, " + (g.Rows > 1 ? $"p1 = {g.P1:0.#}, " : "") + $"p3 = {g.P3:0.#} mm. Holes {g.Bolt.D0:0.#} mm"),
                ("Weld", $"Fillet weld both sides of the web to the plate, throat a = {g.WeldThroat:0.#} mm"),
                ("Notches", $"Top {g.NotchTop:0.#} mm, bottom {g.NotchBottom:0.#} mm, length {g.NotchLength:0.#} mm"),
                ("Notch stiffeners", g.HasNotchStiffeners ? $"Both sides of the web along each notch, {g.NotchStiffenerOutstand:0.#} × {g.NotchStiffenerThickness:0.#} mm, {m.SecondarySteel}, {PastNotch:0} mm past the notch" : "None"),
                ("Web doubler", g.WebDoublerThickness > 0 ? $"{g.WebDoublerThickness:0.#} mm on one side of the web, {m.SecondarySteel}, welded to the header plate, {PastNotch:0} mm past the notch" : "None"),
            };
        }
    }

    public override IReadOnlyList<View> Views() => HeaderPlateViews.All(Design);
    public override View View3D(double yaw = 35, double pitch = 18) => HeaderPlateViews.Create3D(Design, yaw, pitch);
}
