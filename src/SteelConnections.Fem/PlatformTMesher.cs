using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.PlatformT;

namespace SteelConnections.Fem;

/// <summary>
/// Solid model of a Platform T, built from box-shaped elements.
///
/// Axes (mm): x along the beam that ends here, away from the other beam; y along the beam that runs on; z up.
/// x = 0 is the face between the end plate and the flange of the T, z = 0 the top of the beam that ends here.
/// All parts have their real size, except that root radii and weld fillets are left out.
///
///   beam that runs on, stem and flange of the T    one body
///   end plate, beam that ends here                 one body
///   bolts                                          as in <see cref="CapPlateMesher"/>, but they start against the hole edges
///                                                  that the shear presses on, so the beam does not drop first
///   contact                                        compression-only gap elements between the two plates at x = 0, and where a
///                                                  plate stands against the flanges of a beam without being welded to them
///
/// Cut ends: "SUPPORT" (both ends of the beam that runs on, held) and "BEAM_POS" (x = L), where the bar forces act.
/// </summary>
public static class PlatformTMesher
{
    /// <param name="Length">Beam that ends here, from the bolted face to the cut.</param>
    /// <param name="HalfLength">Beam that runs on, from the middle of the connection to each cut.</param>
    /// <param name="PlateLayers">Elements through the end plate and the flange of the T.</param>
    public sealed record Options(double ElementSize = 10, double? Length = null, double? HalfLength = null, int PlateLayers = 3);

    private enum Body { Support, Beam, Bolt, LooseTee, LooseBeam }

    /// <param name="up">The beam that ends here is lifted instead of pressed down.</param>
    /// <param name="on">Number of the beam that runs on.</param>
    /// <param name="end">Number of the beam that ends here.</param>
    public static PlatformTModel Build(PlatformTMembers mem, PlatformTGeometry t, bool up = false, Options? opt = null, int on = 1, int end = 2)
    {
        opt ??= new Options();
        var (pri, sec, g) = (mem.Primary, mem.Secondary, t.EndPlate);
        double h = opt.ElementSize, length = opt.Length ?? g.Tp + Math.Max(2 * sec.H, g.NotchLength + 1.5 * sec.H), half = opt.HalfLength ?? Math.Max(2 * pri.H, Math.Max(g.Bp, t.TB) / 2 + pri.H);
        double shank = Math.Sqrt(g.Bolt.As) / 2, head = g.Bolt.Dm / 2 * Math.Sqrt(Math.PI) / 2;   // squares with the same area

        // Beam that runs on. under and above: the inner faces of its flanges
        double web = -t.TFlange - t.StemLength, middle = web - pri.Tw / 2, tip = middle + pri.B / 2, far = middle - pri.B / 2;
        double top1 = g.SecondaryTopDrop, under = top1 - pri.Tf, low1 = top1 - pri.H, above = low1 + pri.Tf;
        double upper2 = -sec.Tf, lower2 = -sec.H + sec.Tf;
        var plate = (Low: -g.PlateTopFromBeamTop - g.Hp, High: -g.PlateTopFromBeamTop);
        var tee = (Low: plate.High - t.TTopFromPlateTop - t.TH, High: plate.High - t.TTopFromPlateTop);
        double stemTop = top1 - t.StemTopInPrimary(pri), stemLow = stemTop - t.StemH, cope = t.StemWeldedToFlanges ? t.StemCope : 0;
        double ts = t.StemThickness / 2, tw2 = sec.Tw / 2, notchEnd = g.Tp + g.NotchLength;
        var rows = Enumerable.Range(0, g.Rows).Select(i => plate.High - g.E1 - i * g.P1).ToArray();
        double column = g.P3 / 2;

        bool tall = tee.High > under + 1e-3 || tee.Low < above - 1e-3;   // the T flange reaches the flanges of the other beam
        if (tip > -t.TFlange + 1e-3 && tall)
            throw new InvalidOperationException("The flange of the T runs into the flanges of the beam that runs on, so FEM can't run. Fix the spacing checks that fail first.");
        if (column - head < Math.Max(ts, tw2) + 0.5 || column + head > Math.Min(g.Bp, t.TB) / 2 || (g.Rows > 1 && g.P1 < 2 * head + 2)
            || rows[0] + head > Math.Min(plate.High, tee.High) || rows[g.Rows - 1] - head < Math.Max(plate.Low, tee.Low))
            throw new InvalidOperationException("The bolts don't fit, so FEM can't run. Fix the spacing checks that fail first.");

        static double[] Both(params double[] v) => v.SelectMany(a => new[] { -a, a }).ToArray();
        static double[] Split(double a, double b, int n) => Enumerable.Range(0, n + 1).Select(i => a + (b - a) * i / n).ToArray();
        // Bolt lines move to a part edge when they are almost on it: no sliver elements.
        static double[] Snapped(double[] parts, IEnumerable<double> bolts) => parts.Concat(bolts.Where(b => parts.All(p => Math.Abs(p - b) > 1.5))).ToArray();
        double[] Around(double c) => new[] { c - head, c - shank, c + shank, c + head };
        int layers = Math.Max(2, opt.PlateLayers);
        double near = Math.Min(half, Math.Max(Math.Max(g.Bp, t.TB), sec.B) / 2 + 2 * h), nearX = Math.Min(length, g.Tp + Math.Max(5 * h, g.NotchLength + 2 * h));

        var xs = CapPlateMesher.Grid(far, length, new[] { middle - pri.Tw / 2, middle, web, web + cope, tip, notchEnd, nearX }
            .Concat(Split(-t.TFlange, 0, layers)).Concat(Split(0, g.Tp, layers)), x => x > nearX ? 2.5 * h : h);
        var ys = CapPlateMesher.Grid(-half, half, Snapped(Both(g.Bp / 2, t.TB / 2, sec.B / 2, tw2, ts, near), Around(column).Concat(Around(-column))), y => Math.Abs(y) > near ? 2.5 * h : h);
        var zs = CapPlateMesher.Grid(Math.Min(low1, Math.Min(-sec.H, plate.Low)), Math.Max(top1, Math.Max(0, plate.High)),
            Snapped(Split(under, top1, 2).Concat(Split(low1, above, 2)).Concat(new[] { 0, upper2, lower2, -sec.H, plate.Low, plate.High, tee.Low, tee.High, stemTop, stemLow, under - cope, above + cope,
                g.NotchTop > 0 ? -g.NotchTop : 0, g.NotchBottom > 0 ? -sec.H + g.NotchBottom : 0 }).ToArray(), rows.SelectMany(Around)), _ => h);

        var m = new FeMesh();
        int BoltAt(double y, double z, double size)
        {
            int row = Array.FindIndex(rows, r => Math.Abs(z - r) < size);
            return row < 0 || Math.Abs(Math.Abs(y) - column) >= size ? 0 : 1 + 2 * row + (y > 0 ? 1 : 0);
        }
        static bool In(double v, double a, double b) => v > a && v < b;

        (string Set, Body Body)? What(double x, double y, double z)
        {
            if (In(x, -t.TFlange, g.Tp) && BoltAt(y, z, shank) is > 0 and int bolt) return ("BOLT" + bolt, Body.Bolt);
            if (In(x, 0, g.Tp)) return In(z, plate.Low, plate.High) && Math.Abs(y) < g.Bp / 2 ? ("ENDPLATE", Body.Beam) : null;
            if (In(x, -t.TFlange, 0) && In(z, tee.Low, tee.High) && Math.Abs(y) < t.TB / 2) return ("TPLATE", Body.Support);
            if (x > g.Tp)
            {
                if (z > 0 || z < -sec.H || (x < notchEnd && (z > -g.NotchTop || z < -sec.H + g.NotchBottom))) return null;
                if (z > upper2) return Math.Abs(y) < sec.B / 2 ? ("TFLANGE", Body.Beam) : null;
                if (z < lower2) return Math.Abs(y) < sec.B / 2 ? ("BFLANGE", Body.Beam) : null;
                return Math.Abs(y) < tw2 ? ("WEB", Body.Beam) : null;
            }
            if (In(x, far, tip) && In(z, under, top1)) return ("MAINTOP", Body.Support);
            if (In(x, far, tip) && In(z, low1, above)) return ("MAINLOW", Body.Support);
            if (In(x, middle - pri.Tw / 2, web) && In(z, above, under)) return ("MAINWEB", Body.Support);
            if (!In(x, web, -t.TFlange) || Math.Abs(y) > ts || !In(z, stemLow, stemTop)) return null;
            if (t.StemWeldedToFlanges && (x - web + Math.Min(stemTop - z, z - stemLow) < cope || (x > tip && !In(z, tee.Low, tee.High)))) return null;
            return ("STEM", Body.Support);
        }

        const double eps = 1e-2;
        // A plate that stands against a flange without a weld has nodes of its own there. The web or stem beside it stays welded.
        Body At(string set, Body body, double x, double y, double z)
        {
            if (set == "TPLATE" && !t.TFlangeWeldedToPrimaryFlanges && tall && tip > -t.TFlange - eps && Math.Abs(x + t.TFlange) < eps
                && (z > under - eps || z < above + eps) && !(Math.Abs(y) < ts + eps && (Math.Abs(z - under) < eps || Math.Abs(z - above) < eps))) return Body.LooseTee;
            if (set is "TFLANGE" or "BFLANGE" && !t.EndPlateWeldedToSecondaryFlanges && Math.Abs(x - g.Tp) < eps
                && !(Math.Abs(y) < tw2 + eps && (Math.Abs(z - upper2) < eps || Math.Abs(z - lower2) < eps))) return Body.LooseBeam;
            return body;
        }

        for (int i = 0; i + 1 < xs.Count; i++)
            for (int j = 0; j + 1 < ys.Count; j++)
                for (int k = 0; k + 1 < zs.Count; k++)
                {
                    if (What((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2) is not { } cell) continue;
                    int N(int a, int b, int c) => m.Node(new Vec3(xs[a], ys[b], zs[c]), (int)At(cell.Set, cell.Body, xs[a], ys[b], zs[c]));
                    m.Add(ElementKind.Solid8, cell.Set, N(i, j, k), N(i + 1, j, k), N(i + 1, j + 1, k), N(i, j + 1, k), N(i, j, k + 1), N(i + 1, j, k + 1), N(i + 1, j + 1, k + 1), N(i, j + 1, k + 1));
                }
        Heads(g.Tp, g.Tp + 0.8 * g.Bolt.D);
        Heads(-t.TFlange - 0.65 * g.Bolt.D, -t.TFlange);

        void Heads(double x0, double x1)
        {
            for (int j = 0; j + 1 < ys.Count; j++)
                for (int k = 0; k + 1 < zs.Count; k++)
                {
                    if (BoltAt((ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2, head) == 0) continue;
                    int N(double x, int b, int c) => m.Node(new Vec3(x, ys[b], zs[c]), (int)Body.Bolt);
                    m.Add(ElementKind.Solid8, "HEADS", N(x0, j, k), N(x1, j, k), N(x1, j + 1, k), N(x0, j + 1, k), N(x0, j, k + 1), N(x1, j, k + 1), N(x1, j + 1, k + 1), N(x0, j + 1, k + 1));
                }
        }

        // Contact: plate on plate, and plates against flanges that they are not welded to
        var along = new Vec3(1, 0, 0);
        m.Gaps["CONTACT"] = (along, 0);
        int last = m.NodeCount;
        for (int n = 1; n <= last; n++)
        {
            var p = m.Nodes[n];
            if (Math.Abs(p.X) < eps && m.FindNode(p, (int)Body.Support) == n && m.FindNode(p, (int)Body.Beam) is { } other) m.Add(ElementKind.Gap, "CONTACT", n, other);
            if (m.FindNode(p, (int)Body.LooseTee) == n && m.FindNode(p, (int)Body.Support) is { } flange) m.Add(ElementKind.Gap, "AGAINST", flange, n);
            if (m.FindNode(p, (int)Body.LooseBeam) == n && m.FindNode(p, (int)Body.Beam) is { } face) m.Add(ElementKind.Gap, "AGAINST", face, n);
        }
        if (m.InSet("AGAINST").Any()) m.Gaps["AGAINST"] = (along, 0);

        double clearance = (g.Bolt.D0 - g.Bolt.D) / 2;
        m.Gaps["SEATS"] = (along, 0);
        for (int n = 1; n <= last; n++)
        {
            var p = m.Nodes[n];
            if (m.FindNode(p, (int)Body.Bolt) != n) continue;
            bool front = Math.Abs(p.X - g.Tp) < eps, back = Math.Abs(p.X + t.TFlange) < eps;
            if ((front || back) && m.FindNode(p, (int)(front ? Body.Beam : Body.Support)) is { } seat)
            {
                m.Add(ElementKind.Gap, "SEATS", front ? seat : n, front ? n : seat);
                m.Add(ElementKind.Spring, "LOOSE", n, seat);   // very soft: keeps a loose bolt in place until it touches
            }
            // Hole edge, in four directions. Not at x = 0, where both plates would push the same node.
            if (p.X > g.Tp - eps || p.X < -t.TFlange + eps || Math.Abs(p.X) < eps) continue;
            bool inPlate = p.X > 0;
            if (m.FindNode(p, (int)(inPlate ? Body.Beam : Body.Support)) is not { } edge) continue;
            double dy = p.Y - Math.Sign(p.Y) * column, dz = p.Z - rows.OrderBy(r => Math.Abs(p.Z - r)).First();
            void Hole(double d, string set, Vec3 direction, double gap)
            {
                if (Math.Abs(Math.Abs(d) - shank) > 1.5) return;   // the line may have moved to a part edge
                m.Gaps[set] = (direction, gap);
                m.Add(ElementKind.Gap, set, n, edge);
            }
            Hole(dy, dy > 0 ? "HOLEYP" : "HOLEYN", new Vec3(0, dy > 0 ? 1 : -1, 0), clearance);
            // The plate presses on the bolt on one side, the bolt on the T on the other side. There all the play is gone.
            bool pressed = (dz > 0 == inPlate) != up;
            Hole(dz, "HOLEZ" + (dz > 0 ? "P" : "N") + (pressed ? "0" : "2"), new Vec3(0, 0, dz > 0 ? 1 : -1), pressed ? 0 : 2 * clearance);
        }

        var parts = new[]
        {
            new FemPart("ENDPLATE", "End plate", "", g.PlateSteel, g.Tp, 0xFAD68C), new FemPart("TPLATE", "T flange", "", t.TSteel, t.TFlange, 0xF5C06A), new FemPart("STEM", "T stem", "", t.TSteel, t.StemThickness, 0x96C8A0),
            new FemPart("TFLANGE", $"Top flange of beam {end}", "", mem.SecondarySteel, sec.Tf), new FemPart("WEB", $"Web of beam {end}", "", mem.SecondarySteel, sec.Tf), new FemPart("BFLANGE", $"Bottom flange of beam {end}", "", mem.SecondarySteel, sec.Tf),
            new FemPart("MAINTOP", $"Top flange of beam {on}", "", mem.PrimarySteel, pri.Tf, 0xBEC8BE), new FemPart("MAINWEB", $"Web of beam {on}", "", mem.PrimarySteel, pri.Tf, 0xBEC8BE), new FemPart("MAINLOW", $"Bottom flange of beam {on}", "", mem.PrimarySteel, pri.Tf, 0xBEC8BE),
        };
        foreach (var part in parts) m.Materials[part.Set] = part.Set + "STEEL";
        var bolts = rows.SelectMany((z, r) => new[] { ($"BOLT{1 + 2 * r}", -column, z), ($"BOLT{2 + 2 * r}", column, z) }).ToList();
        foreach (string set in bolts.Select(b => b.Item1).Append("HEADS")) m.Materials[set] = "BOLTSTEEL";

        void End(string name, Vec3 centre, Func<Vec3, bool> select) => m.Ends[name] = new CutEnd(name, centre, Enumerable.Range(1, m.NodeCount).Where(i => select(m.Nodes[i])).ToList());
        End("SUPPORT", new Vec3(middle, 0, (top1 + low1) / 2), p => Math.Abs(Math.Abs(p.Y) - half) < eps);
        End("BEAM_POS", new Vec3(length, 0, -sec.H / 2), p => Math.Abs(p.X - length) < eps);
        return new PlatformTModel(m, bolts, parts, t, length, half, on, end);
    }
}

/// <summary>A Platform T divided into elements. Bolt places: y sideways, z from the top of the beam that ends here.</summary>
public sealed record PlatformTModel(FeMesh Mesh, IReadOnlyList<(string Set, double X, double Y)> Bolts, IReadOnlyList<FemPart> Steel, PlatformTGeometry Geometry,
    double Length, double HalfLength, int On, int End) : FemModel(Mesh, Bolts)
{
    public override int BoltAxis => 0;
    public override string Held => "SUPPORT";
    public override double HalfSize => Length;
    private IReadOnlyList<FemPart>? _parts;
    public override IReadOnlyList<FemPart> Parts => _parts ??= Steel.Select(p => p with { Size = Box(Mesh, p.Set) }).ToList();

    public override string BoltName(FemBolt b)
    {
        var g = Geometry.EndPlate;
        int row = (int)Math.Round((-g.PlateTopFromBeamTop - g.E1 - b.Y) / Math.Max(1, g.P1));
        return $"Bolt {(g.Rows == 1 ? "" : row == 0 ? "top " : row == g.Rows - 1 ? "bottom " : $"row {row + 1} ")}{(b.X < 0 ? "left" : "right")}";
    }
    public override (string X, string Y) ShearNames => ("sideways", "up and down");
    public override (string Name, string Model, string Robot) Balance => ($"Load on beam {On}", "in the model", "from Robot");
    public override string SlipNote => "";   // the bolts touch the hole edges from the start

    public override IEnumerable<(string Name, string Text)> About(FemResult r)
    {
        var t = Geometry;
        yield return ("Element size", $"About {r.ElementSize:0.#} mm at the connection, up to {2.5 * r.ElementSize:0.#} mm along the beams further away. {r.PlateLayers} layers through the end plate and the T flange.");
        yield return ("Plate on plate", $"{Mesh.InSet("CONTACT").Count()} contact points that press but do not pull, without friction");
        yield return ("Bolts", $"Not tightened. Head and nut press on the steel and can slide. The shanks start against the hole edges that the shear presses on. Sideways there is {(r.Bolt.D0 - r.Bolt.D) / 2:0.#} mm of play.");
        yield return ("Welds", "Not in the model: welded parts are joined over their full touching area. The welds are checked by hand formulas in the connection report. "
            + (t.EndPlateWeldedToSecondaryFlanges ? $"The end plate is joined to the web and both flanges of beam {End}" : $"The end plate is joined to the web of beam {End}, not to its flanges")
            + (t.TFlangeWeldedToPrimaryFlanges ? $", the T flange to both flanges of beam {On}." : $". The T flange is not joined to the flanges of beam {On}."));
        yield return ("Where the model is cut", $"Beam {End} at {Length:0} mm from the bolted face. Beam {On} at {HalfLength:0} mm on both sides of the connection.");
        yield return ("Support", $"Both cuts of beam {On} are held in all directions. The bending that beam {On} has of its own is not in the model.");
    }
    public override string LoadText(FemResult r) => $"From Robot, {r.CaseName}. {(Geometry.MomentConnection ? "Moment connection: the shear and the end moment from Robot." : "Hinge: the shear from Robot, with no moment at the bolts.")} "
        + $"The forces at the cut are the ones that give these values at the connection. x runs along beam {End}, y along beam {On}, z up.";
    public override IEnumerable<(string Name, NodalLoad? Load)> LoadRows(FemLoads loads) => new (string, NodalLoad?)[]
    {
        ($"Beam {End}, at the cut", loads.Case.BeamPos), ($"Ends of beam {On} (reaction)", loads.Support),
    };
    public override IReadOnlyList<string> Notes => new[]
    {
        "Solid elements with yielding steel (hardening E/1000). End plate and T press on each other but can separate.",
        "The colours run smoothly between the elements. The largest values in the table come from the elements themselves, so they can be higher than the colours show, most of all the strain.",
        $"Displacements are relative to the held ends of beam {On} in the model, not to the building. Beam {On} is longer in reality, so it can twist more.",
        "Welds are not modelled. They are checked in section 6.",
        "Bolts are elastic and not tightened. They start against the hole edges, so the play in the holes is not part of the displacement.",
        "There is no friction between end plate and T. FEM bolt tension already includes prying. The bolts are checked with EN 1993-1-8 Table 3.4.",
        Geometry.MomentConnection ? "Calculated as a moment connection: with the moment that Robot gives at the end of the beam." : "Calculated as a hinge: without moment at the bolts. The shear then twists the beam that runs on.",
        "Close to failure the strain grows very fast with the load, so its value there is approximate. The load carried is the result to use.",
        "The root radii of the beams are left out, which makes the beams slightly weaker.",
    };
}
