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

/// <summary>Sizes of a Platform T.</summary>
/// <param name="CutFrom">The section that the T is cut from. Null: it is welded from two plates.</param>
/// <param name="PlateWidth">Width of the T flange if it is a plate.</param>
/// <param name="FlangeWeld">Throat of the welds between the end plate and the flanges of its beam, if the plate reaches them. 0 = none.</param>
/// <param name="AtTips">The flange of the T stands against the flanges of the beam that runs on. The stem is as long as that needs.</param>
/// <param name="TipWeld">Throat of the welds between the two, if the flange of the T reaches them.</param>
public sealed record PlatformTSizes(PlatformTGeometry Geometry, ISection? CutFrom, double PlateWidth, double FlangeWeld, bool AtTips, double TipWeld) : IConnectionGeometry
{
    /// <summary>A plate must cover this much of the flange thickness, to be welded to it.</summary>
    internal const double Overlap = 3;
    /// <summary>From the top of the beam that ends here to the top of the T flange.</summary>
    public double FlangeTop => Geometry.EndPlate.PlateTopFromBeamTop + Geometry.TTopFromPlateTop;

    public string Describe()
    {
        var t = Geometry;
        string size = $"stem {t.StemLength:0.#} × {t.StemThickness:0.#}, {t.StemH:0.#} mm high, {t.TSteel}, welds a = {t.StemWeldThroat:0.#} to the web" + (t.StemWeldedToFlanges ? " and both flanges" : "");
        return t.EndPlate.Describe().Replace("Header plate", "End plate") + (t.EndPlateWeldedToSecondaryFlanges ? $", welded to both flanges of its beam a = {t.SecondaryFlangeWeldThroat:0.#}" : "") + (CutFrom is { } s ? $"; T cut from {s.Name}, flange {t.TH:0.#} mm high, {size}" : $"; T welded from plates, flange {t.TH:0.#} × {t.TB:0.#} × {t.TFlange:0.#}, {size}")
            + (t.TFlangeWeldedToPrimaryFlanges ? $"; T flange welded to both flanges of the other beam a = {t.TFlangeWeldThroat:0.#}" : "") + (t.MomentConnection ? "; moment connection" : "");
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
        // M at the middle of the beam that runs on. Positive: it adds to the moment of V over the length of the T
        EndForces = joint.Forces.Select(f => new HeaderPlateForces(f.CaseName, f.V, f.N, (joint.Secondary.NodeIsStart ? f.V : -f.V) < 0 ? -f.My : f.My)).ToList();
    }

    public PlatformTMembers Members { get; }
    public IReadOnlyList<HeaderPlateForces> EndForces { get; }

    public override string Title => "Platform T: end plate bolted to a T on the web of the other beam";
    protected override string ForceNote => "The Platform T is designed for V. N is only checked in the weld of the end plate. M is at the middle of the beam that runs on. It is designed for if the connection is a moment connection.";
    protected override string NotDesignedFor => "V sideways is not designed for.";
    protected override bool FixityFollowsSizes => true;
    internal string? BarEnd(PlatformTGeometry g) => g.MomentConnection || Joint.Secondary.Released ? Fixity(!g.MomentConnection)
        : $"Robot models the end of {End} as rigid: {M(EndForces.Max(f => Math.Abs(f.M)))} kNm at the middle of {On}, which is {M(EndForces.Max(f => g.BoltMoment(Primary, f.M, f.V)))} kNm at the bolts. This connection is now a hinge and does not carry that. "
            + "Click Members in the list of parts and tick Moment connection, or release the bar end in Robot and calculate again.";
    public override IReadOnlyList<string> Warnings => base.Warnings.Concat(EndForces.Where(f => f.N > SmallTension * Math.Abs(f.V))
        .Select(f => $"{f.CaseName}: the beam pulls with {K(f.N)} kN. Bolts, plate and T are not checked for that.")).ToList();

    /// <summary>The end plate and the T are as high as the beams, so the beam that ends here needs no notch.</summary>
    public override ConnectionDesign Design(NationalAnnex na) => Verify(Plates(PlatformTDesigner.Design(Members, EndForces, na).Geometry), na);

    public override ConnectionDesign Design(NationalAnnex na, IConnectionGeometry like) =>
        like is PlatformTSizes { Geometry.MomentConnection: true } ? Verify(Plates(PlatformTDesigner.Design(Members, EndForces, na, moment: true).Geometry), na) : Design(na);

    /// <summary>Height between the flanges of the beam that runs on.</summary>
    private double Between => Primary.H - 2 * Primary.Tf;
    /// <summary>Corner cut that clears the root radius.</summary>
    private double Cope => Math.Ceiling((Primary.R + 2) / 5) * 5;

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
        double bp = e.Bp + p3 - e.P3;
        return new(g with { FlangeToStemWeldThroat = weld, EndPlate = e with { P3 = p3, Bp = bp }, TFlangeHeight = g.TH, TFlangeWidth = bp, TFlangeTopFromPlateTop = g.TTopFromPlateTop }, null, bp,
            g.SecondaryFlangeWeldThroat, g.TFlangeWeldedToPrimaryFlanges, g.TFlangeWeldThroat);
    }

    protected override IReadOnlyList<PartSlot> MakeSlots()
    {
        var tee = new[] { "plate:tee" };
        return new PartSlot[]
        {
            new("plate:header", End, $"End plate on the end of {End}", "hp", "bp", "tp", "steel", "ptop"),   // not "top": that of a header plate is for a lower plate
            new("weld:header", End, $"Welds between the end plate and {End}", "a", "afl") { On = new[] { "plate:header" }, Without = new Dictionary<string, object> { ["a"] = 0.0, ["afl"] = 0.0 } },
            new("plate:tee", On, $"Stem of the T, on the web of {On}", "full", "hs", "cope", "stem", "tw", "built", "section", "tsteel"),
            new("plate:teeflange", On, "Flange of the T", "th", "tb", "tf", "tt", "af", "tips") { On = tee },
            new("weld:tee", On, $"Welds between the T and {On}", "as", "aft") { On = new[] { "plate:tee", "plate:teeflange" }, Without = new Dictionary<string, object> { ["as"] = 0.0, ["aft"] = 0.0 } },
            new("bolts:header", End, "Bolts between the end plate and the T", "bolt", "boltGrade", "rows", "p1", "p3") { On = new[] { "plate:header", "plate:teeflange" } },
        }.Concat(Cuts("", null)).Concat(new[]
        {
            new PartSlot("stiffener:notch", End, $"Notch stiffeners on {End}", "bs", "ts", "past") { Required = false, Toggle = "stiff", On = new[] { "cut:top", "cut:bottom" } },
            new PartSlot("plate:doubler", End, $"Web doubler plate on {End}", "td", "past") { Required = false, Without = new Dictionary<string, object> { ["td"] = 0.0 }, Start = new Dictionary<string, object> { ["td"] = 8.0 } },
            new PartSlot(PartSlot.Members, "", "Members", "moment", "drop"),
        }).ToList();
    }

    /// <summary>Earlier versions had the T as one part, with its flange as large as the end plate. The flange is a part of its own now.</summary>
    internal override List<ConnectionPart> Upgrade(List<ConnectionPart> parts)
    {
        int at = parts.FindIndex(p => p.Key == "plate:tee" && p.Values.ContainsKey("tf"));
        if (at < 0 || parts.Any(p => p.Key == "plate:teeflange")) return parts;
        var (tee, all) = (parts[at], parts.ToList());
        var flange = tee.Values.Where(v => v.Key is "tf" or "af").ToDictionary(v => v.Key, v => v.Value);
        int plate = all.FindIndex(p => p.Key == "plate:header" && p.Values.ContainsKey("hp"));   // without a height it is of the very first version: usual sizes
        if (plate >= 0)
        {
            var v = all[plate].Values;
            foreach (var (from, to) in new[] { ("hp", "th"), ("bp", "tb"), ("top", "tt") }) if (v.TryGetValue(from, out var x)) flange[to] = x;
            if (v.TryGetValue("top", out var top)) all[plate] = all[plate].With(new[] { new KeyValuePair<string, object>("ptop", top) });
        }
        all.Insert(at + 1, new ConnectionPart("plate:teeflange", tee.Host, flange));
        return all;
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var sizes = (PlatformTSizes)geometry;
        var (t, g) = (sizes.Geometry, sizes.Geometry.EndPlate);
        const string bolts = "Bolts (2 columns), mm", plate = "End plate, mm", tee = "T, mm", notch = "Beam end, mm", extra = "Strengthening, mm";
        // Without a section of its own, the list starts with one that is deep enough, with a web about as thick as the stem
        string section = sizes.CutFrom?.Name ?? PlatformTSizes.Sections.OrderBy(s => s.H / 2 - s.Tf < t.StemLength ? 1 : 0).ThenBy(s => Math.Abs(s.Tw - t.StemThickness)).First().Name;
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "rows", "Rows", g.Rows, 1, 12),
            FieldOf.Number(bolts, "p1", "Pitch p1", g.P1, 20, 300, 5), FieldOf.Number(bolts, "p3", "Gauge p3", g.P3, 20, 300, 5),
            FieldOf.Number(plate, "hp", "Height", g.Hp, 40, 2000, 5), FieldOf.Number(plate, "bp", "Width", g.Bp, 40, 500, 5), FieldOf.Number(plate, "tp", "Thickness", g.Tp, 4, 40), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(plate, "ptop", "Top", g.PlateTopFromBeamTop, 0, 1000, 5), FieldOf.Text(plate, "from beam top"), FieldOf.Number(plate, "a", "To the web a", g.WeldThroat, 3, 20),
            FieldOf.Number(plate, "afl", "To the flanges a", sizes.FlangeWeld, 0, 20), FieldOf.Text(plate, "0 = none"),
            FieldOf.Check(tee, "full", "Stem up to both flanges", t.StemWeldedToFlanges),
            FieldOf.Number(tee, "hs", "Stem height", t.StemH, 40, 2000, 5, "!full"), FieldOf.Number(tee, "cope", "Corner cut", t.StemWeldedToFlanges ? t.StemCope : Cope, 0, 200, 5, "full"),
            FieldOf.Check(tee, "built", "Welded from plates", sizes.CutFrom is null),
            FieldOf.Choice(tee, "section", "Cut from", section, PlatformTSizes.Sections.Select(s => s.Name)) with { EnabledBy = "!built" },
            FieldOf.Number(tee, "th", "Height", t.TH, 40, 2000, 5), FieldOf.Number(tee, "tb", "Width", sizes.PlateWidth, 40, 500, 5, "built"),
            FieldOf.Number(tee, "tf", "Thickness", t.TFlange, 4, 60, 1, "built"), FieldOf.Number(tee, "tt", "Below beam top", sizes.FlangeTop, -500, 1000, 5), FieldOf.Number(tee, "tw", "Thickness", t.StemThickness, 4, 60, 1, "built"),
            FieldOf.Number(tee, "af", "Weld to stem a", sizes.CutFrom is null ? t.FlangeToStemWeldThroat : 5, 3, 20, 1, "built"),
            FieldOf.Check(tee, "tips", "Against the flanges", sizes.AtTips),
            FieldOf.Number(tee, "stem", "Stem length", t.StemLength, 10, 500, 5, "!tips"), FieldOf.Steel(tee, "tsteel", "Steel", t.TSteel),
            FieldOf.Number(tee, "as", "Stem a", t.StemWeldThroat, 3, 20), FieldOf.Number(tee, "aft", "T flange a", sizes.TipWeld > 0 ? sizes.TipWeld : 3, 3, 20, 1, "tips"),
            FieldOf.Number(notch, "nt", "Notch top", g.NotchTop, 0, 500, 5), FieldOf.Number(notch, "nb", "bottom", g.NotchBottom, 0, 500, 5), FieldOf.Number(notch, "nl", "length", g.NotchLength, 0, 1000, 5),
            FieldOf.Check(notch, "moment", "Moment connection", t.MomentConnection), FieldOf.Number(notch, "drop", "Level drop", g.SecondaryTopDrop, 0, 1000, 5),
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
        bool full = (bool)v["full"];
        double rows = Math.Round(N("rows"));   // the bolts are in the middle of the plate height
        var from = (bool)v["built"] ? null : PlatformTSizes.Sections.First(s => s.Name == (string)v["section"]);
        // A plate can only be welded to the flanges of a beam if it reaches both
        static bool Reaches(double top, double height, ISection beam) => Math.Max(top, beam.H - top - height) <= beam.Tf - PlatformTSizes.Overlap;
        bool tips = (bool)v["tips"], plateReaches = N("nt") == 0 && N("nb") == 0 && Reaches(N("ptop"), N("hp"), Secondary), teeReaches = tips && Reaches(N("tt") + N("drop"), N("th"), Primary);
        var plate = new HeaderPlateGeometry(N("tp"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), (int)rows, N("p1"), N("p3"),
            N("ptop"), (N("hp") - (rows - 1) * N("p1")) / 2, N("bp"), N("a"), N("nt"), N("nb"), N("nl"), N("drop"), stiff ? N("bs") : 0, stiff ? N("ts") : 0, N("td"), N("past"));
        return new PlatformTSizes(new PlatformTGeometry(plate, from?.Tf ?? N("tf"), from?.Tw ?? N("tw"), tips ? (Primary.B - Primary.Tw) / 2 : N("stem"), N("as"), FieldOf.Steel(v["tsteel"]), from is null ? N("af") : 0,
            full ? Between : N("hs"), full, full ? N("cope") : 0,
            N("th"), from?.B ?? N("tb"), N("tt") - N("ptop"), plateReaches ? N("afl") : 0, teeReaches ? N("aft") : 0, (bool)v["moment"]), from, N("tb"), N("afl"), tips, N("aft"));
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
        Governing = design.Outcome.Governing.Where(r => !double.IsInfinity(r.Rd))
            .Select(r => Prying(r with { Name = r.Name.Replace(" + N share, MB = moment at the bolt plane)", ")") }))   // the twist has no limit: it is a warning
            .GroupBy(r => r.Name).Select(g => g.OrderByDescending(r => r.Utilization).First()).ToList();
    }

    /// <summary>The engine has the prying force in the name of the check. It differs per combination, so it goes to the numbers: one check, one row.</summary>
    private static CheckResult Prying(CheckResult r)
    {
        const string start = ", prying Q = ";
        int at = r.Name.IndexOf(start, StringComparison.Ordinal), end = r.Name.LastIndexOf(')');
        return at < 0 || end < at ? r : r with { Name = r.Name.Substring(0, at) + ", with prying)", Substitution = r.Substitution + "; of this tension, prying " + r.Name.Substring(at + start.Length, end - at - start.Length) };
    }

    public PlatformTSizes Sizes { get; }
    public PlatformTDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Sizes;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing { get; }
    public override bool IsMemberCheck(CheckResult c) => PlatformTDesigner.IsMemberCheck(c);
    public override string MemberWarning => string.Join(" ", Governing.Where(c => IsMemberCheck(c) && !c.Passes).Select(c => $"Beam {_case.Joint.Secondary.Bar} is too weak: {c.Name.Replace(" (member check)", "").ToLowerInvariant()}, {c.Utilization * 100:0}%."));

    /// <summary>What must fit beside the engine's own rules.</summary>
    private static IEnumerable<CheckResult> Fit(PlatformTSizes s, PlatformTMembers m)
    {
        static CheckResult D(string name, string rule, double required, double provided) =>
            new(name, "Fabrication", rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");
        var (t, g, pri) = (s.Geometry, s.Geometry.EndPlate, m.Primary);
        double corner = s.CutFrom?.R ?? t.FlangeToStemWeldThroat * Math.Sqrt(2);
        yield return D("Detailing: bolts clear the T stem", "p3 ≥ tw,T + 2 · (root radius or weld leg) + dm", t.StemThickness + 2 * corner + g.Bolt.Dm, g.P3);
        yield return D("Detailing: stem leaves room for the nuts", "stem ≥ 1.1 · d + 15", 1.1 * g.Bolt.D + 15, t.StemLength);
        double root = m.Secondary.Tf + m.Secondary.R, first = g.PlateTopFromBeamTop + g.E1;
        yield return D("Detailing: bolts clear the top flange of the beam", "first row ≥ tf2 + r2 + dm/2", root + g.Bolt.Dm / 2, first);
        yield return D("Detailing: bolts clear the bottom flange of the beam", "last row ≤ h2 − tf2 − r2 − dm/2", first + (g.Rows - 1) * g.P1, m.Secondary.H - root - g.Bolt.Dm / 2);
        if (s.CutFrom is { } from)
        {
            yield return D("Detailing: stem fits the T section", "stem ≤ h/2 − tf (section cut in half)", t.StemLength, from.H / 2 - from.Tf);
        }
        double needBottom = g.SecondaryTopDrop + m.Secondary.H - (pri.H - pri.Tf - pri.R), end = t.StemLength + t.TFlange + g.Tp, tip = (pri.B - pri.Tw) / 2 + 5;
        if (needBottom > 0 && end < tip)
        {
            yield return D("Detailing: bottom notch clears the other beam", "notch ≥ drop + h2 − (h1 − tf1 − r1) (beam end within the flange)", needBottom, g.NotchBottom);
            yield return D("Detailing: bottom notch is long enough", "stem + tT + tp + notch length ≥ (b1 − tw1)/2 + 5", tip, end + g.NotchLength);
        }
    }

    public override IReadOnlyList<string> EarlyWarnings
    {
        get
        {
            var (t, m, joint, list) = (Sizes.Geometry, Design.Members, _case.Joint, new List<string>());
            if (_case.BarEnd(t) is { } end) list.Add(end);
            string Reach(ISection beam) => $"Its top and bottom must be at most {beam.Tf - PlatformTSizes.Overlap:0.#} mm inside the top and bottom of that beam.";
            if (Sizes.FlangeWeld > 0 && !t.EndPlateWeldedToSecondaryFlanges) list.Add($"The end plate is not welded to the flanges of beam {joint.Secondary.Bar}. {Reach(m.Secondary)}");
            if (Sizes.AtTips && Sizes.TipWeld > 0 && !t.TFlangeWeldedToPrimaryFlanges) list.Add($"The flange of the T is not welded to the flanges of beam {joint.Primary.Bar}. {Reach(m.Primary)}");
            return list;
        }
    }
    public override IReadOnlyList<string> Warnings => EarlyWarnings.Concat(new[]
    {
        Sizes.Geometry.MomentConnection ? StiffTwist : BeamIntoBeamCase.Twist(_case.Joint.Primary.Bar, _case.EndForces.Max(f => Math.Abs(f.V)) * (Design.Members.Primary.Tw / 2 + Design.Geometry.Eccentricity)),
    }).ToList();

    /// <summary>The moment that Robot gives at the middle of the beam that runs on is what twists it, if the connection is stiff.</summary>
    private string StiffTwist => $"Not checked: beam {_case.Joint.Primary.Bar} is twisted by {_case.EndForces.Max(f => Math.Abs(f.M)) / 1e6:0.0} kNm if this connection is stiff, as in Robot. If it gives way, the twisting goes up to {_case.EndForces.Max(f => Math.Abs(f.V)) * (Design.Members.Primary.Tw / 2 + Design.Geometry.Eccentricity) / 1e6:0.0} kNm. The stiffness is not calculated.";

    public override string NotChecked => "Not checked: twisting of the beam that runs on" + (Sizes.Geometry.EndPlate.NotchTop + Sizes.Geometry.EndPlate.NotchBottom > 0 ? ", and buckling of the notched beam" : "") + (Sizes.Geometry.EndPlate.WebDoublerThickness > 0 ? ", and the welds between the web doubler and the web." : ".");
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, SCI P358";
    public override IReadOnlyList<string> Limitations => new[]
    {
        Sizes.Geometry.MomentConnection
            ? "The connection is designed for the end moment from Robot. Robot gives it at the middle of the beam that runs on. The shear adds to it on the way to the bolts. The sideways shear is not designed for. The stiffness of the connection is not calculated."
            : "The connection is designed as a hinge at the bolts. The end moment and the sideways shear from Robot are not designed for.",
        BeamIntoBeamCase.Level(Sizes.Geometry.EndPlate.SecondaryTopDrop),
        "Twisting of the beam that runs on is not checked. The load comes from one side only, and the T makes its lever arm longer.",
        Sizes.Geometry.StemWeldedToFlanges
            ? "The shear is taken at the bolts. The welds to the web carry it. The moment from there goes into the two flanges as a pair of forces, through the welds between the stem and the flanges."
            : "The shear is taken at the bolts. The stem of the T and its welds carry the moment from there to the web of the beam that runs on.",
        "A plate as high as the beam is stiffer than a short one. So is one that is welded to the flanges of its beam. " + (Sizes.Geometry.MomentConnection ? "" : "It is still designed as a hinge."),
    }.Concat(Sizes.Geometry.TFlangeWeldedToPrimaryFlanges ? new[] { "The welds between the flange of the T and the flanges of the beam that runs on are not counted in the strength. They will take some of the load." } : new string[0]).ToList();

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
                ("Weld, end plate", $"Fillet weld both sides of the web to the plate, throat a = {g.WeldThroat:0.#} mm. {FlangeWelds}"),
                ("T", (Sizes.CutFrom is { } s ? $"Cut from {s.Name}: flange {s.Tf:0.#} mm thick, stem {t.StemLength:0.#} × {s.Tw:0.#} mm" : $"Welded from plates: flange {t.TFlange:0.#} mm thick, stem {t.StemLength:0.#} × {t.StemThickness:0.#} mm, fillet welds a = {t.FlangeToStemWeldThroat:0.#} mm both sides")
                    + $", {t.TSteel}. T flange {t.TH:0.#} mm high and {t.TB:0.#} mm wide, its top {Sizes.FlangeTop:0.#} mm below the beam top, stem {t.StemH:0.#} mm high" + (t.StemWeldedToFlanges ? $", corners cut {t.StemCope:0.#} mm" : "")),
                ("Weld, T to beam", $"Fillet weld both sides of the stem to the web{(t.StemWeldedToFlanges ? " and to both flanges" : "")}, throat a = {t.StemWeldThroat:0.#} mm. {TipWelds}"),
                ("Bolts", $"{g.Rows} rows × 2 {g.Bolt} {g.BoltGrade}, " + (g.Rows > 1 ? $"p1 = {g.P1:0.#}, " : "") + $"p3 = {g.P3:0.#} mm. Holes {g.Bolt.D0:0.#} mm"),
            };
            if (g.NotchTop > 0 || g.NotchBottom > 0) list.Add(("Notches", $"Top {g.NotchTop:0.#} mm, bottom {g.NotchBottom:0.#} mm, length {g.NotchLength:0.#} mm"));
            if (g.HasNotchStiffeners) list.Add(("Notch stiffeners", $"Both sides of the web along each notch, {g.NotchStiffenerOutstand:0.#} × {g.NotchStiffenerThickness:0.#} mm, {m.SecondarySteel}, {g.NotchStiffenerExtension:0.#} mm past the notch"));
            if (g.WebDoublerThickness > 0) list.Add(("Web doubler", $"{g.WebDoublerThickness:0.#} mm on one side of the web, {m.SecondarySteel}, welded to the end plate, {g.NotchStiffenerExtension:0.#} mm past the notch"));
            return list;
        }
    }

    private static string At(FlangeWeldSide top, FlangeWeldSide bottom)
    {
        static string Of(FlangeWeldSide s) => s == FlangeWeldSide.Inside ? "on the inside" : s == FlangeWeldSide.Outside ? "on the outside, along the edge of the plate" : "the weld does not fit";
        return top == bottom ? Of(top) : $"top {Of(top)}, bottom {Of(bottom)}";
    }
    private string FlangeWelds => Sizes.Geometry.EndPlateWeldedToSecondaryFlanges
        ? $"Also welded to both flanges, throat a = {Sizes.FlangeWeld:0.#} mm ({At(Sizes.Geometry.EndPlateWeldSideTop(Design.Members.Secondary), Sizes.Geometry.EndPlateWeldSideBottom(Design.Members.Secondary))}). The shear is carried by the welds to the web"
        : "Not welded to the flanges";
    private string TipWelds => Sizes.Geometry.TFlangeWeldedToPrimaryFlanges
        ? $"The flange of the T is welded to both flanges too, throat a = {Sizes.TipWeld:0.#} mm ({At(Sizes.Geometry.TFlangeWeldSideTop(Design.Members.Primary), Sizes.Geometry.TFlangeWeldSideBottom(Design.Members.Primary))})"
        : "The flange of the T is not welded to this beam";

    public override IReadOnlyList<View> Views() => PlatformTViews.All(this);
    public override View View3D(double yaw = 35, double pitch = 18) => PlatformTViews.Create3D(this, yaw, pitch);
}
