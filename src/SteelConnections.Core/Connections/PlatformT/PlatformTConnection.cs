using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections.PlatformT;

public sealed class PlatformTType : IConnectionType
{
    public string Name => "Platform T";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        if (BeamIntoBeam.TryCreate(joint.Members, out reason) is not { } found) return null;
        try { return new PlatformTCase(this, found); }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
    }
}

/// <summary>Sizes of a Platform T, and the section that the T is cut from. Null: it is welded from two plates.</summary>
public sealed record PlatformTSizes(PlatformTGeometry Geometry, ISection? CutFrom) : IConnectionGeometry
{
    public string Describe()
    {
        var t = Geometry;
        string size = $"stem {t.StemLength:0.#} × {t.StemThickness:0.#}, {t.Height:0.#} mm high, {t.TSteel}, a = {t.StemWeldThroat:0.#} to the web";
        return t.EndPlate.Describe().Replace("Header plate", "End plate") + (CutFrom is { } s ? $"; T cut from {s.Name}, {size}" : $"; T welded from plates, flange {t.EndPlate.Bp:0.#} × {t.TFlange:0.#}, {size}");
    }

    /// <summary>European sections to cut a T from (EN 10365). Heavy ones have the thick web that a stem needs.</summary>
    public static IReadOnlyList<ISection> Sections { get; } = new ISection[]
    {
        new("HEA 200", 190, 200, 6.5, 10, 18), new("HEA 240", 230, 240, 7.5, 12, 21), new("HEA 300", 290, 300, 8.5, 14, 27),
        new("HEB 160", 160, 160, 8, 13, 15), new("HEB 200", 200, 200, 9, 15, 18), new("HEB 240", 240, 240, 10, 17, 21), new("HEB 300", 300, 300, 11, 19, 27),
        new("HEM 160", 180, 166, 14, 23, 15), new("HEM 180", 200, 186, 14.5, 24, 15), new("HEM 200", 220, 206, 15, 25, 18), new("HEM 220", 240, 226, 15.5, 26, 18),
        new("IPE 300", 300, 150, 7.1, 10.7, 15), new("IPE 400", 400, 180, 8.6, 13.5, 21), new("IPE 450", 450, 190, 9.4, 14.6, 21), new("IPE 500", 500, 200, 10.2, 16, 21), new("IPE 600", 600, 220, 12, 19, 24),
    };
}

/// <summary>A beam with an end plate, bolted to a T that stands on the web of the beam that runs on.</summary>
public sealed class PlatformTCase : BeamIntoBeamCase
{
    /// <summary>Tension above this part of the shear gets a warning: only the weld of the end plate is checked for it.</summary>
    private const double SmallTension = 0.05;

    public PlatformTCase(IConnectionType type, BeamIntoBeam joint) : base(type, joint)
    {
        Members = new PlatformTMembers(Primary, PrimarySteel, Secondary, SecondarySteel);
        EndForces = joint.Forces.Select(f => new HeaderPlateForces(f.CaseName, f.V, f.N)).ToList();
    }

    public PlatformTMembers Members { get; }
    public IReadOnlyList<HeaderPlateForces> EndForces { get; }

    public override string Title => "Platform T: end plate bolted to a T on the web of the other beam";
    protected override string ForceNote => "The Platform T is designed for V. N is only checked in the weld of the end plate.";
    public override IReadOnlyList<string> Warnings => base.Warnings.Concat(EndForces.Where(f => f.N > SmallTension * Math.Abs(f.V))
        .Select(f => $"{f.CaseName}: the beam pulls with {K(f.N)} kN. Bolts, plate and T are not checked for that.")).ToList();

    /// <summary>
    /// The engine's proposal has a stem that reaches past the flange of the other beam, so there are no notches. In a thin
    /// web that long stem is too much. Then a short stem is tried, with stiffened notches in the beam that ends here.
    /// </summary>
    public override ConnectionDesign Design(NationalAnnex na)
    {
        var first = Verify(Plates(PlatformTDesigner.Design(Members, EndForces, na).Geometry), na);
        if (first.Passes) return first;
        ConnectionDesign best = first;
        foreach (var g in Notched(((PlatformTSizes)first.Geometry).Geometry))
        {
            var d = Verify(Plates(g), na);
            if (d.Passes) return d;
            if (Most(d) < Most(best)) best = d;
        }
        return best;
        static double Most(ConnectionDesign d) => d.Detailing.Concat(d.Governing).Max(c => c.Utilization);
    }

    /// <summary>The same plate and bolts with a short stem. Longer stems first: they leave more room for the spanner.</summary>
    private IEnumerable<PlatformTGeometry> Notched(PlatformTGeometry g)
    {
        static double Up5(double x) => Math.Ceiling(x / 5 - 1e-9) * 5;
        var e = g.EndPlate;
        double clear = Primary.Tf + Primary.R, top = Math.Max(0, Up5(clear - e.SecondaryTopDrop)), bottom = Math.Max(0, Up5(e.SecondaryTopDrop + Secondary.H - (Primary.H - clear)));
        double outstand = Math.Floor(((Secondary.B - Secondary.Tw) / 2 - 10) / 5) * 5;
        foreach (double stem in new double[] { 60, 50, 40 })
            foreach (double ts in new double[] { 8, 10, 12 })
                foreach (double td in new double[] { 0, 8 })
                    foreach (var (tw, a) in new[] { (10.0, 5.0), (10, 6), (12, 8), (15, 10) })
                        yield return g with
                        {
                            StemLength = stem, StemThickness = tw, StemWeldThroat = a,
                            EndPlate = e with
                            {
                                PlateTopFromBeamTop = top > 0 ? Math.Max(e.PlateTopFromBeamTop, Up5(top + ts - e.WeldThroat)) : e.PlateTopFromBeamTop,
                                NotchTop = top, NotchBottom = bottom, NotchLength = Up5((Primary.B - Primary.Tw) / 2 + 5 - stem - g.TFlange),
                                NotchStiffenerOutstand = outstand, NotchStiffenerThickness = ts, WebDoublerThickness = td,
                            },
                        };
    }
    public override IConnectionGeometry StartSizes(NationalAnnex na) => Plates(PlatformTDesigner.Design(Members, Array.Empty<HeaderPlateForces>(), na).Geometry);
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na)
    {
        var sizes = (PlatformTSizes)geometry;
        return new PlatformTResult(this, sizes, PlatformTDesigner.Verify(Members, sizes.Geometry, EndForces, na), na);
    }

    /// <summary>
    /// The engine proposes plate thicknesses, so the T is welded from plates and gets that weld.
    /// The bolts move apart if needed, so that they clear the stem and that weld.
    /// </summary>
    private static PlatformTSizes Plates(PlatformTGeometry g)
    {
        const double weld = 5;   // it carries V only
        var e = g.EndPlate;
        double p3 = Math.Max(e.P3, Math.Ceiling((g.StemThickness + 2 * weld * Math.Sqrt(2) + e.Bolt.Dm) / 5) * 5);
        return new(g with { FlangeToStemWeldThroat = weld, EndPlate = e with { P3 = p3, Bp = e.Bp + p3 - e.P3 } }, null);
    }

    protected override IReadOnlyList<PartSlot> MakeSlots()
    {
        var tee = new[] { "plate:tee" };
        return new PartSlot[]
        {
            new("plate:header", End, $"End plate on the end of {End}", "tp", "bp", "steel", "top"),
            new("weld:header", End, $"Weld between the end plate and {End}", "a") { On = new[] { "plate:header" }, Without = new Dictionary<string, object> { ["a"] = 0.0 } },
            new("plate:tee", On, $"T on the web of {On}", "built", "section", "tf", "tw", "af", "stem", "tsteel"),
            new("weld:tee", On, $"Welds between the T and the web of {On}", "as") { On = tee, Without = new Dictionary<string, object> { ["as"] = 0.0 } },
            new("bolts:header", End, "Bolts between the end plate and the T", "bolt", "boltGrade", "rows", "p1", "p3", "e1") { On = new[] { "plate:header", "plate:tee" } },
        }.Concat(Cuts("", null)).Concat(new[]
        {
            new PartSlot("stiffener:notch", End, $"Notch stiffeners on {End}", "bs", "ts", "past") { Required = false, Toggle = "stiff", On = new[] { "cut:top", "cut:bottom" } },
            new PartSlot("plate:doubler", End, $"Web doubler plate on {End}", "td", "past") { Required = false, Without = new Dictionary<string, object> { ["td"] = 0.0 }, Start = new Dictionary<string, object> { ["td"] = 8.0 } },
            new PartSlot(PartSlot.Members, "", "Members", "drop"),
        }).ToList();
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var sizes = (PlatformTSizes)geometry;
        var (t, g) = (sizes.Geometry, sizes.Geometry.EndPlate);
        const string bolts = "Bolts (2 columns), mm", plate = "End plate, mm", tee = "T, mm", notch = "Beam end, mm", extra = "Strengthening, mm";
        // Without a section of its own, the list starts with one whose web is about as thick as the stem
        string section = sizes.CutFrom?.Name ?? PlatformTSizes.Sections.OrderBy(s => Math.Abs(s.Tw - t.StemThickness)).First().Name;
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "rows", "Rows", g.Rows, 1, 12),
            FieldOf.Number(bolts, "p1", "Pitch p1", g.P1, 20, 300, 5), FieldOf.Number(bolts, "p3", "Gauge p3", g.P3, 20, 300, 5), FieldOf.Number(bolts, "e1", "Edge e1", g.E1, 10, 200, 5),
            FieldOf.Number(plate, "tp", "Thickness", g.Tp, 4, 40), FieldOf.Number(plate, "bp", "Width", g.Bp, 40, 500, 5), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(plate, "top", "Top", g.PlateTopFromBeamTop, 0, 1000, 5), FieldOf.Text(plate, "from beam top"), FieldOf.Number(plate, "a", "Weld a", g.WeldThroat, 3, 20),
            FieldOf.Check(tee, "built", "Welded from plates", sizes.CutFrom is null),
            FieldOf.Choice(tee, "section", "Cut from", section, PlatformTSizes.Sections.Select(s => s.Name)) with { EnabledBy = "!built" },
            FieldOf.Number(tee, "tf", "Flange", t.TFlange, 4, 60, 1, "built"), FieldOf.Number(tee, "tw", "Stem", t.StemThickness, 4, 60, 1, "built"),
            FieldOf.Number(tee, "af", "Weld a", sizes.CutFrom is null ? t.FlangeToStemWeldThroat : 5, 3, 20, 1, "built"),
            FieldOf.Number(tee, "stem", "Stem length", t.StemLength, 10, 500, 5), FieldOf.Steel(tee, "tsteel", "Steel", t.TSteel),
            FieldOf.Number(tee, "as", "Weld to web a", t.StemWeldThroat, 3, 20),
            FieldOf.Number(notch, "nt", "Notch top", g.NotchTop, 0, 500, 5), FieldOf.Number(notch, "nb", "bottom", g.NotchBottom, 0, 500, 5), FieldOf.Number(notch, "nl", "length", g.NotchLength, 0, 1000, 5),
            FieldOf.Number(notch, "drop", "Level drop", g.SecondaryTopDrop, 0, 1000, 5),
            FieldOf.Check(extra, "stiff", "Notch stiffeners", g.HasNotchStiffeners),
            FieldOf.Number(extra, "bs", "Width", g.HasNotchStiffeners ? g.NotchStiffenerOutstand : Math.Floor(((Secondary.B - Secondary.Tw) / 2 - 10) / 5) * 5, 10, 500, 5, "stiff"),
            FieldOf.Number(extra, "ts", "Thickness", g.HasNotchStiffeners ? g.NotchStiffenerThickness : 8, 4, 60, 1, "stiff"),
            FieldOf.Number(extra, "td", "Web doubler", g.WebDoublerThickness, 0, 40), FieldOf.Text(extra, "0 = none"),
            FieldOf.Number(extra, "past", "Past notch", g.NotchStiffenerExtension, 0, 1000, 5),
        };
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        bool stiff = (bool)v["stiff"];
        var from = (bool)v["built"] ? null : PlatformTSizes.Sections.First(s => s.Name == (string)v["section"]);
        var plate = new HeaderPlateGeometry(N("tp"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), (int)Math.Round(N("rows")), N("p1"), N("p3"),
            N("top"), N("e1"), N("bp"), N("a"), N("nt"), N("nb"), N("nl"), N("drop"), stiff ? N("bs") : 0, stiff ? N("ts") : 0, N("td"), N("past"));
        return new PlatformTSizes(new PlatformTGeometry(plate, from?.Tf ?? N("tf"), from?.Tw ?? N("tw"), N("stem"), N("as"), FieldOf.Steel(v["tsteel"]), from is null ? N("af") : 0), from);
    }
}

/// <summary>A Platform T design as the window and the report see it.</summary>
public sealed class PlatformTResult : ConnectionDesign
{
    private readonly PlatformTCase _case;
    public PlatformTResult(PlatformTCase c, PlatformTSizes sizes, PlatformTDesign design, NationalAnnex na)
    {
        _case = c; Sizes = sizes; Annex = na;
        Design = design with { Detailing = design.Detailing.Concat(Fit(sizes, design.Members)).ToList() };
        Governing = design.Outcome.Governing.Where(r => !double.IsInfinity(r.Rd)).ToList();   // the twist has no limit: it is a warning
    }

    public PlatformTSizes Sizes { get; }
    public PlatformTDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Sizes;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing { get; }

    /// <summary>What must fit beside the engine's own rules.</summary>
    private static IEnumerable<CheckResult> Fit(PlatformTSizes s, PlatformTMembers m)
    {
        static CheckResult D(string name, string rule, double required, double provided) =>
            new(name, "Fabrication", rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");
        var (t, g, pri) = (s.Geometry, s.Geometry.EndPlate, m.Primary);
        double corner = s.CutFrom?.R ?? t.FlangeToStemWeldThroat * Math.Sqrt(2);
        yield return D("Detailing: bolts clear the T stem", "p3 ≥ tw,T + 2 · (root radius or weld leg) + dm", t.StemThickness + 2 * corner + g.Bolt.Dm, g.P3);
        yield return D("Detailing: stem leaves room for the nuts", "stem ≥ 1.1 · d + 15", 1.1 * g.Bolt.D + 15, t.StemLength);
        if (s.CutFrom is { } from)
        {
            yield return D("Detailing: T section wide enough for the end plate", "bT ≥ bp", g.Bp, from.B);
            yield return D("Detailing: stem fits the T section", "stem ≤ h/2 − tf (section cut in half)", t.StemLength, from.H / 2 - from.Tf);
        }
        double needBottom = g.SecondaryTopDrop + m.Secondary.H - (pri.H - pri.Tf - pri.R), end = t.StemLength + t.TFlange + g.Tp, tip = (pri.B - pri.Tw) / 2 + 5;
        if (needBottom > 0 && end < tip)
        {
            yield return D("Detailing: bottom notch clears the other beam", "notch ≥ drop + h2 − (h1 − tf1 − r1) (beam end within the flange)", needBottom, g.NotchBottom);
            yield return D("Detailing: bottom notch is long enough", "stem + tT + tp + notch length ≥ (b1 − tw1)/2 + 5", tip, end + g.NotchLength);
        }
    }

    public override IReadOnlyList<string> EarlyWarnings => Array.Empty<string>();   // all of them come from the forces
    public override IReadOnlyList<string> Warnings => new[]
    {
        BeamIntoBeamCase.Twist(_case.Joint.Primary.Bar, _case.EndForces.Max(f => Math.Abs(f.V)) * (Design.Members.Primary.Tw / 2 + Design.Geometry.Eccentricity)),
    };

    public override string NotChecked => "Not checked: twisting of the beam that runs on" + (Sizes.Geometry.EndPlate.NotchTop + Sizes.Geometry.EndPlate.NotchBottom > 0 ? ", and buckling of the notched beam" : "") + (Sizes.Geometry.EndPlate.WebDoublerThickness > 0 ? ", and the welds between the web doubler and the web." : ".");
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, SCI P358";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The connection is designed as a hinge at the bolts. The end moment and the sideways shear from Robot are not designed for.",
        BeamIntoBeamCase.Level(Sizes.Geometry.EndPlate.SecondaryTopDrop),
        "Twisting of the beam that runs on is not checked. The load comes from one side only, and the T makes its lever arm longer.",
        "The shear is taken at the bolts. The stem of the T and its welds carry the moment from there to the web of the beam that runs on.",
    };

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var (m, t, g) = (Design.Members, Sizes.Geometry, Sizes.Geometry.EndPlate);
            var list = new List<(string, string)>
            {
                ("Beam that ends here", BeamIntoBeamCase.Beam(m.Secondary, m.SecondarySteel)),
                ("Beam that runs on", BeamIntoBeamCase.Beam(m.Primary, m.PrimarySteel)),
                ("End plate", $"{g.Hp:0.#} × {g.Bp:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}. e1 = {g.E1:0.#}, e2 = {g.E2:0.#} mm. Top {g.PlateTopFromBeamTop:0.#} mm below the beam top"),
                ("Weld, end plate", $"Fillet weld both sides of the web to the plate, throat a = {g.WeldThroat:0.#} mm"),
                ("T", (Sizes.CutFrom is { } s ? $"Cut from {s.Name}: flange {s.B:0.#} × {s.Tf:0.#}, stem {t.StemLength:0.#} × {s.Tw:0.#} mm" : $"Welded from plates: flange {g.Bp:0.#} × {t.TFlange:0.#}, stem {t.StemLength:0.#} × {t.StemThickness:0.#} mm, fillet welds a = {t.FlangeToStemWeldThroat:0.#} mm both sides")
                    + $", {t.Height:0.#} mm high, {t.TSteel}"),
                ("Weld, T to web", $"Fillet weld both sides of the stem to the web, throat a = {t.StemWeldThroat:0.#} mm"),
                ("Bolts", $"{g.Rows} rows × 2 {g.Bolt} {g.BoltGrade}, " + (g.Rows > 1 ? $"p1 = {g.P1:0.#}, " : "") + $"p3 = {g.P3:0.#} mm. Holes {g.Bolt.D0:0.#} mm"),
            };
            if (g.NotchTop > 0 || g.NotchBottom > 0) list.Add(("Notches", $"Top {g.NotchTop:0.#} mm, bottom {g.NotchBottom:0.#} mm, length {g.NotchLength:0.#} mm"));
            if (g.HasNotchStiffeners) list.Add(("Notch stiffeners", $"Both sides of the web along each notch, {g.NotchStiffenerOutstand:0.#} × {g.NotchStiffenerThickness:0.#} mm, {m.SecondarySteel}, {g.NotchStiffenerExtension:0.#} mm past the notch"));
            if (g.WebDoublerThickness > 0) list.Add(("Web doubler", $"{g.WebDoublerThickness:0.#} mm on one side of the web, {m.SecondarySteel}, welded to the end plate, {g.NotchStiffenerExtension:0.#} mm past the notch"));
            return list;
        }
    }

    public override IReadOnlyList<View> Views() => PlatformTViews.All(this);
    public override View View3D(double yaw = 35, double pitch = 18) => PlatformTViews.Create3D(this, yaw, pitch);
}
