using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.FlangePlate;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Dimensioned views of a moment connection with flange plates, to scale in mm. Same axes as HeaderPlateViews:
/// x from the web face of the beam that runs on, z up from the top of the beams.
/// </summary>
internal static class FlangePlateViews
{
    private sealed record Bad(bool Plate, bool Bolts, bool Flange);
    private static Bad Failing(FlangePlateResult r)
    {
        var names = FailedParts.Fit(r.Detailing).Concat(FailedParts.Strength(r.Governing)).Where(c => !c.Passes).Select(c => c.Name).ToList();
        bool Any(params string[] starts) => names.Any(n => starts.Any(s => n.StartsWith(s, StringComparison.Ordinal)));
        return new(Any("Flange plate", "Bearing on the flange plate", "Detailing: plate"), Any("Flange bolts", "Detailing: pitch", "Detailing: gauge", "Detailing: nuts", "Detailing: first"),
            Any("Secondary flange", "Bearing on the secondary", "Detailing: flange", "Beam bending"));
    }

    /// <summary>Web centre line of the beam that runs on, both plate ends, and how far to draw the beams.</summary>
    private static (double Mid, double Start, double End, double Far) Along(FlangePlateResult r, bool both)
    {
        var (g, p) = (r.Design.Geometry, r.Design.Members.Primary);
        double mid = -p.Tw / 2;
        return (mid, both ? mid - g.Lf / 2 : mid - p.B / 2, mid + g.Lf / 2, mid + g.Lf / 2 + 50);
    }
    private static IEnumerable<double> Rows(FlangePlateGeometry g, double mid, bool both) =>
        Enumerable.Range(0, g.RowsPerSide).SelectMany(i => both ? new[] { g.C + i * g.Pitch, -g.C - i * g.Pitch } : new[] { g.C + i * g.Pitch }).Select(x => mid + x);

    public static IReadOnlyList<View> All(FlangePlateResult r, bool both) => new[] { Elevation(r, both), Plan(r, both), HeaderPlateViews.Front(r.HeaderDesign) };

    private static View Elevation(FlangePlateResult r, bool both)
    {
        var (g, s, bad) = (r.Design.Geometry, r.Design.Members.Secondary, Failing(r));
        var (mid, start, end, far) = Along(r, both);
        var v = new ViewBuilder();
        double t = v.Text, d = g.Bolt.D, w = g.Bolt.Dm / 2;
        HeaderPlateViews.ElevationOn(v, r.HeaderDesign, g.Tf + 0.8 * d + 6, far, both);
        v.Part = "plate:flange";
        foreach (var (z0, z1) in new[] { (0.0, g.Tf), (-s.H - g.Tf, -s.H) }) v.Rect(start, z0, end, z1, bad.Plate ? Tone.Fail : Tone.Plate, bad.Plate ? Stroke.Fail : Stroke.Solid);
        v.Part = "bolts:flange";
        var (tone, ink) = (bad.Bolts ? Tone.Fail : Tone.Bolt, bad.Bolts ? Stroke.Fail : Stroke.Solid);
        foreach (double x in Rows(g, mid, both))
            foreach (int k in new[] { 1, -1 })   // top plate, bottom plate: heads outside, nuts inside
            {
                double Z(double z) => k > 0 ? z : -s.H - z;
                v.Rect(x - w, Z(g.Tf), x + w, Z(g.Tf + 0.65 * d), tone, ink);
                v.Rect(x - w, Z(-s.Tf), x + w, Z(-s.Tf - 0.8 * d), tone, ink);
                v.Rect(x - d / 2, Z(-s.Tf - 0.8 * d), x + d / 2, Z(-s.Tf - 1.1 * d), tone, ink);
            }
        double top = g.Tf + 0.65 * d, y = top + 1.5 * t, last = end - g.EndDistance;
        v.Part = "bolts:flange";
        v.DimH(mid, mid + g.C, y, top, $"{g.C:0.#}");
        if (g.RowsPerSide > 1) v.DimH(mid + g.C, last, y, top, g.RowsPerSide > 2 ? $"{g.RowsPerSide - 1}×{g.Pitch:0.#}" : $"{g.Pitch:0.#}");
        double tx = far + 3.5 * t;
        v.Leader(last + w, g.Tf + 0.3 * d, tx, top + 3.4 * t, $"{g.BoltsPerSide} × {g.Bolt} per plate" + (both ? " and beam" : ""), bad.Bolts);
        v.Part = "plate:flange";
        v.Leader(end - 5, g.Tf / 2, tx, top + 1.6 * t, $"plates {g.Bf:0.#}×{g.Tf:0.#}", bad.Plate);
        if (!both) v.Leader(start + 8, g.Tf / 2, start - 20, top + 3.4 * t, "not designed", true);
        v.Part = null;
        return v.Build("Side view");
    }

    private static View Plan(FlangePlateResult r, bool both)
    {
        var (g, p, s, bad) = (r.Design.Geometry, r.Design.Members.Primary, r.Design.Members.Secondary, Failing(r));
        var (mid, start, end, far) = Along(r, both);
        var v = new ViewBuilder();
        double t = v.Text, half = Math.Max(g.Bf, s.B) / 2 + 25, notch = g.Header.Tp + g.Header.NotchLength, last = end - g.EndDistance;
        double Other(double x) => 2 * mid - x;
        v.Rect(mid - p.B / 2, -half, mid + p.B / 2, half, Tone.Column);
        v.Rect(notch, -s.B / 2, far, s.B / 2, Tone.Beam, bad.Flange ? Stroke.Fail : Stroke.Solid);
        if (both) v.Rect(Other(far), -s.B / 2, Other(notch), s.B / 2, Tone.Beam, bad.Flange ? Stroke.Fail : Stroke.Solid);
        v.Part = "plate:flange";
        v.Rect(start, -g.Bf / 2, end, g.Bf / 2, bad.Plate ? Tone.Fail : Tone.Plate, bad.Plate ? Stroke.Fail : Stroke.Solid);
        v.Line(notch, -g.Bf / 2, notch, g.Bf / 2, Stroke.Hidden);
        if (both) v.Line(Other(notch), -g.Bf / 2, Other(notch), g.Bf / 2, Stroke.Hidden);
        foreach (int k in new[] { -1, 1 })
        {
            v.Part = null;
            v.Line(mid + k * p.B / 2, -g.Bf / 2, mid + k * p.B / 2, g.Bf / 2, Stroke.Hidden);
            v.Line(mid + k * p.Tw / 2, -half, mid + k * p.Tw / 2, half, Stroke.Hidden);
            v.Line(g.Header.Tp, k * s.Tw / 2, far, k * s.Tw / 2, Stroke.Hidden);
            if (both) v.Line(Other(g.Header.Tp), k * s.Tw / 2, Other(far), k * s.Tw / 2, Stroke.Hidden);
            v.Part = "bolts:flange";
            foreach (double x in Rows(g, mid, both))
            {
                double y = k * g.Gauge / 2, d = g.Bolt.D0;
                v.Add(new Circle(new Pt(x, y), d / 2, Tone.None, bad.Bolts ? Stroke.Fail : Stroke.Solid));
                v.Add(new Circle(new Pt(x, y), g.Bolt.D / 2, bad.Bolts ? Tone.Fail : Tone.Bolt, bad.Bolts ? Stroke.Fail : Stroke.Solid));
                v.Line(x - d, y, x + d, y, Stroke.Centre);
                v.Line(x, y - d, x, y + d, Stroke.Centre);
            }
        }
        double left = both ? Other(far) : mid - p.B / 2;
        v.Part = "bolts:flange";
        v.DimH(mid, mid + g.C, -half - 2 * t, -half, $"{g.C:0.#}");
        if (g.RowsPerSide > 1) v.DimH(mid + g.C, last, -half - 2 * t, -half, g.RowsPerSide > 2 ? $"{g.RowsPerSide - 1}×{g.Pitch:0.#}" : $"{g.Pitch:0.#}");
        v.Part = "plate:flange";
        v.DimH(last, end, -half - 2 * t, -half, $"{g.EndDistance:0.#}");
        if (both) v.DimH(start, end, -half - 4.5 * t, -half, $"{g.Lf:0.#}");
        v.Part = "bolts:flange";
        v.DimV(-g.Gauge / 2, g.Gauge / 2, left - 1.5 * t, left, $"g = {g.Gauge:0.#}");
        v.Part = "plate:flange";
        v.DimV(-g.Bf / 2, g.Bf / 2, left - 4 * t, left, $"{g.Bf:0.#}");
        double tx = far + 1.5 * t;
        v.Part = null;
        v.Leader(mid + p.B / 2 - 8, half - 10, tx, half - 10, p.Name);
        v.Part = "bolts:flange";
        v.Leader(last, g.Gauge / 2, tx, g.Gauge / 2, $"{g.BoltsPerSide} × {g.Bolt} {g.BoltGrade}", bad.Bolts);
        v.Part = "plate:flange";
        v.Leader(end - 5, 0, tx, 0, $"t = {g.Tf:0.#} {g.PlateSteel}", bad.Plate);
        v.Part = null;
        v.Leader(far - 10, -s.B / 2 + 8, tx, -s.B / 2 + 8, s.Name, bad.Flange);
        return v.Build("From above: top plate");
    }

    /// <summary>The beam that runs on is cut in front of the header plate, or it would hide it.</summary>
    internal static View Create3D(FlangePlateResult r, bool both, double yaw, double pitch)
    {
        var (g, p, s, bad) = (r.Design.Geometry, r.Design.Members.Primary, r.Design.Members.Secondary, Failing(r));
        var (mid, start, end, far) = Along(r, both);
        var header = r.HeaderDesign;
        var scene = new Scene3D(yaw, pitch);
        double front = -s.B / 2 - 30, back = s.B / 2 + 60;
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, -p.Tf, 0, Tone.Column);
        scene.Box(mid - p.B / 2, mid + p.B / 2, front, back, -p.H, -p.H + p.Tf, Tone.Column);
        scene.Box(-p.Tw, 0, front, back, -p.H + p.Tf, -p.Tf, Tone.Column);
        HeaderPlateViews.EndingBeam(scene, header, far);
        if (both)
        {
            scene.Frame = (180, -p.Tw, 0, 0);
            HeaderPlateViews.EndingBeam(scene, header, far);
            scene.Frame = default;
        }
        var (plate, bolt) = (bad.Plate ? Tone.Fail : Tone.Plate, bad.Bolts ? Tone.Fail : Tone.Bolt);
        double d = g.Bolt.D, w = g.Bolt.Dm / 2, up = scene.EyeZ > 0 ? 1 : -1;
        scene.Part = "plate:flange";
        scene.Bias = 12 * up;
        scene.Box(start, end, -g.Bf / 2, g.Bf / 2, 0, g.Tf, plate);
        scene.Bias = -12 * up;
        scene.Box(start, end, -g.Bf / 2, g.Bf / 2, -s.H - g.Tf, -s.H, plate);
        scene.Part = "bolts:flange";
        foreach (double x in Rows(g, mid, both))
            foreach (int k in new[] { -1, 1 })
            {
                double y = k * g.Gauge / 2;
                scene.Bias = 20 * up;
                scene.Prism(x, y, w, 6, g.Tf, g.Tf + 0.65 * d, bolt);
                scene.Bias = -20 * up;
                scene.Prism(x, y, w, 6, -s.H - g.Tf - 0.65 * d, -s.H - g.Tf, bolt);
                scene.Bias = -2 * up;
                scene.Prism(x, y, w, 6, -s.Tf - 0.8 * d, -s.Tf, bolt);
                scene.Bias = 2 * up;
                scene.Prism(x, y, w, 6, -s.H + s.Tf, -s.H + s.Tf + 0.8 * d, bolt);
            }
        scene.Bias = 0;
        return scene.Build();
    }
}
