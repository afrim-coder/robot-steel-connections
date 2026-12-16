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

namespace SteelConnections.Core.Connections.EndPlate;

public sealed class EndPlateType : IConnectionType
{
    public string Name => "Moment end plate";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        if (BeamToColumn.TryCreate(joint.Members, out reason) is not { } found) return null;
        // EN 1993-1-8 §6.2.6.7(1) limits the share of the web above this depth. The engine does not do that yet.
        if (found.Beam.Section.H > 600) { reason = "beams deeper than 600 mm are not calculated yet"; return null; }
        EndPlateCase made;
        try { made = new EndPlateCase(this, found); }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
        if (!made.HasRoomForBolts) { reason = $"the flange of column {found.ColumnBelow.Section.Name} has no room for two M16 bolts beside the web"; return null; }
        return made;
    }
}

/// <summary>
/// Sizes as the user enters them: rows counted from the flanges, not as a list of heights. Compares by value.
/// X is the distance from a bolt to the nearest flange face, P the pitch between rows inside the beam.
/// </summary>
public sealed record EndPlateSizes(double Tp, double Bp, double ExtTop, double ExtBottom, SteelGrade PlateSteel, BoltSize Bolt, BoltGrade BoltGrade,
    double W, double X, double P, bool RowAbove, int RowsTop, int RowsBottom, bool RowBelow, double FlangeWeld, double WebWeld, bool Braced) : IConnectionGeometry
{
    private static double Up5(double x) => Math.Ceiling(x / 5 - 1e-9) * 5;
    public int Rows => RowsTop + RowsBottom + (RowAbove ? 1 : 0) + (RowBelow ? 1 : 0);

    /// <summary>Takes over the engine's proposal. The plate always sticks out far enough to weld the outside of the flanges.</summary>
    public static EndPlateSizes From(EndPlateGeometry g, ISection beam)
    {
        double h = beam.H, tf = beam.Tf, room = Up5(g.FlangeWeldThroat * Math.Sqrt(2) + 5);
        var rows = g.RowsFromBeamTop.OrderBy(r => r).ToList();
        var (top, bottom) = (rows.Where(r => r > 0 && r <= h / 2).ToList(), rows.Where(r => r > h / 2 && r < h).ToList());
        return new EndPlateSizes(g.Tp, g.Bp, Math.Max(g.ExtTop, room), Math.Max(g.ExtBottom, room), g.PlateSteel, g.Bolt, g.BoltGrade, g.W,
            Math.Round(top[0] - tf, 3), top.Count > 1 ? Math.Round(top[1] - top[0], 3) : Math.Max(Up5(2.5 * g.Bolt.D0), 60),
            rows[0] < 0, top.Count, bottom.Count, rows[rows.Count - 1] > h, g.FlangeWeldThroat, g.WebWeldThroat, false);
    }

    public EndPlateGeometry For(ISection beam)
    {
        var rows = new List<double>();
        if (RowAbove) rows.Add(-X);
        for (int i = 0; i < RowsTop; i++) rows.Add(beam.Tf + X + i * P);
        for (int i = RowsBottom - 1; i >= 0; i--) rows.Add(beam.H - beam.Tf - X - i * P);
        if (RowBelow) rows.Add(beam.H + X);
        return new EndPlateGeometry(Tp, Bp, ExtTop, ExtBottom, PlateSteel, Bolt, BoltGrade, W, rows, FlangeWeld, WebWeld);
    }

    public string Describe() => $"End plate {Bp:0.#} × {Tp:0.#} mm {PlateSteel}, {ExtTop:0.#} mm above and {ExtBottom:0.#} mm below the beam, {Rows} rows × 2 {Bolt} {BoltGrade}"
        + (RowAbove && RowBelow ? ", one row above and one below the beam" : RowAbove ? ", one row above the beam" : RowBelow ? ", one row below the beam" : "")
        + $", w = {W:0.#}, welds a = {FlangeWeld:0.#} at the flanges and {WebWeld:0.#} at the web";
}

/// <summary>An end plate on a beam, bolted to the flange of an I or H column, on one or both sides.</summary>
public sealed class EndPlateCase : ConnectionCase
{
    public EndPlateCase(IConnectionType type, BeamToColumn joint)
    {
        static ISection Section(SectionSize s) => new(s.Name, s.H, s.B, s.Tw, s.Tf, s.R);
        Type = type; Joint = joint;
        Members = new EndPlateMembers(Section(joint.Beam.Section), SteelGrade.Parse(joint.Beam.Material), Section(joint.ColumnBelow.Section), SteelGrade.Parse(joint.ColumnBelow.Material),
            joint.Beams.Max(b => b.Length), false);   // the result classifies each beam with its own length
        // Robot's My is positive in sagging at both bar ends, Mb here in hogging. With two beams, each side is a row.
        EndForces = joint.Beam.Forces.SelectMany(f => joint.Beams.Select(b =>
        {
            var own = b.Forces.First(x => x.CaseName == f.CaseName);
            var other = joint.Beams.FirstOrDefault(o => o != b)?.Forces.First(x => x.CaseName == f.CaseName);
            var column = joint.ColumnBelow.Forces.First(x => x.CaseName == f.CaseName);
            return new EndPlateForces(joint.Opposite is null ? f.CaseName : $"{f.CaseName} (beam {b.Bar})", -own.My, own.Vz, own.N, other is null ? 0 : -other.My, column.N, column.My);
        })).ToList();
    }

    public override IConnectionType Type { get; }
    public BeamToColumn Joint { get; }
    public EndPlateMembers Members { get; }
    public IReadOnlyList<EndPlateForces> EndForces { get; }
    public bool BothSides => Joint.Opposite != null;

    /// <summary>The engine has no proposal at all when not even M16 fits on the column flange.</summary>
    internal bool HasRoomForBolts
    {
        get
        {
            var (b, c, bolt) = (Members.Beam, Members.Column, BoltSize.Get("M16"));
            double w = Math.Ceiling(Math.Max(2.4 * bolt.D0, Math.Max(b.Tw + 8 * Math.Sqrt(2) + bolt.Dm, c.Tw + 2 * c.R + bolt.Dm)) / 5) * 5;
            return (c.B - w) / 2 >= 1.2 * bolt.D0;
        }
    }

    public override string Title => BothSides ? "Moment end plates, a beam on both sides of a column" : "Moment end plate, beam to a column flange";
    public override string Describe() => (BothSides ? $"Beams {Joint.Beam.Bar} and {Joint.Opposite!.Bar}, {MemberText.Of(Joint.Beam.Section)}, end against the flanges of" : $"Beam {Joint.Beam.Bar}, {MemberText.Of(Joint.Beam.Section)}, ends against a flange of")
        + $" column {ColumnBars}, {MemberText.Of(Joint.ColumnBelow.Section)}." + Environment.NewLine
        + $"Largest moment: {M(EndForces.Max(f => Math.Abs(f.Mb)))} kNm. Largest shear: {K(EndForces.Max(f => Math.Abs(f.Vb)))} kN.";
    private string ColumnBars => Joint.ColumnBelow.Bar == Joint.ColumnAbove.Bar ? $"{Joint.ColumnBelow.Bar}" : $"{Joint.ColumnBelow.Bar} and {Joint.ColumnAbove.Bar}";
    public override string Bars => $"beam{(BothSides ? "s" : "")} {string.Join(" and ", Joint.Beams.Select(b => b.Bar))}; column {ColumnBars}";
    public override IReadOnlyList<string> CaseNames => EndForces.Select(f => f.CaseName).ToList();
    public override ForceTable Forces => new("Forces at the node, where the centre lines meet. N positive in tension, M positive when the top is in tension. The column forces are just below the node. V sideways and M sideways are not designed for.",
        new[] { "Combination", "V (kN)", "N (kN)", "M (kNm)", "M other side (kNm)", "N column (kN)", "M column (kNm)" },
        EndForces.Select(f => (IReadOnlyList<string>)new[] { f.CaseName, K(f.Vb), K(f.Nb), M(f.Mb), M(f.MbOther), K(f.NColumn), M(f.MColumn) }).ToList());

    public override IReadOnlyList<string> Warnings
    {
        get
        {
            var list = Joint.Warnings.ToList();
            var released = Joint.Beams.Where(b => b.Released).Select(b => b.Bar).ToList();
            if (released.Count > 0)
                list.Insert(0, $"The end of beam {string.Join(" and ", released)} is released in Robot, so the moment from Robot is zero and this moment connection is not designed for one. Make the bar end rigid or elastic in Robot and calculate again.");
            return list;
        }
    }

    public override ConnectionDesign Design(NationalAnnex na) => Verify(EndPlateSizes.From(EndPlateDesigner.Design(Members, EndForces, na).Geometry, Members.Beam), na);
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na)
    {
        var sizes = (EndPlateSizes)geometry;
        var members = Members with { FrameBraced = sizes.Braced };
        return new EndPlateResult(this, sizes, EndPlateDesigner.Verify(members, sizes.For(members.Beam), EndForces, na), na);
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (EndPlateSizes)geometry;
        const string bolts = "Bolts (2 columns), mm", rows = "Bolt rows", plate = "End plate, mm";
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "w", "Gauge w", g.W, 20, 400, 5),
            FieldOf.Number(bolts, "x", "Bolt to flange", g.X, 10, 200, 5), FieldOf.Number(bolts, "p", "Pitch p", g.P, 20, 400, 5),
            FieldOf.Check(rows, "above", "Row above the beam", g.RowAbove), FieldOf.Number(rows, "top", "Under top flange", g.RowsTop, 1, 4), FieldOf.Number(rows, "bottom", "Over bottom flange", g.RowsBottom, 1, 4),
            FieldOf.Check(rows, "below", "Row below the beam", g.RowBelow),
            FieldOf.Number(plate, "tp", "Thickness", g.Tp, 4, 80), FieldOf.Number(plate, "bp", "Width", g.Bp, 40, 800, 5), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(plate, "extTop", "Above beam", g.ExtTop, 0, 400, 5), FieldOf.Number(plate, "extBottom", "Below beam", g.ExtBottom, 0, 400, 5),
            FieldOf.Number("Welds a, mm", "af", "Flanges", g.FlangeWeld, 3, 30), FieldOf.Number("Welds a, mm", "aw", "Web", g.WebWeld, 3, 30),
            FieldOf.Check("Frame", "braced", "Braced frame", g.Braced),
        };
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        return new EndPlateSizes(N("tp"), N("bp"), N("extTop"), N("extBottom"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), N("w"), N("x"), N("p"),
            (bool)v["above"], (int)Math.Round(N("top")), (int)Math.Round(N("bottom")), (bool)v["below"], N("af"), N("aw"), (bool)v["braced"]);
    }
}

/// <summary>An end plate design as the window and the report see it.</summary>
public sealed class EndPlateResult : ConnectionDesign
{
    private readonly EndPlateCase _case;
    private readonly IReadOnlyList<(EndPlateForces Force, EndPlateCapacity Capacity)> _capacities;

    public EndPlateResult(EndPlateCase c, EndPlateSizes sizes, EndPlateDesign design, NationalAnnex na)
    {
        _case = c; Sizes = sizes; Design = design; Annex = na;
        // Lines without a limit are information. They are in Info and in the tables.
        Governing = design.Outcome.Governing.Where(r => !double.IsInfinity(r.Rd)).ToList();
        Detailing = design.Detailing.Where(r => !double.IsInfinity(r.Rd)).ToList();
        _capacities = c.EndForces.Select(f => (f, Capacity(f))).ToList();
    }

    /// <summary>Sagging is hogging of the joint turned over, as in the checks.</summary>
    private EndPlateCapacity Capacity(EndPlateForces f) => f.Mb < 0
        ? EndPlateChecks.Capacity(Design.Members, Design.Geometry.Flipped(Design.Members.Beam.H), f with { Mb = -f.Mb, MbOther = -f.MbOther }, Annex)
        : EndPlateChecks.Capacity(Design.Members, Design.Geometry, f, Annex);

    public EndPlateSizes Sizes { get; }
    public EndPlateDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Sizes;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing { get; }
    public override IReadOnlyList<CheckResult> Governing { get; }
    internal bool BothSides => _case.BothSides;

    /// <summary>Where the calculation would be too favourable. The design does not count as passed then.</summary>
    public override string Missing
    {
        get
        {
            var (b, steel) = (Design.Members.Beam, Design.Members.BeamSteel);
            double npl = b.A * steel.Fy(b.Tf) / Annex.GammaM0, vpl = b.AvZ * steel.Fy(b.Tw) / Math.Sqrt(3) / Annex.GammaM0;
            // Table 6.3: the engine takes ω for β = 1. For β up to 2 that is at most twice too high, so below half the resistance it is safe anyway.
            if (_capacities.Any(x => x.Capacity.Beta > 1.001 && Math.Abs(x.Force.Mb) > 0.5 * x.Capacity.MjRd))
                return "the moments on the two sides of the column differ too much for the check of the column web (β above 1)";
            if (_capacities.Any(x => Math.Abs(x.Force.Nb) > 0.05 * npl)) return $"the axial force in the beam is above 5 % of its resistance ({0.05 * npl / 1e3:0} kN), which is not calculated yet";
            if (_capacities.Any(x => Math.Abs(x.Force.Vb) > 0.5 * vpl)) return $"the shear is above half the shear resistance of the beam ({0.5 * vpl / 1e3:0} kN). Its effect on the moment resistance is not calculated yet";
            return "";
        }
    }

    /// <summary>The combination with the most used moment resistance, and its resistance.</summary>
    private (EndPlateForces Force, EndPlateCapacity Capacity) Worst => _capacities.OrderByDescending(x => Math.Abs(x.Force.Mb) / Math.Max(x.Capacity.MjRd, 1)).First();
    /// <summary>What limits the bolt rows in that combination.</summary>
    internal IEnumerable<string> LimitedBy => Worst.Capacity.Rows.Select(r => r.LimitedBy);
    /// <summary>The lowest initial stiffness of all combinations with a moment.</summary>
    private double Stiffness => _capacities.Where(x => Math.Abs(x.Force.Mb) > 1e4).DefaultIfEmpty(Worst).Min(x => x.Capacity.SjIni);

    /// <summary>Limits of §5.2.2.5 for a beam: rigid from here, nominally pinned up to there. N·mm/rad.</summary>
    private (double Rigid, double Pinned) Limits(double length)
    {
        double eil = 210000 * Design.Members.Beam.Iy / length;
        return ((Sizes.Braced ? 8 : 25) * eil, 0.5 * eil);
    }
    private string Class(double length)
    {
        var (rigid, pinned) = Limits(length);
        return Stiffness >= rigid ? "rigid" : Stiffness <= pinned ? "nominally pinned" : "semi-rigid";
    }
    private string Strength
    {
        get
        {
            double mpl = Design.Members.Beam.WplY * Design.Members.BeamSteel.Fy(Design.Members.Beam.Tf) / Annex.GammaM0, m = Worst.Capacity.MjRd;
            return m >= mpl ? "full strength" : m <= 0.25 * mpl ? "below a quarter of the beam's strength" : "partial strength";
        }
    }
    /// <summary>Stiffness for the elastic calculation in Robot, §5.1.2: initial up to 2/3 of the resistance, otherwise half of it (Table 5.2).</summary>
    private double ForRobot => _capacities.All(x => Math.Abs(x.Force.Mb) <= x.Capacity.MjRd * 2 / 3) ? Stiffness : Stiffness / 2;
    private static string Unit(double stiffness) => $"{stiffness / 1e6:#,0} kNm/rad";

    public override string Info => $"Stiffness Sj,ini = {Unit(Stiffness)}: " + string.Join(", ", _case.Joint.Beams.Select(b => b.Length > 0 ? Class(b.Length) + (BothSides ? $" for beam {b.Bar}" : "") : "class not known, because the beam length could not be read"))
        + $" ({(Sizes.Braced ? "braced" : "unbraced")} frame). {char.ToUpper(Strength[0])}{Strength.Substring(1)}.";

    public override IReadOnlyList<string> Warnings
    {
        get
        {
            var (g, m, list) = (Design.Geometry, Design.Members, new List<string>());
            foreach (var b in _case.Joint.Beams.Where(b => !b.Released && b.Length > 0))
            {
                var (rigid, _) = Limits(b.Length);
                string cls = Class(b.Length), sj = Unit(ForRobot);
                if (b.Spring is { } spring)
                {
                    if (double.IsNaN(spring)) list.Add($"The end of beam {b.Bar} is elastic in Robot in a way this program cannot read. Compare it with Sj = {sj}.");
                    else if (spring > 1.2 * ForRobot || spring < ForRobot / 1.2)
                        list.Add($"The end of beam {b.Bar} has a stiffness of {Unit(spring)} in Robot, but this connection has {sj}. Change it in Robot and calculate again.");
                }
                else if (cls != "rigid")
                    list.Add($"Robot takes the end of beam {b.Bar} as fully rigid, but this connection is {cls}: {Unit(Stiffness)}, rigid needs {Unit(rigid)}. The real moments differ from Robot's. Make the connection stiffer, or give the bar end in Robot an elastic stiffness of {sj} and calculate again.");
            }
            double leg = g.FlangeWeldThroat * Math.Sqrt(2);
            if (Math.Min(g.ExtTop, g.ExtBottom) < leg) list.Add($"The plate ends too close to the beam flange for the weld on the outside. It must stick out {Math.Ceiling(leg):0} mm or more.");
            if (g.Bp > m.Column.B + 0.5) list.Add($"The end plate ({g.Bp:0} mm) is wider than the column flange ({m.Column.B:0} mm).");
            if (Math.Max(m.Beam.B, m.Column.B) / 2 < g.W / 2 + g.Bolt.Dm / 2) list.Add("The bolts are too far out for the column flange.");
            return list;
        }
    }

    private string Ductility
    {
        get
        {
            var g = Design.Geometry;
            double max = 0.36 * g.Bolt.D * Math.Sqrt(g.BoltGrade.Fub / g.PlateSteel.Fy(g.Tp));
            return g.Tp <= max ? $"The plate is thin enough to turn plastically ({g.Tp:0.#} mm, limit {max:0.0} mm)." : $"The plate is too thick to turn plastically ({g.Tp:0.#} mm, limit {max:0.0} mm). Use elastic moments from Robot, not plastic ones.";
        }
    }

    public override string NotChecked => "Not checked: the beam and the column themselves, and column web stiffeners (there are none).";
    public override string Codes => "EN 1993-1-8 (component method), EN 1993-1-1";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The column has no stiffeners or web plates. It must run on above and below the end plate far enough that its end has no influence.",
        "The moments are those at the node, where the centre lines meet, not at the face of the column.",
        "The beam and the column themselves are not checked. Sideways shear and sideways moment are not designed for.",
        "The bolts are not preloaded.",
        $"The frame is taken as {(Sizes.Braced ? "braced" : "unbraced")}. This decides which stiffness counts as rigid. The span is taken as the length of the bar in Robot.",
        Ductility,
    };

    public override IReadOnlyList<(string Title, ForceTable Table)> Tables
    {
        get
        {
            var list = new List<(string, ForceTable)>();
            foreach (var side in _capacities.Where(x => Math.Abs(x.Force.Mb) > 1e4).DefaultIfEmpty(Worst).GroupBy(x => x.Force.Mb < 0))
            {
                var (f, cap) = side.OrderByDescending(x => Math.Abs(x.Force.Mb) / Math.Max(x.Capacity.MjRd, 1)).First();
                double h = Design.Members.Beam.H;
                list.Add(($"Bolt rows in tension, {(side.Key ? "bottom" : "top")} of the beam in tension", new ForceTable(
                    $"{f.CaseName}. Mj,Rd = Σ hr · Ft,Rd = {cap.MjRd / 1e6:0.0} kNm against {Math.Abs(f.Mb) / 1e6:0.0} kNm. {cap.Notes} Other rows carry shear only.",
                    new[] { "Row", "Below beam top (mm)", "Lever arm h (mm)", "Ft,Rd (kN)", "Limited by" },
                    cap.Rows.Select(r => (IReadOnlyList<string>)new[] { $"{r.Index}", $"{(side.Key ? h - r.FromBeamTop : r.FromBeamTop):0.#}", $"{r.LeverArm:0.0}", $"{r.Ft / 1e3:0.0}", r.LimitedBy }).ToList())));
            }
            var rows = new List<IReadOnlyList<string>> { new[] { "Initial stiffness Sj,ini", Unit(Stiffness), "EN 1993-1-8 §6.3.1" }, new[] { "Stiffness to use in Robot", Unit(ForRobot), "§5.1.2, Table 5.2" } };
            foreach (var b in _case.Joint.Beams.Where(b => b.Length > 0))
            {
                var (rigid, pinned) = Limits(b.Length);
                rows.Add(new[] { $"Beam {b.Bar}, {b.Length / 1e3:0.00} m: {Class(b.Length)}", $"rigid from {Unit(rigid)}, pinned up to {Unit(pinned)}", $"§5.2.2.5, {(Sizes.Braced ? "braced" : "unbraced")}" });
                rows.Add(new[] { $"Beam {b.Bar} in Robot", b.Released ? "hinged" : b.Spring is { } s ? double.IsNaN(s) ? "elastic, not read" : "elastic, " + Unit(s) : "rigid", "" });
            }
            rows.Add(new[] { "Strength", Strength, "§5.2.3" });
            list.Add(("Stiffness and classification", new ForceTable(Ductility, new[] { "", "Value", "Clause" }, rows)));
            return list;
        }
    }

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var (g, m) = (Design.Geometry, Design.Members);
            return new[]
            {
                (BothSides ? "Beams" : "Beam", BeamIntoBeamCase.Beam(m.Beam, m.BeamSteel)), ("Column", BeamIntoBeamCase.Beam(m.Column, m.ColumnSteel)),
                ("End plate", $"{g.Hp(m.Beam.H):0.#} × {g.Bp:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}, {g.ExtTop:0.#} mm above and {g.ExtBottom:0.#} mm below the beam"),
                ("Bolts", $"{2 * g.RowsFromBeamTop.Count} {g.Bolt} {g.BoltGrade}, holes {g.Bolt.D0:0.#} mm, w = {g.W:0.#} mm. Rows at {string.Join(", ", g.RowsFromBeamTop.Select(r => r.ToString("0.#")))} mm below the top of the beam"),
                ("Welds", $"Fillet welds on both sides: flanges a = {g.FlangeWeldThroat:0.#} mm, web a = {g.WebWeldThroat:0.#} mm"),
            };
        }
    }

    public override IReadOnlyList<View> Views() => EndPlateViews.All(this);
    public override View View3D(double yaw = 35, double pitch = 18) => EndPlateViews.Create3D(this, yaw, pitch);
}
