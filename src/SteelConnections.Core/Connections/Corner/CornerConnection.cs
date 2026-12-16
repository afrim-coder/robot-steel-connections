using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Parts;

namespace SteelConnections.Core.Connections.Corner;

/// <summary>
/// Two beams that meet square over a column. The model does not say which one lies on the column, so this is an assumption:
/// one type for each way. The other beam is bolted to the web of the first.
/// </summary>
public sealed class CornerType : IConnectionType
{
    private readonly int _first;
    /// <param name="first">Which beam lies on the column: 0 the one with the lower bar number, 1 the other.</param>
    public CornerType(int first) => _first = first;

    public string Name => "Corner over a column";

    public ConnectionCase? TryCreate(JointInfo joint, out string reason)
    {
        reason = "";
        var column = joint.Members.Where(m => Math.Abs(m.Dz) > 0.9999).ToList();
        var beams = joint.Members.Where(m => Math.Abs(m.Dz) < 0.01).OrderBy(m => m.Bar).ToList();
        if (column.Count != 1 || beams.Count != 2 || joint.Members.Count != 3) { reason = "expected two beams and one column"; return null; }
        if (column[0].Dz > 0) { reason = "the column is above the beams"; return null; }
        double cos = Math.Abs(beams[0].Dx * beams[1].Dx + beams[0].Dy * beams[1].Dy);
        if (cos > 0.01) { reason = $"the beams meet at {Math.Acos(Math.Min(1, cos)) * 180 / Math.PI:0.#}°. Only square corners are supported"; return null; }
        var (first, second) = (beams[_first], beams[1 - _first]);
        if (second.Section.Shape != SectionShape.ISection) { reason = $"the beam {second.Section.Name} is not an I-section"; return null; }

        var over = BeamOverColumn.TryCreate(new[] { column[0], first }, out reason, framing: second);
        var input = over is null ? null : CapPlateInput.TryCreate(over, out reason);
        if (input is null) return null;
        if (input.SkewDeg != 0) { reason = "the column is turned at an angle to the beams"; return null; }
        try { return new CornerCase(this, new CapPlateCase(this, over!, input), new HeaderPlateCase(this, BeamIntoBeam.AtCorner(first, second))); }
        catch (ArgumentException ex) { reason = ex.Message; return null; }   // steel grade not known
    }
}

/// <summary>Cap plate under the first beam and header plate of the second. Both use the same beam end.</summary>
public sealed record CornerGeometry(CapPlateGeometry Cap, HeaderPlateGeometry Header) : IConnectionGeometry
{
    public string Describe() => $"First beam on the column: {Cap.Describe()}. Second beam: {Header.Describe()}";
}

public sealed class CornerCase : ConnectionCase
{
    private const string Own = "header.";
    public CornerCase(IConnectionType type, CapPlateCase cap, HeaderPlateCase header) { Type = type; Cap = cap; Header = header; }

    public override IConnectionType Type { get; }
    public CapPlateCase Cap { get; }
    public HeaderPlateCase Header { get; }
    internal JointMember First => Cap.Joint.BeamA;
    internal JointMember Second => Header.Joint.Secondary;
    /// <summary>1 if the second beam leaves to the left of the first, seen from above, −1 to the right.</summary>
    internal int Side => First.Dx * Second.Dy - First.Dy * Second.Dx > 0 ? 1 : -1;

    public override string Name => $"Corner: {First.Bar} on column";
    public override string Title => $"Corner: beam {First.Bar} on the column, beam {Second.Bar} bolted to its web";
    public override string Describe() => Cap.Describe() + Environment.NewLine
        + $"Beam {Second.Bar}, {MemberText.Of(Second.Section)}, ends against beam {First.Bar}. Largest shear: {K(Header.EndForces.Max(f => Math.Abs(f.V)))} kN.";
    public override string Bars => $"first beam, on the column {First.Bar}; second beam {Second.Bar}; column {Cap.Joint.Column.Bar}";
    public override IReadOnlyList<string> CaseNames => Cap.CaseNames;
    public override IReadOnlyList<string> Warnings => Cap.Warnings.Concat(Header.Warnings).ToList();
    public override ForceTable Forces => new(
        $"N positive in tension. \"In plane\" is bending or shear of the column along beam {First.Bar}. The column forces include the load of both beams. The header plate is designed for V of beam {Second.Bar}.",
        Cap.Forces.Columns.Take(6).Concat(new[] { $"Beam {First.Bar} M (kNm)", $"Beam {First.Bar} V (kN)", $"Beam {Second.Bar} V (kN)" }).ToList(),
        Cap.Forces.Rows.Zip(Header.EndForces, (row, f) => (IReadOnlyList<string>)row.Append(K(f.V)).ToList()).ToList());

    public override IConnectionGeometry StartSizes(NationalAnnex na) => new CornerGeometry(Cap.StartPlate(na, Cap.AssumedEnd),
        HeaderPlateDesigner.Design(Header.Members, Array.Empty<HeaderPlateForces>(), na, primaryEndDistance: Cap.AssumedEnd).Geometry);
    public override ConnectionDesign Design(NationalAnnex na)
    {
        double end = Cap.AssumedEnd;
        return new CornerResult(this, CapPlateDesigner.Design(Cap.Input.Members, Cap.Input.Forces, na, beamEndDistance: end),
            HeaderPlateDesigner.Design(Header.Members, Header.EndForces, na, primaryEndDistance: end));
    }

    public override ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na)
    {
        var g = (CornerGeometry)geometry;
        return new CornerResult(this, CapPlateDesigner.Verify(Cap.Input.Members, g.Cap, Cap.Input.Forces, na), HeaderPlateDesigner.Verify(Header.Members, g.Header, Header.EndForces, na));
    }

    protected override IReadOnlyList<PartSlot> MakeSlots() => Cap.PlateSlots("cap", "").Concat(Cap.BeamSlots().Where(s => !s.IsMembers)).Concat(Header.HeaderSlots(Own))
        .Append(new PartSlot(PartSlot.Members, "", "Members", "end", Own + "drop")).ToList();

    public override IReadOnlyList<InputField> Fields(IConnectionGeometry geometry)
    {
        var g = (CornerGeometry)geometry;
        return Cap.Fields(g.Cap).Select(f => f with { Group = f.Group.Replace("Bolts (4)", "Cap plate bolts (4)") })
            .Concat(Header.Fields(g.Header).Select(f => f with
            {
                Group = f.Group.Replace("Bolts (2 columns)", "Header plate bolts").Replace("Beam end", "Second beam end"),
                Key = f.Key == "" ? "" : Own + f.Key, EnabledBy = f.EnabledBy is null ? null : Own + f.EnabledBy,
            })).ToList();
    }

    public override IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> v)
    {
        var cap = (CapPlateGeometry)Cap.Geometry(v);
        var header = (HeaderPlateGeometry)Header.Geometry(v.Where(x => x.Key.StartsWith(Own, StringComparison.Ordinal)).ToDictionary(x => x.Key.Substring(Own.Length), x => x.Value));
        return new CornerGeometry(cap, header with { PrimaryEndDistance = cap.BeamEndDistance });
    }
}

/// <summary>Both connections of a corner as one design. It passes if both pass.</summary>
public sealed class CornerResult : ConnectionDesign
{
    private readonly CornerCase _case;
    private readonly CapPlateResult _cap;
    private readonly HeaderPlateResult _header;

    public CornerResult(CornerCase c, CapPlateDesign cap, HeaderPlateDesign header)
    {
        _case = c; _cap = new(c.Cap, cap); _header = new(c.Header, header, cap.Annex);
        Geometry = new CornerGeometry(cap.Geometry, header.Geometry);
        static CheckResult Named(CheckResult r, string where) => r with { Name = where + r.Name.Replace("Detailing: ", "") };
        Detailing = cap.Detailing.Select(r => Named(r, "Cap plate: ")).Concat(header.Detailing.Select(r => Named(r, "Header plate: "))).ToList();
        Governing = cap.Outcome.Governing.Select(r => IsMemberCheck(r) ? r : Named(r, "Cap plate: "))
            .Concat(header.Outcome.Governing.Select(r => Named(r, "Header plate: "))).ToList();
    }

    public override ConnectionCase Case => _case;
    public override IConnectionGeometry Geometry { get; }
    public override NationalAnnex Annex => _cap.Annex;
    public override IReadOnlyList<CheckResult> Detailing { get; }
    public override IReadOnlyList<CheckResult> Governing { get; }
    public override bool IsMemberCheck(CheckResult c) => CapPlateDesign.IsMemberCheck(c);
    public override string MemberWarning => _cap.MemberWarning;

    public override IReadOnlyList<string> Warnings
    {
        get
        {
            var (first, second, cap, head) = (_case.First.Bar, _case.Second.Bar, _cap.Design.Geometry, _header.Design.Geometry);
            var list = new List<string>
            {
                $"Assumption: beam {first} lies on the column and ends there. Beam {second} is bolted to its web. The model does not say which beam goes on the column. The other way is in the list at Connection.",
            };
            if (cap.Stiffeners != null)
                list.Add($"The stiffeners of beam {first} over the column are in the way of the header plate. Make one side differently, or leave them out if the web is strong enough.");
            // Nuts of the cap plate stand on the bottom flange of the first beam, below the lower notch stiffeners of the second
            double beam = _cap.Design.Members.Beam.H, nut = _cap.Design.Members.Beam.Tf + 1.1 * cap.Bolt.D;
            double under = beam - head.SecondaryTopDrop - _header.Design.Members.Secondary.H + head.NotchBottom;
            if (head.HasNotchStiffeners && head.NotchBottom > 0 && head.NotchStiffenerOutstand + _header.Design.Members.Secondary.Tw / 2 > cap.P / 2 - cap.Bolt.Dm / 2 && under - nut < 30)
                list.Add(under < nut
                    ? $"The notch stiffeners of beam {second} hit the bolts of the cap plate ({nut - under:0} mm)."
                    : $"There is only {under - nut:0} mm between the cap plate bolts and the notch stiffeners of beam {second}. Bolt beam {first} to the column before beam {second} is placed.");
            return list;
        }
    }

    public override string NotChecked => "Not checked: lateral buckling of the beams, buckling of the notched beam and of the column.";
    public override string Codes => "EN 1993-1-8, EN 1993-1-1, EN 1993-1-5, SCI P358";
    public override IReadOnlyList<string> Limitations => _cap.Limitations.Concat(_header.Limitations.Where(l => !l.StartsWith("Twisting", StringComparison.Ordinal))).Concat(new[]
    {
        $"The load of beam {_case.Second.Bar} acts {_header.Design.Members.Primary.Tw / 2 + _header.Design.Geometry.Tp:0} mm beside the column centre. The moment this gives is not added to the column moment from Robot.",
        "The web of the first beam carries the header plate and the column force at the same place. They are checked one by one, not together.",
    }).Distinct().ToList();

    public override IReadOnlyList<(string Name, string Text)> Inputs =>
        _cap.Inputs.Select(t => (t.Name == "Beam" ? "First beam, on the column" : t.Name == "Bolts" ? "Cap plate bolts" : t.Name, t.Text))
            .Concat(_header.Inputs.Where(t => !t.Name.StartsWith("Beam that runs on", StringComparison.Ordinal))
                .Select(t => (t.Name.StartsWith("Beam that ends", StringComparison.Ordinal) ? "Second beam" : t.Name == "Bolts" ? "Header plate bolts" : t.Name == "Weld" ? "Header plate weld" : t.Name, t.Text))).ToList();

    public override IReadOnlyList<View> Views() => CornerViews.All(_cap.Design, _header.Design, _case.Side);
    public override View View3D(double yaw = 35, double pitch = 18) => CornerViews.Create3D(_cap.Design, _header.Design, _case.Side, yaw, pitch);
}
