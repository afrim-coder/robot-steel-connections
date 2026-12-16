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

/// <summary>Two cap plates: one under the beam, one on top of it. The stiffeners and the beam end are the same in both.</summary>
public sealed record StackedGeometry(CapPlateGeometry Below, CapPlateGeometry Above) : IConnectionGeometry
{
    public string Describe()
    {
        static string Plate(CapPlateGeometry g) => $"{g.Lp:0}×{g.Bp:0}×{g.Tp:0} {g.PlateSteel}, 4 × {g.Bolt} {g.BoltGrade} (p = {g.P:0}, g = {g.G:0}), column weld a = {g.ColumnWeldThroat:0}" + (g.ContactBearing ? ", column end in full contact" : "");
        return $"Plate below the beam {Plate(Below)}. Plate on top {Plate(Above)}. "
            + (Below.Stiffeners is { } s ? $"Web stiffeners 2 × {s.Bs:0}×{s.Ts:0}, welds a = {Below.StiffenerWeldThroat:0}" : "No web stiffeners")
            + (Below.BeamEndDistance is { } e ? $", beam end {e:0} mm from the column centre" : "")
            + (Below.SkewDeg != 0 ? $", beam skewed {Math.Abs(Below.SkewDeg):0.#}° to the columns (plates square to the columns, bolts along the beam)" : "");
    }
}

/// <summary>A beam between a column below and a column above: two cap plates on one piece of beam.</summary>
public sealed class StackedColumnCase : ConnectionCase
{
    public StackedColumnCase(IConnectionType type, CapPlateCase below, CapPlateCase above) { Type = type; Below = below; Above = above; }

    public override IConnectionType Type { get; }
    public CapPlateCase Below { get; }
    public CapPlateCase Above { get; }

    public override string Title => "Columns below and above " + (Below.IsBeamEnd ? "a beam end" : "a continuous beam");
    public override string Describe()
    {
        var (j, up) = (Below.Joint, Above.Joint.Column);
        string text = $"{MemberText.Of(j.BeamA.Section)} {(Below.IsBeamEnd ? "ending" : "running")} between column {j.Column.Bar} below, {MemberText.Of(j.Column.Section)}, and column {up.Bar} above, {MemberText.Of(up.Section)}.";
        var worst = j.Forces.OrderByDescending(f => f.ColumnCompression).FirstOrDefault();
        return worst is null ? text : text + Environment.NewLine + $"Largest column force: {K(worst.ColumnCompression)} kN compression below, {K(worst.OppositeCompression)} kN above ({worst.CaseName}).";
    }
    public override string Bars => $"{Below.Bars} (below), {Above.Joint.Column.Bar} (above)";
    public override IReadOnlyList<string> CaseNames => Below.CaseNames;
    public override IReadOnlyList<string> Warnings => Below.Warnings;   // the same list for both columns
    public override ForceTable Forces => new(
        "First the column below, then the column above. " + Below.Forces.Note, Below.Forces.Columns,
        Rows(Below, "below").Concat(Rows(Above, "above")).ToList());
    private static IEnumerable<IReadOnlyList<string>> Rows(CapPlateCase c, string where) =>
        c.Forces.Rows.Select(r => (IReadOnlyList<string>)new[] { $"{r[0]}, column {where}" }.Concat(r.Skip(1)).ToList());

    private double? End => Below.IsBeamEnd ? Math.Max(Below.AssumedEnd, Above.AssumedEnd) : null;

    public override IConnectionGeometry StartSizes(NationalAnnex na) => new StackedGeometry(Below.StartPlate(na, End), Above.StartPlate(na, End));
    public override ConnectionDesign Design(NationalAnnex na)
    {
        CapPlateDesign One(CapPlateCase c) => CapPlateDesigner.Design(c.Input.Members, c.Input.Forces, na, beamEndDistance: End, skewDeg: c.Input.SkewDeg);
        var (below, above) = (One(Below), One(Above));
        // The stiffeners serve both columns. Take the heavier ones, then make a plate thicker if it needs that with them.
        var both = new[] { below.Geometry, above.Geometry }.Where(g => g.Stiffeners != null).ToList();
        if (both.Count == 0) return new StackedColumnResult(this, below, above);
        var stiffeners = both.Select(g => g.Stiffeners!).OrderByDescending(s => s.Ts).First();
        double weld = both.Max(g => g.StiffenerWeldThroat);
        CapPlateDesign With(CapPlateCase c, CapPlateDesign d)
        {
            var tries = new[] { d.Geometry.Tp, 12, 15, 20, 25, 30, 35, 40 }.Where(tp => tp >= d.Geometry.Tp).Distinct()
                .Select(tp => CapPlateDesigner.Verify(c.Input.Members, d.Geometry with { Tp = tp, Stiffeners = stiffeners, StiffenerWeldThroat = weld }, c.Input.Forces, na));
            CapPlateDesign? first = null;
            foreach (var t in tries) { first ??= t; if (t.ConnectionPasses) return t; }
            return first!;
        }
        return new StackedColumnResult(this, With(Below, below), With(Above, above));
    }

    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na)
    {
        var g = (StackedGeometry)geometry;
        return new StackedColumnResult(this, CapPlateDesigner.Verify(Below.Input.Members, g.Below, Below.Input.Forces, na),
            CapPlateDesigner.Verify(Above.Input.Members, g.Above, Above.Input.Forces, na));
    }

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (StackedGeometry)geometry;
        return Plate("Plate and bolts below, mm", "below.", g.Below).Concat(Plate("Plate and bolts on top, mm", "above.", g.Above)).Concat(Below.BeamFields(g.Below)).ToList();
    }

    protected override IReadOnlyList<PartSlot> MakeSlots() => Below.PlateSlots("cap", "below.").Concat(Above.PlateSlots("top", "above.")).Concat(Below.BeamSlots()).ToList();

    private static IEnumerable<InputField> Plate(string group, string key, CapPlateGeometry g) => new[]
    {
        FieldOf.Number(group, key + "lp", "Length", g.Lp, 50, 1500, 5), FieldOf.Number(group, key + "bp", "Width", g.Bp, 50, 1000, 5), FieldOf.Number(group, key + "tp", "Thickness", g.Tp, 4, 80),
        FieldOf.Steel(group, key + "steel", "Steel", g.PlateSteel), FieldOf.Number(group, key + "a", "Weld a", g.ColumnWeldThroat, 3, 20), FieldOf.Check(group, key + "contact", "End machined", g.ContactBearing),
        FieldOf.Bolt(group, key + "bolt", "Bolts", g.Bolt), FieldOf.BoltClass(group, key + "boltGrade", "Grade", g.BoltGrade), FieldOf.Text(group, "p along beam"),
        FieldOf.Number(group, key + "p", "p", g.P, 20, 1000, 5), FieldOf.Number(group, key + "g", "g", g.G, 20, 1000, 5), FieldOf.Text(group, "g across"),
    };

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        double N(string key) => (double)v[key];
        var stiffeners = (bool)v["stiff"] ? new BearingStiffenerPair(N("bs"), N("ts"), Below.Snipe) : null;
        CapPlateGeometry Plate(string k, double skew) => new(N(k + "tp"), N(k + "lp"), N(k + "bp"), FieldOf.Steel(v[k + "steel"]),
            BoltSize.Get((string)v[k + "bolt"]), BoltGrade.Parse((string)v[k + "boltGrade"]), N(k + "p"), N(k + "g"), N(k + "a"),
            stiffeners, N("as"), (bool)v[k + "contact"], v.ContainsKey("end") ? N("end") : null, skew);
        return new StackedGeometry(Plate("below.", Below.Input.SkewDeg), Plate("above.", Above.Input.SkewDeg));
    }
}

/// <summary>Both cap plates as one design. It passes if both pass.</summary>
public sealed class StackedColumnResult : ConnectionDesign
{
    private readonly StackedColumnCase _case;
    private readonly CapPlateResult _below, _above;

    public StackedColumnResult(StackedColumnCase c, CapPlateDesign below, CapPlateDesign above)
    {
        _case = c; _below = new(c.Below, below); _above = new(c.Above, above);
        Geometry = new StackedGeometry(below.Geometry, above.Geometry);
        static CheckResult Named(CheckResult r, string where) => r with { Name = where + r.Name.Replace("Detailing: ", "") };
        Detailing = below.Detailing.Select(r => Named(r, "Below: ")).Concat(above.Detailing.Select(r => Named(r, "On top: "))).ToList();
        // The check of the beam itself is the same for both, so it is listed once.
        Governing = below.Outcome.Governing.Select(r => IsMemberCheck(r) ? r : Named(r, "Below: "))
            .Concat(above.Outcome.Governing.Where(r => !IsMemberCheck(r)).Select(r => Named(r, "On top: "))).ToList();
    }

    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry { get; }
    public override NationalAnnex Annex => _below.Annex;
    public override IReadOnlyList<CheckResult> Detailing { get; }
    public override IReadOnlyList<CheckResult> Governing { get; }
    public override bool IsMemberCheck(CheckResult c) => CapPlateDesign.IsMemberCheck(c);
    public override string MemberWarning => _below.MemberWarning;
    public override IReadOnlyList<string> Warnings => _below.Warnings.Concat(_above.Warnings).Distinct().ToList();
    public override string NotChecked => _below.NotChecked;
    public override string Codes => _below.Codes;
    public override IReadOnlyList<string> Limitations => _below.Limitations.Concat(new[] { "The plate under the upper column is called cap plate in the checks (On top)." }).ToList();

    public override IReadOnlyList<(string Name, string Text)> Inputs =>
        _below.BeamText().Concat(_below.ColumnText().Select(t => (t.Name + ", below", t.Text))).Concat(_above.ColumnText().Select(t => (t.Name + ", on top", t.Text)))
            .Concat(_below.StiffenerText()).ToList();

    public override IReadOnlyList<View> Views() => CapPlateViews.Stacked(_below.Design, _above.Design);
    public override View View3D(double yaw = 35, double pitch = 18) => CapPlate3D.Stacked(_below.Design, _above.Design, yaw, pitch);
}
