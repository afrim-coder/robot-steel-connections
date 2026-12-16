using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Parts;

namespace SteelConnections.Core.Connections.FlangePlate;

public sealed class FlangePlateType : IConnectionType
{
    public string Name => "Moment: flange plates";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        if (BeamIntoBeam.TryCreate(joint.Members, out reason, bothSides: true) is not { } found) return null;
        try { return new FlangePlateCase(this, found); }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
    }
}

/// <summary>Plates over and under the beam that runs on carry the moment, a header plate carries the shear.</summary>
public sealed class FlangePlateCase : BeamIntoBeamCase
{
    private const string Own = "header.";

    public FlangePlateCase(IConnectionType type, BeamIntoBeam joint) : base(type, joint)
    {
        Members = new FlangePlateMembers(Primary, PrimarySteel, Secondary, SecondarySteel);
        Header = new HeaderPlateCase(type, joint);
        // Robot's My is positive in sagging, M here in hogging. With a beam on both sides, each side is a row.
        EndForces = joint.Opposite is null
            ? joint.Forces.Select(f => new FlangePlateForces(f.CaseName, -f.My, f.V, f.N)).ToList()
            : joint.Forces.Zip(joint.OppositeForces, (f, o) => new[]
            {
                new FlangePlateForces($"{f.CaseName} (beam {joint.Secondary.Bar})", -f.My, f.V, f.N, -o.My),
                new FlangePlateForces($"{f.CaseName} (beam {joint.Opposite.Bar})", -o.My, o.V, o.N, -f.My),
            }).SelectMany(x => x).ToList();
    }

    public FlangePlateMembers Members { get; }
    public IReadOnlyList<FlangePlateForces> EndForces { get; }
    internal HeaderPlateCase Header { get; }
    public bool BothSides => Joint.Opposite != null;

    protected override bool Pinned => false;
    public override string Title => BothSides ? "Moment connection with flange plates, a beam on both sides of a beam" : "Moment connection with flange plates, beam into one side of a beam";
    protected override string ForceNote => "";
    public override string Describe()
    {
        string moment = $" Largest end moment: {M(EndForces.Max(f => Math.Abs(f.M)))} kNm.";
        if (Joint.Opposite is null) return base.Describe() + moment;
        return $"Beams {Joint.Secondary.Bar} and {Joint.Opposite.Bar}, {MemberText.Of(Joint.Secondary.Section)}, end on both sides of beam {Joint.Primary.Bar}, {MemberText.Of(Joint.Primary.Section)}."
            + Environment.NewLine + $"Largest shear: {K(EndForces.Max(f => Math.Abs(f.V)))} kN." + moment;
    }
    public override string Bars => Joint.Opposite is null ? base.Bars : $"beams that end here {Joint.Secondary.Bar} and {Joint.Opposite.Bar}; beam that runs on {Joint.Primary.Bar}";
    public override IReadOnlyList<string> CaseNames => EndForces.Select(f => f.CaseName).ToList();
    public override ForceTable Forces => new("End forces of the beam" + (BothSides ? "s that end" : " that ends") + " here. N positive in tension, M positive when the top is in tension. V sideways is not designed for.",
        new[] { "Combination", "V (kN)", "N (kN)", "M (kNm)", "M other side (kNm)" },
        EndForces.Select(f => (IReadOnlyList<string>)new[] { f.CaseName, K(f.V), K(f.N), M(f.M), M(f.MOther) }).ToList());

    public override ConnectionDesign Design(NationalAnnex na) => new FlangePlateResult(this, FlangePlateDesigner.Design(Members, EndForces, na), na);
    public override IConnectionGeometry StartSizes(NationalAnnex na) => FlangePlateDesigner.Design(Members, Array.Empty<FlangePlateForces>(), na).Geometry;
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na) =>
        new FlangePlateResult(this, FlangePlateDesigner.Verify(Members, (FlangePlateGeometry)geometry, EndForces, na), na);

    protected override IReadOnlyList<PartSlot> MakeSlots()
    {
        string beams = BothSides ? $"{End} and beam {Joint.Opposite!.Bar}" : End;
        return new[]
        {
            new PartSlot("plate:flange", End, $"Flange plates, top and bottom, on {beams}", "tf", "bf", "steel", "end"),
            new PartSlot("bolts:flange", End, $"Bolts through the flanges of {beams}", "bolt", "boltGrade", "rows", "p", "g", "c") { On = new[] { "plate:flange" } },
        }.Concat(Header.HeaderSlots(Own)).ToList();
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (FlangePlateGeometry)geometry;
        const string bolts = "Flange bolts, mm", plate = "Flange plates, mm";
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade), FieldOf.Number(bolts, "rows", "Rows per beam", g.RowsPerSide, 1, 8),
            FieldOf.Number(bolts, "p", "Pitch p", g.Pitch, 20, 300, 5), FieldOf.Number(bolts, "g", "Gauge g", g.Gauge, 20, 400, 5), FieldOf.Number(bolts, "c", "First row", g.C, 50, 1000, 5),
            FieldOf.Number(plate, "tf", "Thickness", g.Tf, 4, 60), FieldOf.Number(plate, "bf", "Width", g.Bf, 40, 600, 5), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(plate, "end", "Bolt to end", g.EndDistance, 10, 200, 5), FieldOf.Text(plate, "top and bottom equal"),
        }.Concat(Header.Fields(g.Header).Where(f => f.Key != "drop").Select(f => f with   // the flange plates need both beams at one level
        {
            Group = f.Group.Replace("Bolts (2 columns)", "Header plate bolts"), Key = f.Key == "" ? "" : Own + f.Key, EnabledBy = f.EnabledBy is null ? null : Own + f.EnabledBy,
        })).ToList();
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        var header = v.Where(x => x.Key.StartsWith(Own, StringComparison.Ordinal)).ToDictionary(x => x.Key.Substring(Own.Length), x => x.Value);
        header["drop"] = 0.0;
        return new FlangePlateGeometry(N("tf"), N("bf"), FieldOf.Steel(v["steel"]), BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), (int)Math.Round(N("rows")),
            N("p"), N("g"), N("c"), N("end"), (HeaderPlateGeometry)Header.Geometry(header));
    }
}

/// <summary>A flange plate design as the window and the report see it.</summary>
public sealed class FlangePlateResult : ConnectionDesign
{
    private readonly FlangePlateCase _case;

    public FlangePlateResult(FlangePlateCase c, FlangePlateDesign design, NationalAnnex na)
    {
        _case = c; Design = design; Annex = na;
        // The unbalanced moment has no resistance to check against, so it is a warning.
        Governing = design.Outcome.Governing.Where(r => !double.IsInfinity(r.Rd)).Select(WithBothShears).ToList();
    }

    public FlangePlateDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Design.Geometry;
    public override NationalAnnex Annex { get; }
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing { get; }
    public override bool IsMemberCheck(CheckResult c) => FlangePlateDesigner.IsMemberCheck(c);

    /// <summary>With a beam on both sides, the web of the beam that runs on takes the shear of both through the same bolts.</summary>
    private CheckResult WithBothShears(CheckResult r)
    {
        const string head = "Header plate: ";
        if (!_case.BothSides || !(r.Name.StartsWith(head + "Primary web", StringComparison.Ordinal) || r.Name.StartsWith(head + "Bearing on the primary web", StringComparison.Ordinal))) return r;
        return _case.Joint.Forces.Zip(_case.Joint.OppositeForces, (f, o) =>
                HeaderPlateChecks.Run(_case.Header.Members, Design.Geometry.Header, new HeaderPlateForces(f.CaseName, Math.Abs(f.V) + Math.Abs(o.V)), Annex)
                    .Where(c => head + c.Name == r.Name).Select(c => c with { Name = r.Name, GoverningCombination = f.CaseName + " (both beams)" }))
            .SelectMany(x => x).OrderByDescending(c => c.Utilization).First();
    }

    public override string Missing => _case.BothSides ? "" : $"the fixing of the flange plates to beam {_case.Joint.Primary.Bar} is not designed";
    public override string MemberWarning => string.Join(" ", Governing.Where(c => IsMemberCheck(c) && !c.Passes)
        .Select(c => $"The beam that ends here is overloaded in bending at the first bolts ({c.Utilization:P0}). No connection can repair that."));

    /// <summary>Largest twisting moment on the beam that runs on, N·mm: the moments and the shears of both sides that do not balance.</summary>
    private double Twisting()
    {
        double arm = Design.Members.Primary.Tw / 2 + Design.Geometry.Header.Tp;
        var j = _case.Joint;
        return j.Forces.Select((f, i) => j.Opposite is null ? Math.Abs(f.My) + Math.Abs(f.V) * arm
            : Math.Abs(f.My - j.OppositeForces[i].My) + Math.Abs(Math.Abs(f.V) - Math.Abs(j.OppositeForces[i].V)) * arm).Max();
    }

    public override IReadOnlyList<string> Warnings
    {
        get
        {
            var (g, m, primary) = (Design.Geometry, Design.Members, _case.Joint.Primary.Bar);
            var list = new List<string>();
            if (!_case.BothSides)
                list.Add($"There is no beam on the other side of beam {primary}. The flange plates must then be fixed to beam {primary} itself, and beam {primary} must carry the moment in torsion. A pinned connection is usually better here.");
            if (Twisting() > 1e4)
                list.Add($"Not checked: beam {primary} is twisted by {Twisting() / 1e6:0.0} kNm" + (_case.BothSides ? ", because the two sides do not balance." : "."));
            // The nuts of the flange bolts are right above the notch stiffeners
            double from = m.Primary.Tw / 2 + g.Header.Tp + g.Header.NotchLength, gap = Math.Min(g.Header.NotchTop, g.Header.NotchBottom) - m.Secondary.Tf, nut = 1.1 * g.Bolt.D;
            if (g.Header.HasNotchStiffeners && g.C - g.Bolt.Dm / 2 < from + g.Header.NotchStiffenerExtension
                && g.Gauge / 2 - g.Bolt.Dm / 2 < m.Secondary.Tw / 2 + g.Header.NotchStiffenerOutstand && gap - nut < 30)
                list.Add((gap < nut ? $"The notch stiffeners hit the nuts of the flange bolts ({nut - gap:0} mm)."
                    : $"There is only {gap - nut:0} mm between the nuts of the flange bolts and the notch stiffeners. A spanner may not fit.") + " Move the first row past the stiffeners, or make the notches deeper.");
            return list;
        }
    }

    public override string NotChecked => "Not checked: twisting of the beam that runs on, buckling of the notched beam" + (_case.BothSides ? "." : ", and the fixing of the flange plates to the beam that runs on.");
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, SCI P358";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "The flange plates carry the moment and the header plate carries the shear. The sideways shear from Robot is not designed for.",
        BeamIntoBeamCase.Level(0),
        "The bolts are not preloaded. They can slip a little before they carry the moment.",
        "The stiffness of the connection is not calculated. Robot takes it as fully rigid.",
        "Twisting of the beam that runs on is not checked.",
        "Lateral buckling and local buckling of the notched beam are not checked.",
    }.Concat(_case.BothSides ? new[] { "The web of the beam that runs on is checked for the shear of both beams together." }
        : new[] { $"There is no beam on the other side. The fixing of the flange plates to beam {_case.Joint.Primary.Bar} is not designed." }).ToList();

    internal HeaderPlateDesign HeaderDesign => HeaderPlateDesigner.Verify(_case.Header.Members, Design.Geometry.Header,
        _case.EndForces.Select(f => new HeaderPlateForces(f.CaseName, Math.Abs(f.V), f.N)).ToList(), Annex);

    public override IReadOnlyList<(string Name, string Text)> Inputs
    {
        get
        {
            var g = Design.Geometry;
            var own = new[]
            {
                (Name: "Flange plates", Text: $"Top and bottom, {g.Bf:0.#} × {g.Tf:0.#} mm, {g.PlateSteel}, " + (_case.BothSides ? $"{g.Lf:0.#} mm long" : $"to {g.Lf / 2:0.#} mm past the web of the beam that runs on")),
                (Name: "Flange bolts", Text: $"{g.BoltsPerSide} {g.Bolt} {g.BoltGrade} per plate and beam, {g.RowsPerSide} rows × 2. First row {g.C:0.#} mm from the web of the beam that runs on, "
                    + (g.RowsPerSide > 1 ? $"p = {g.Pitch:0.#}, " : "") + $"g = {g.Gauge:0.#}, {g.EndDistance:0.#} mm to the plate end. Holes {g.Bolt.D0:0.#} mm"),
            };
            var header = new HeaderPlateResult(_case.Header, HeaderDesign, Annex).Inputs
                .Select(t => (Name: t.Name == "Bolts" ? "Header plate bolts" : t.Name == "Weld" ? "Header plate weld" : t.Name, t.Text)).ToList();
            return header.Take(2).Concat(own).Concat(header.Skip(2)).ToList();   // beams first
        }
    }

    public override IReadOnlyList<View> Views() => FlangePlateViews.All(this, _case.BothSides);
    public override View View3D(double yaw = 35, double pitch = 18) => FlangePlateViews.Create3D(this, _case.BothSides, yaw, pitch);
}
