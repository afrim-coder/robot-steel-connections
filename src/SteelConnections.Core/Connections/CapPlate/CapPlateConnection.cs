using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Members;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Parts;

namespace SteelConnections.Core.Connections.CapPlate;

public sealed class CapPlateType : IConnectionType
{
    public string Name => "Cap plate";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        var j = BeamOverColumn.TryCreate(joint.Members, out reason);
        var input = j is null ? null : CapPlateInput.TryCreate(j, out reason);
        if (input is null) return null;
        if (j!.Opposite is null) return new CapPlateCase(this, j, input);
        var upper = j.FromOpposite();
        return CapPlateInput.TryCreate(upper, out reason) is { } above ? new StackedColumnCase(this, new CapPlateCase(this, j, input), new CapPlateCase(this, upper, above)) : null;
    }
}

public sealed class CapPlateCase : ConnectionCase
{
    public CapPlateCase(IConnectionType type, BeamOverColumn joint, CapPlateInput input) { Type = type; Joint = joint; Input = input; }

    public override IConnectionType Type { get; }
    public BeamOverColumn Joint { get; }
    public CapPlateInput Input { get; }

    public override string Title => (Joint.Above ? "Column on top of " : "Cap plate under ") + (IsBeamEnd ? "a beam end" : "a continuous beam");
    internal bool IsBeamEnd => Joint.BeamB is null;
    public override string Describe()
    {
        string text = $"{MemberText.Of(Joint.BeamA.Section)} {(Joint.Above ? IsBeamEnd ? "ending under" : "running under" : IsBeamEnd ? "ending on" : "running over")} column {Joint.Column.Bar}, {MemberText.Of(Joint.Column.Section)}.";
        var worst = Joint.Forces.OrderByDescending(f => f.ColumnCompression).FirstOrDefault();
        return worst is null ? text : text + Environment.NewLine + $"Largest column force: {K(worst.ColumnCompression)} kN compression ({worst.CaseName}).";
    }
    public override string Bars => "beam " + string.Join(", ", new[] { Joint.BeamA, Joint.BeamB }.OfType<JointMember>().Select(m => m.Bar).Distinct()) + "; column " + Joint.Column.Bar;
    public override IReadOnlyList<string> CaseNames => Input.Forces.Select(f => f.CaseName).ToList();
    public override IReadOnlyList<string> Warnings => Joint.Warnings;
    public override ForceTable Forces => new(
        "N positive in tension. \"In plane\" is bending or shear along the beam. Beam values are the largest of both sides.",
        new[] { "Combination", "Column N (kN)", "V in plane (kN)", "V across (kN)", "M in plane (kNm)", "M across (kNm)", "Beam M (kNm)", "Beam V (kN)" },
        Input.Forces.Select(x => (IReadOnlyList<string>)new[] { x.CaseName, K(x.NColumn), K(x.Vx), K(x.Vy), M(x.MAboutY), M(x.MAboutX), M(x.MBeam), K(x.VBeam) }).ToList());

    public override ConnectionDesign Design(NationalAnnex na) => new CapPlateResult(this, CapPlateDesigner.Design(Input.Members, Input.Forces, na,
        beamEndDistance: IsBeamEnd ? AssumedEnd : null, skewDeg: Input.SkewDeg));
    public override IConnectionGeometry StartSizes(NationalAnnex na) => StartPlate(na, IsBeamEnd ? AssumedEnd : null);
    internal CapPlateGeometry StartPlate(NationalAnnex na, double? end) =>
        CapPlateDesigner.Design(Input.Members, Array.Empty<CapPlateForces>(), na, beamEndDistance: end, skewDeg: Input.SkewDeg).Geometry;
    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na) =>
        new CapPlateResult(this, CapPlateDesigner.Verify(Input.Members, (CapPlateGeometry)geometry, Input.Forces, na));

    /// <summary>
    /// Column centre to beam end, mm. Robot only has the bar's axis, so this is assumed: just past the bolts beside the column.
    /// </summary>
    internal double AssumedEnd => Math.Ceiling((Input.Members.Column.H / 2 + SkewExtra + 1.5 * 18 + 25) / 5) * 5;
    /// <summary>The bolts of a skewed beam are further apart to stay clear of the column's corners.</summary>
    private double SkewExtra
    {
        get
        {
            double a = Math.Abs(Input.SkewDeg) * Math.PI / 180, h = Input.Members.Column.H;
            return ((h + (Input.Members.Beam.B - 60) * Math.Sin(a)) / Math.Cos(a) - h) / 2;
        }
    }

    /// <summary>Corner cut of the stiffeners, clear of the beam's root radius.</summary>
    internal double Snipe => Math.Ceiling((Input.Members.Beam.R + 5) / 5) * 5;

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (CapPlateGeometry)geometry;
        const string bolts = "Bolts (4), mm", plate = "Cap plate, mm", weld = "Column weld, mm";
        return new[]
        {
            FieldOf.Bolt(bolts, "bolt", "Size", g.Bolt), FieldOf.BoltClass(bolts, "boltGrade", "Grade", g.BoltGrade),
            FieldOf.Text(bolts, "p along beam, g across"),
            FieldOf.Number(bolts, "p", "p", g.P, 20, 1000, 5), FieldOf.Number(bolts, "g", "g", g.G, 20, 1000, 5),
            FieldOf.Number(plate, "lp", "Length", g.Lp, 50, 1500, 5), FieldOf.Number(plate, "bp", "Width", g.Bp, 50, 1000, 5),
            FieldOf.Number(plate, "tp", "Thickness", g.Tp, 4, 80), FieldOf.Steel(plate, "steel", "Steel", g.PlateSteel),
            FieldOf.Number(weld, "a", "Throat a", g.ColumnWeldThroat, 3, 20), FieldOf.Check(weld, "contact", "End machined", g.ContactBearing),
        }.Concat(BeamFields(g)).ToList();
    }

    protected override IReadOnlyList<PartSlot> MakeSlots() => PlateSlots("cap", "").Concat(BeamSlots()).ToList();
    /// <param name="own">What the keys of the inputs start with.</param>
    internal IEnumerable<PartSlot> PlateSlots(string role, string own)
    {
        string column = $"column {Joint.Column.Bar}", beam = $"beam {Joint.BeamA.Bar}", plate = "plate:" + role;
        return new[]
        {
            new PartSlot(plate, column, Joint.Above ? $"Plate under {column}" : $"Cap plate on {column}", own + "lp", own + "bp", own + "tp", own + "steel"),
            new PartSlot("weld:" + role, column, $"Weld between the plate and {column}", own + "a", own + "contact") { On = new[] { plate }, Without = new Dictionary<string, object> { [own + "a"] = 0.0 } },
            new PartSlot("bolts:" + role, beam, $"Bolts through the {(Joint.Above ? "top" : "bottom")} flange of {beam}", own + "bolt", own + "boltGrade", own + "p", own + "g") { On = new[] { plate } },
        };
    }
    internal IEnumerable<PartSlot> BeamSlots()
    {
        string beam = $"beam {Joint.BeamA.Bar}";
        yield return new PartSlot("stiffener:web", beam, $"Web stiffeners in {beam}", "bs", "ts", "as") { Required = false, Toggle = "stiff" };
        if (IsBeamEnd) yield return new PartSlot(PartSlot.Members, "", "Members", "end");
    }

    /// <summary>Inputs for what is done to the beam.</summary>
    internal IEnumerable<InputField> BeamFields(CapPlateGeometry g)
    {
        var b = Input.Members.Beam;
        const string stiff = "Beam stiffeners, mm";
        var fields = new List<InputField>
        {
            FieldOf.Check(stiff, "stiff", "Use stiffeners", g.Stiffeners is not null),
            FieldOf.Number(stiff, "bs", "Width", g.Stiffeners?.Bs ?? Math.Floor(((b.B - b.Tw) / 2 - 5) / 5) * 5, 20, 500, 5, "stiff"),
            FieldOf.Number(stiff, "ts", "Thickness", g.Stiffeners?.Ts ?? 10, 4, 60, 1, "stiff"),
            FieldOf.Number(stiff, "as", "Weld a", g.StiffenerWeldThroat, 3, 20, 1, "stiff"),
        };
        const string end = "Beam end, mm";
        if (g.BeamEndDistance is { } e)
            fields.AddRange(new[] { FieldOf.Number(end, "end", "Past centre", e, 20, 2000, 5), FieldOf.Text(end, "from column centre,"), FieldOf.Text(end, "assumed: not in Robot") });
        return fields;
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        return new CapPlateGeometry(N("tp"), N("lp"), N("bp"), FieldOf.Steel(v["steel"]),
            BoltSize.Get((string)v["bolt"]), BoltGrade.Parse((string)v["boltGrade"]), N("p"), N("g"), N("a"),
            (bool)v["stiff"] ? new BearingStiffenerPair(N("bs"), N("ts"), Snipe) : null, N("as"), (bool)v["contact"],
            v.ContainsKey("end") ? N("end") : null, Input.SkewDeg);
    }
}

/// <summary>A cap plate design as the window and the report see it.</summary>
public sealed class CapPlateResult : ConnectionDesign
{
    private readonly CapPlateCase _case;
    /// <summary>The FEM model has one column, below the beam.</summary>
    public bool HasFem => !_case.Joint.Above && Design.Geometry.SkewDeg == 0;
    public CapPlateResult(CapPlateCase c, CapPlateDesign design) { _case = c; Design = design; }

    public CapPlateDesign Design { get; }
    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry => Design.Geometry;
    public override NationalAnnex Annex => Design.Annex;
    public override IReadOnlyList<CheckResult> Detailing => Design.Detailing;
    public override IReadOnlyList<CheckResult> Governing => Design.Outcome.Governing;
    public override bool IsMemberCheck(CheckResult c) => CapPlateDesign.IsMemberCheck(c);

    public override string MemberWarning
    {
        get
        {
            if (Design.BeamMemberPasses) return "";
            var c = Governing.First(IsMemberCheck);
            return $"THE BEAM ITSELF IS TOO SMALL at this column: {c.Ed / 1e6:0.0} kNm against {c.Rd / 1e6:0.0} kNm ({c.Utilization:P0}). "
                + "No connection can fix this. Change the beam or the loads first, then design the connection again.";
        }
    }

    public override IReadOnlyList<string> Warnings => Design.Geometry.SkewDeg == 0 ? Array.Empty<string>() : new[]
    {
        $"Assumption: the beam is at {Math.Abs(Design.Geometry.SkewDeg):0.#}° to the column. The plate is square to the column and the bolts run along the beam. Check this against the drawings.",
    };

    public override string NotChecked => "Not checked: lateral buckling of the beam and buckling of the column.";
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, EN 1993-1-5";
    public override IReadOnlyList<string> Limitations => new[]
    {
        "Buckling of the column is not checked.",
        "Lateral torsional buckling of the beam is not checked.",
        "The beam is only checked in bending with shear at this column, not along its length.",
    }.Concat(_case.Joint.Above ? new[] { "The column stands on the beam. The checks call the plate under it the cap plate." } : new string[0]).Concat(Design.Geometry.IsBeamEnd ? new[] { "The distance from the column centre to the beam end is not in the Robot model. Check it against the drawings." } : new string[0]).Concat(Design.Geometry.SkewDeg != 0 ? new[] { "Column forces are turned to the direction of the beam. For the column weld the moments are turned back to the column, on the safe side." } : new string[0]).ToList();

    public override IReadOnlyList<(string Name, string Text)> Inputs => BeamText().Concat(ColumnText()).Concat(StiffenerText()).ToList();

    internal IEnumerable<(string Name, string Text)> BeamText()
    {
        var b = Design.Members.Beam;
        yield return ("Beam", $"{b.Name}, {Design.Members.BeamSteel}: h = {b.H:0.#}, b = {b.B:0.#}, tw = {b.Tw:0.#}, tf = {b.Tf:0.#}, r = {b.R:0.#} mm. Wpl,y = {b.WplY / 1e3:0.0} cm³");
        if (Design.Geometry.BeamEndDistance is { } e) yield return ("Beam end", $"{e:0.#} mm past the column centre");
    }

    internal IEnumerable<(string Name, string Text)> ColumnText()
    {
        var (g, c) = (Design.Geometry, Design.Members.Column);
        yield return ("Column", $"{c.Name}, {Design.Members.ColumnSteel}: {c.H:0.#} mm along the beam, {c.B:0.#} mm across, t = {c.T:0.#} mm" + (g.SkewDeg != 0 ? $". The beam is at {Math.Abs(g.SkewDeg):0.#}° to it" : ""));
        yield return ("Cap plate", $"{g.Lp:0.#} × {g.Bp:0.#} × {g.Tp:0.#} mm, {g.PlateSteel}");
        yield return ("Bolts", $"4 × {g.Bolt} {g.BoltGrade}, p = {g.P:0.#} mm along the beam, g = {g.G:0.#} mm across. Holes {g.Bolt.D0:0.#} mm. e1 = {g.E1:0.#}, e2 = {g.E2Plate:0.#} mm");
        yield return ("Column weld", $"Fillet weld all round, throat a = {g.ColumnWeldThroat:0.#} mm." + (g.ContactBearing ? " Column end machined: compression goes through contact." : ""));
    }

    internal IEnumerable<(string Name, string Text)> StiffenerText()
    {
        var g = Design.Geometry;
        yield return ("Beam stiffeners", g.Stiffeners is { } st
            ? $"One each side of the web: {st.Bs:0.#} × {st.Ts:0.#} mm, {g.PlateSteel}, corner cut {st.Snipe:0.#} mm, fillet welds to the web a = {g.StiffenerWeldThroat:0.#} mm" : "None");
    }

    public override IReadOnlyList<View> Views() => CapPlateViews.All(Design, _case.Joint.Above);
    public override View View3D(double yaw = 35, double pitch = 18) => CapPlate3D.Create(Design, yaw, pitch, _case.Joint.Above);
}
