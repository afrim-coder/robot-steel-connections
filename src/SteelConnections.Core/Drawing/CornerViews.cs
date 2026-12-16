using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Connections.HeaderPlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Views of a corner over a column: the first beam lies on the cap plate, the second is bolted to its web.
/// Axes as in the cap plate views: x along the first beam, from the column centre into the beam.
/// </summary>
internal static class CornerViews
{
    /// <param name="side">1 if the second beam leaves to the left of the first (+y), −1 to the right.</param>
    public static IReadOnlyList<View> All(CapPlateDesign cap, HeaderPlateDesign head, int side) =>
        new[] { SecondBeam(cap, head), FirstBeam(cap, head), HeaderPlateViews.Front(head) with { Title = "Header plate, seen from the first beam" }, Plan(cap, head, side) };

    /// <summary>Along the second beam: the first beam is cut, with the column below it.</summary>
    private static View SecondBeam(CapPlateDesign cap, HeaderPlateDesign head)
    {
        var v = new ViewBuilder { Shift = (-cap.Members.Beam.Tw / 2, head.Geometry.SecondaryTopDrop - cap.Members.Beam.H) };
        CapPlateViews.ColumnSection(v, cap, dimensions: false);
        v.Shift = (0, 0);
        HeaderPlateViews.ElevationOn(v, head, cap.Geometry.Tp + CapPlateViews.ColumnShown);
        return v.Build("Side view of the second beam");
    }

    private static View FirstBeam(CapPlateDesign cap, HeaderPlateDesign head)
    {
        var (g, bad) = (head.Geometry, FailedParts.Fit(head.Detailing).Concat(FailedParts.Strength(head.Outcome.Governing)).Any(c => !c.Passes));
        var v = new ViewBuilder();
        CapPlateViews.BeamSide(v, cap, CapPlateViews.Half(cap), CapPlateParts.Failing(cap), 0);
        CapPlateViews.ColumnSide(v, cap, CapPlateViews.Half(cap));
        double top = cap.Members.Beam.H - g.SecondaryTopDrop - g.PlateTopFromBeamTop, half = CapPlateViews.Half(cap);
        v.Part = "plate:header";
        v.Rect(-g.Bp / 2, top - g.Hp, g.Bp / 2, top, bad ? Tone.Fail : Tone.Plate, bad ? Stroke.Fail : Stroke.Solid);
        v.Part = "bolts:header";
        for (int i = 0; i < g.Rows; i++)
            foreach (int k in new[] { -1, 1 }) v.Add(new Circle(new Pt(k * g.P3 / 2, top - g.E1 - i * g.P1), g.Bolt.D / 2, Tone.Bolt, Stroke.Solid));
        v.Part = "plate:header";
        v.Leader(g.Bp / 2 - 4, top - 8, half + 1.5 * v.Text, top - 8, "header plate", bad);
        return v.Build("Side view of the first beam");
    }

    private static View Plan(CapPlateDesign cap, HeaderPlateDesign head, int side)
    {
        var v = new ViewBuilder();
        CapPlateViews.PlanOn(v, cap);
        var (g, s) = (head.Geometry, head.Members.Secondary);
        double face = cap.Members.Beam.Tw / 2, end = face + g.Tp, far = cap.Geometry.Bp / 2 + 90;
        v.Part = "plate:header";
        v.Rect(-g.Bp / 2, side * face, g.Bp / 2, side * end, Tone.Plate);
        v.Part = null;
        double flange = side * (end + g.NotchLength);
        foreach (int k in new[] { -1, 1 })
        {
            v.Line(k * s.B / 2, flange, k * s.B / 2, side * far, Stroke.Solid);
            v.Line(k * s.Tw / 2, side * end, k * s.Tw / 2, side * far, Stroke.Hidden);
        }
        v.Line(-s.B / 2, flange, s.B / 2, flange, Stroke.Solid);
        v.Leader(s.B / 2 - 5, side * (far - 12), cap.Geometry.Lp / 2 + 25 + 1.5 * v.Text, side * (far - 12), "second beam");
        return v.Build("Plan of the cap plate");
    }

    public static View Create3D(CapPlateDesign cap, HeaderPlateDesign head, int side, double yaw, double pitch)
    {
        // Start on the side of the second beam, or the first one hides its plate
        var s = new Scene3D(yaw + (side > 0 ? 110 : 0), pitch);
        CapPlate3D.Beam(s, cap, CapPlateViews.Half(cap) + 60, CapPlateParts.Failing(cap));
        CapPlate3D.Column(s, cap);
        s.Frame = (side * 90, 0, side * cap.Members.Beam.Tw / 2, cap.Members.Beam.H - head.Geometry.SecondaryTopDrop);
        HeaderPlateViews.EndingBeam(s, head);
        return s.Build();
    }
}
