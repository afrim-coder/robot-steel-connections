using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Fem;

/// <summary>
/// Solid model of a column cap plate under a continuous beam, built from box-shaped elements.
///
/// Axes (mm): x along the beam, y across the beam, z up; z = 0 is the contact plane
/// (top of cap plate = underside of beam). All parts have their real size, except that root radii,
/// corner cuts of the stiffeners and the weld fillets are left out.
///
///   beam, stiffeners     one body
///   cap plate, column    one body
///   bolts                square shanks with the stress area, not tightened; heads and nuts press on the steel and
///                        can slide, the shank touches the hole edge after the hole clearance is used up
///   contact              compression-only gap elements between the two bodies at z = 0
///
/// Shell elements were tried first. CalculiX joins crossing shells and bolts with rigid knots, which made
/// the model fail at some mesh sizes; solids do not need them.
///
/// Cut ends: "COLUMN" (bottom, fixed), "BEAM_NEG" (x = −Ls) and "BEAM_POS" (x = +Ls), where the bar forces act.
/// A beam that ends on the column lies on the +x side and has a free end at −BeamEndDistance, so no "BEAM_NEG".
/// </summary>
public sealed class CapPlateMesher
{
    /// <param name="FittedBolts">Heads and nuts stuck to the steel, so no slip. Only to compare with.</param>
    public sealed record Options(double ElementSize = 10, double? BeamHalfLength = null, double? ColumnLength = null, bool FittedBolts = false,
        int PlateLayers = 3);   // elements through the cap plate and the bolted flange

    public sealed record Result(FeMesh Mesh, IReadOnlyList<(string Set, double X, double Y)> Bolts, double BeamHalfLength, double ColumnLength, CapPlateMembers Members, CapPlateGeometry Geometry) : FemModel(Mesh, Bolts)
    {
        public override int BoltAxis => 2;
        public override string Held => "COLUMN";
        public override double HalfSize => BeamHalfLength;
        private IReadOnlyList<FemPart>? _parts;
        public override IReadOnlyList<FemPart> Parts => _parts ??= new[]
        {
            new FemPart("TFLANGE", "Top flange", Box(Mesh, "TFLANGE"), Members.BeamSteel, Members.Beam.Tf), new FemPart("WEB", "Beam web", Box(Mesh, "WEB"), Members.BeamSteel, Members.Beam.Tf),
            new FemPart("BFLANGE", "Bottom flange", Box(Mesh, "BFLANGE"), Members.BeamSteel, Members.Beam.Tf),
            new FemPart("STIFF", "Stiffeners", Geometry.Stiffeners is { } st ? $"2 × {st.Bs:0.#} × {st.Ts:0.#}, full height between the flanges" : "", Geometry.PlateSteel, Geometry.Tp, 0x96C8A0),
            new FemPart("PLATE", "Cap plate", Box(Mesh, "PLATE"), Geometry.PlateSteel, Geometry.Tp, 0xFAD68C), new FemPart("COLWALL", "Column", $"{Box(Mesh, "COLWALL")}, wall {Members.Column.T:0.#}", Members.ColumnSteel, Members.Column.T, 0xBEC8BE),
        };

        public override string BoltName(FemBolt b) => $"Bolt at x = {b.X:0}, y = {b.Y:0} mm";
        public override (string X, string Y) ShearNames => ("along the beam", "across the beam");
        public override (string Name, string Model, string Robot) Balance => ("Column force", "in the model", "in Robot");
        public override string SlipNote => "The beam is not held sideways by friction. At low load it can slide until the bolts touch the hole edges, so the displacement grows quickly in the first steps.";
        public override IEnumerable<(string Name, string Text)> About(FemResult f)
        {
            yield return ("Element size", $"About {f.ElementSize:0.#} mm at the connection, up to {2.5 * f.ElementSize:0.#} mm along the beam further away. {f.PlateLayers} layers through the cap plate and the bottom flange.");
            yield return ("Beam on plate", $"{Mesh.InSet("CONTACT").Count()} contact points that press but do not pull" + (f.Friction > 0 ? $", friction {f.Friction:0.##}" : ", without friction"));
            yield return ("Bolts", $"Loose in the hole, not tightened. Head and nut press on the steel and can slide. The shank touches the hole edge after {(f.Bolt.D0 - f.Bolt.D) / 2:0.#} mm."
                + $" {Mesh.Elements.Count(e => e.Kind == ElementKind.Gap) - Mesh.InSet("CONTACT").Count()} contact points.");
            yield return ("Welds", "Not in the model: welded parts are joined over their full touching area. The welds are checked by hand formulas in the connection report.");
            yield return ("Where the model is cut", $"Beam at {BeamHalfLength:0} mm from the column centre" + (Mesh.Ends.ContainsKey("BEAM_NEG") ? ", on both sides" : "") + $". Column at {ColumnLength:0} mm below the cap plate.");
            yield return ("Support", "The bottom cut of the column is held in all directions.");
        }
        public override string LoadText(FemResult f) => $"From Robot, {f.CaseName}, at the cuts. x runs along the beam, y across it, z up.";
        public override IEnumerable<(string Name, NodalLoad? Load)> LoadRows(FemLoads loads) => new (string, NodalLoad?)[]
        {
            ("Beam cut, −x side", Mesh.Ends.ContainsKey("BEAM_NEG") ? loads.Case.BeamNeg : null), ("Beam cut, +x side", loads.Case.BeamPos),
            ("Line load on the beam, −x side", loads.Case.LineNeg), ("Line load on the beam, +x side", loads.Case.LinePos), ("Column (to compare with)", loads.Support),
        };
        public override IReadOnlyList<string> Notes { get; } = new[]
        {
            "Solid elements with yielding steel (hardening E/1000). Beam and cap plate press on each other but can separate.",
            "The colours run smoothly between the elements. The largest values in the table come from the elements themselves, so they can be higher than the colours show, most of all the strain.",
            "Displacements are relative to the column end of the model, not to the building.",
            "Welds are not modelled. They are checked in section 6.",
            "Bolts are elastic and not tightened. They start in the middle of normal holes (EN 1090-2) and carry shear only after the hole clearance is used up.",
            "There is no friction between beam and cap plate. FEM bolt tension already includes prying. The bolts are checked with EN 1993-1-8 Table 3.4.",
            "Close to failure the strain grows very fast with the load, so its value there is approximate. The load carried is the result to use.",
            "The root radius of the beam is left out, which makes the beam slightly weaker.",
        };
    }

    private enum Body { Beam, Support, Bolt }

    public static Result Build(CapPlateMembers mem, CapPlateGeometry g, Options? opt = null)
    {
        opt ??= new Options();
        var (beam, col, st) = (mem.Beam, mem.Column, g.Stiffeners);
        double h = opt.ElementSize;
        double ls = opt.BeamHalfLength ?? Math.Max(2 * beam.H, g.Lp / 2 + beam.H);
        double lc = opt.ColumnLength ?? Math.Max(2 * col.H, 200);
        double tw2 = beam.Tw / 2, stiffY = st is null ? 0 : tw2 + st.Bs, stiffX = st is null ? 0 : st.Ts / 2;
        double shank = Math.Sqrt(g.Bolt.As) / 2, head = g.Bolt.Dm / 2 * Math.Sqrt(Math.PI) / 2;   // squares with the same area

        double bx = g.P / 2, by = g.G / 2, from = -(g.BeamEndDistance ?? ls), lo = Math.Min(from, -g.Lp / 2);
        if (bx + head > -from || bx + head > g.Lp / 2 || by + head > Math.Min(g.Bp, beam.B) / 2 || by - head < tw2 + 0.5
            || (bx - head < col.H / 2 && by - head < col.B / 2) || (st != null && bx - head < stiffX && by - head < stiffY))
            throw new InvalidOperationException("The bolts don't fit, so FEM can't run. Fix the spacing checks that fail first.");

        static double[] Both(params double[] v) => v.SelectMany(a => new[] { -a, a }).ToArray();
        // Bolt lines move to a part edge when they are almost on it: no sliver elements.
        static double[] Snapped(double[] parts, params double[] bolt) =>
            parts.Concat(bolt.SelectMany(b => new[] { -b, b }).Where(b => parts.All(p => Math.Abs(p - b) > 1.5))).ToArray();
        double near = Math.Min(ls, g.Lp / 2 + 4 * h);
        var xs = Grid(lo, ls, Snapped(Both(g.Lp / 2, col.H / 2, col.H / 2 - col.T, stiffX, near).Append(from).ToArray(), bx - head, bx - shank, bx + shank, bx + head),
            x => Math.Abs(x) > near ? 2.5 * h : h);
        double wide = Math.Max(g.Bp, beam.B) / 2;
        var ys = Grid(-wide, wide, Snapped(Both(g.Bp / 2, beam.B / 2, col.B / 2, col.B / 2 - col.T, tw2, stiffY), by - head, by - shank, by + shank, by + head), _ => h);

        var m = new FeMesh();
        bool InShank(double x, double y) => Math.Abs(Math.Abs(x) - bx) < shank && Math.Abs(Math.Abs(y) - by) < shank;
        bool InHead(double x, double y) => Math.Abs(Math.Abs(x) - bx) < head && Math.Abs(Math.Abs(y) - by) < head;
        string BoltName(double x, double y) => "BOLT" + (1 + (x > 0 ? 2 : 0) + (y > 0 ? 1 : 0));

        void Layer(double z0, double z1, Func<double, double, (string Set, Body Body)?> what)
        {
            for (int i = 0; i + 1 < xs.Count; i++)
                for (int j = 0; j + 1 < ys.Count; j++)
                {
                    if (what((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2) is not { } cell) continue;
                    int N(int a, int b, double z)
                    {
                        // Shanks hang free in their holes and join the steel only at the head and the nut.
                        var body = cell.Body != Body.Bolt || !opt.FittedBolts ? cell.Body : z >= beam.Tf - 1e-6 ? Body.Beam : z <= -g.Tp + 1e-6 ? Body.Support : Body.Bolt;
                        return m.Node(new Vec3(xs[a], ys[b], z), (int)body);
                    }
                    m.Add(ElementKind.Solid8, cell.Set, N(i, j, z0), N(i + 1, j, z0), N(i + 1, j + 1, z0), N(i, j + 1, z0),
                        N(i, j, z1), N(i + 1, j, z1), N(i + 1, j + 1, z1), N(i, j + 1, z1));
                }
        }
        void Layers(double z0, double z1, int n, Func<double, double, (string, Body)?> what)
        { for (int k = 0; k < n; k++) Layer(z0 + (z1 - z0) * k / n, z0 + (z1 - z0) * (k + 1) / n, what); }
        int Count(double length, double size) => Math.Max(1, (int)Math.Ceiling(length / size - 0.3));

        Layers(-g.Tp - lc, -g.Tp, Count(lc, 1.5 * h), (x, y) =>
            Math.Abs(x) < col.H / 2 && Math.Abs(y) < col.B / 2 && (Math.Abs(x) > col.H / 2 - col.T || Math.Abs(y) > col.B / 2 - col.T) ? ("COLWALL", Body.Support) : null);
        // Two layers give a plate its correct plastic bending resistance.
        Layers(-g.Tp, 0, Math.Max(2, opt.PlateLayers), (x, y) => InShank(x, y) ? (BoltName(x, y), Body.Bolt) : Math.Abs(x) < g.Lp / 2 && Math.Abs(y) < g.Bp / 2 ? ("PLATE", Body.Support) : null);
        Layers(0, beam.Tf, Math.Max(2, opt.PlateLayers), (x, y) => InShank(x, y) ? (BoltName(x, y), Body.Bolt) : x > from && Math.Abs(y) < beam.B / 2 ? ("BFLANGE", Body.Beam) : null);
        Layers(beam.Tf, beam.H - beam.Tf, Count(beam.H - 2 * beam.Tf, h), (x, y) =>
            x > from && Math.Abs(y) < tw2 ? ("WEB", Body.Beam) : Math.Abs(x) < stiffX && Math.Abs(y) < stiffY ? ("STIFF", Body.Beam) : null);
        Layers(beam.H - beam.Tf, beam.H, 1, (x, y) => x > from && Math.Abs(y) < beam.B / 2 ? ("TFLANGE", Body.Beam) : null);
        AddHeads(0.8 * g.Bolt.D, beam.Tf, Body.Beam);
        AddHeads(-0.65 * g.Bolt.D, -g.Tp, Body.Support);

        void AddHeads(double height, double z, Body body)
        {
            // Separate nodes above the steel: a head next to a web or stiffener must not stick to it.
            for (int i = 0; i + 1 < xs.Count; i++)
                for (int j = 0; j + 1 < ys.Count; j++)
                {
                    if (!InHead((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2)) continue;
                    int On(int a, int b) => m.Node(new Vec3(xs[a], ys[b], z), (int)(opt.FittedBolts ? body : Body.Bolt));
                    int Off(int a, int b) => m.Node(new Vec3(xs[a], ys[b], z + height), (int)Body.Bolt);
                    var near4 = new[] { On(i, j), On(i + 1, j), On(i + 1, j + 1), On(i, j + 1) };
                    var far4 = new[] { Off(i, j), Off(i + 1, j), Off(i + 1, j + 1), Off(i, j + 1) };
                    m.Add(ElementKind.Solid8, "HEADS", height > 0 ? near4.Concat(far4).ToArray() : far4.Concat(near4).ToArray());
                }
        }

        foreach (double x in xs)
            foreach (double y in ys)
                if (m.FindNode(new Vec3(x, y, 0), (int)Body.Support) is { } low && m.FindNode(new Vec3(x, y, 0), (int)Body.Beam) is { } up)
                    m.Add(ElementKind.Gap, "CONTACT", low, up);

        m.Gaps["CONTACT"] = (new Vec3(0, 0, 1), 0);
        if (!opt.FittedBolts) FreeBolts();

        void FreeBolts()
        {
            double clearance = (g.Bolt.D0 - g.Bolt.D) / 2;
            m.Gaps["SEATS"] = (new Vec3(0, 0, 1), 0);
            foreach (int n in Enumerable.Range(1, m.NodeCount).ToList())
            {
                var p = m.Nodes[n];
                if (m.FindNode(p, (int)Body.Bolt) != n) continue;
                bool top = Math.Abs(p.Z - beam.Tf) < 1e-6, bottom = Math.Abs(p.Z + g.Tp) < 1e-6;
                if ((top || bottom) && m.FindNode(p, (int)(top ? Body.Beam : Body.Support)) is { } seat)
                {
                    m.Add(ElementKind.Gap, "SEATS", top ? seat : n, top ? n : seat);
                    m.Add(ElementKind.Spring, "LOOSE", n, seat);   // very soft: keeps a loose bolt in place until it touches
                }
                if (p.Z >= beam.Tf - 1e-6 || p.Z <= -g.Tp + 1e-6 || Math.Abs(p.Z) < 1e-6) continue;
                // Hole edge, in four directions. Not at z = 0, where both plates would push the same node.
                if (m.FindNode(p, (int)(p.Z > 0 ? Body.Beam : Body.Support)) is not { } edge) continue;
                double dx = Math.Abs(p.X) - bx, dy = Math.Abs(p.Y) - by;
                foreach (var (d, sign, dir, axis) in new[] { (dx, Math.Sign(p.X), new Vec3(1, 0, 0), "X"), (dy, Math.Sign(p.Y), new Vec3(0, 1, 0), "Y") })
                {
                    if (Math.Abs(Math.Abs(d) - shank) > 1e-2) continue;
                    int side = d > 0 ? sign : -sign;
                    string set = "HOLE" + axis + (side > 0 ? "P" : "N");
                    m.Gaps[set] = (new Vec3(side * dir.X, side * dir.Y, 0), clearance);
                    m.Add(ElementKind.Gap, set, n, edge);
                }
            }
        }

        foreach (string set in new[] { "PLATE", "STIFF" }) m.Materials[set] = "PLATESTEEL";
        foreach (string set in new[] { "BFLANGE", "TFLANGE", "WEB" }) m.Materials[set] = "BEAMSTEEL";
        m.Materials["COLWALL"] = "COLSTEEL";
        var bolts = new[] { (-bx, -by), (-bx, by), (bx, -by), (bx, by) }.Select(b => (BoltName(b.Item1, b.Item2), b.Item1, b.Item2)).ToList();
        foreach (string set in bolts.Select(b => b.Item1).Append("HEADS")) m.Materials[set] = "BOLTSTEEL";

        void End(string name, Vec3 centre, Func<Vec3, bool> select) =>
            m.Ends[name] = new CutEnd(name, centre, Enumerable.Range(1, m.NodeCount).Where(i => select(m.Nodes[i])).ToList());
        End("COLUMN", new Vec3(0, 0, -g.Tp - lc), p => Math.Abs(p.Z + g.Tp + lc) < 1e-3);
        if (!g.IsBeamEnd) End("BEAM_NEG", new Vec3(-ls, 0, beam.H / 2), p => Math.Abs(p.X + ls) < 1e-3);
        End("BEAM_POS", new Vec3(ls, 0, beam.H / 2), p => Math.Abs(p.X - ls) < 1e-3);
        return new Result(m, bolts, ls, lc, mem, g);
    }

    /// <summary>Coordinates from lo to hi that include every key in range, with steps up to about size(x).</summary>
    public static List<double> Grid(double lo, double hi, IEnumerable<double> keys, Func<double, double> size)
    {
        var k = keys.Where(x => x > lo + 1e-3 && x < hi - 1e-3).Append(lo).Append(hi).Select(x => Math.Round(x, 3)).Distinct().OrderBy(x => x).ToList();
        var result = new List<double> { k[0] };
        for (int i = 1; i < k.Count; i++)
        {
            double a = k[i - 1], b = k[i];
            int n = Math.Max(1, (int)Math.Ceiling((b - a) / size((a + b) / 2) - 0.3));
            for (int s = 1; s <= n; s++) result.Add(Math.Round(a + (b - a) * s / n, 3));
        }
        return result;
    }
}
