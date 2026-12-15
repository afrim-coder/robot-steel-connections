using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Fem;

/// <summary>
/// Builds the shell model of a column cap plate under a continuous beam.
///
/// Axes (mm): x along the beam, y across the beam, z up; z = 0 is the contact plane
/// (top of cap plate = underside of beam bottom flange). Shells sit on their mid-planes.
///
///   cap plate        z = −tp/2,  |x| ≤ Lp/2, |y| ≤ Bp/2
///   bottom flange    z = tf/2,   |x| ≤ Ls,   |y| ≤ b/2
///   top flange       z = h − tf/2
///   web              y = 0,      tf/2 ≤ z ≤ h − tf/2
///   stiffeners       x = 0,      |y| ≤ bs, between flanges
///   column walls     x = ±(hc − t)/2, y = ±(bc − t)/2, from the cap plate down Lc
///   bolts            beam elements from plate to flange at (±p/2, ±g/2)
///   contact          compression-only gap elements between coincident plate/flange nodes
///
/// Supports: column bottom is a rigid body (reference node "COLREF"), fixed.
/// Loads: beam ends are rigid bodies ("BEAMREF_NEG" at x = −Ls, "BEAMREF_POS" at x = +Ls).
/// </summary>
public sealed class CapPlateMesher
{
    public sealed record Options(double ElementSize = 10, double? BeamHalfLength = null, double? ColumnLength = null);

    public sealed record Result(
        FeMesh Mesh, int ColumnRef, int BeamRefNeg, int BeamRefPos,
        IReadOnlyList<(int Plate, int Flange, double X, double Y)> Bolts,
        double BeamHalfLength, double ColumnLength);

    public static Result Build(CapPlateMembers mem, CapPlateGeometry g, Options? opt = null)
    {
        opt ??= new Options();
        var beam = mem.Beam;
        var col = mem.Column;
        double h = opt.ElementSize;
        double ls = opt.BeamHalfLength ?? Math.Max(2 * beam.H, g.Lp / 2 + beam.H);
        double lc = opt.ColumnLength ?? Math.Max(2 * col.H, 200);

        double zP = -g.Tp / 2, zBf = beam.Tf / 2, zTf = beam.H - beam.Tf / 2;
        double xc = (col.H - col.T) / 2, yc = (col.B - col.T) / 2;
        double bs = g.Stiffeners?.Bs + beam.Tw / 2 ?? 0;

        var xKeys = new[] { -g.Lp / 2, g.Lp / 2, -g.P / 2, g.P / 2, -xc, xc, 0 };
        var yKeys = new List<double> { -g.Bp / 2, g.Bp / 2, -beam.B / 2, beam.B / 2, -g.G / 2, g.G / 2, -yc, yc, 0 };
        if (bs > 0) { yKeys.Add(-bs); yKeys.Add(bs); }

        var xAll = FeMesh.Grid(-ls, ls, h, xKeys);
        var yFlange = FeMesh.Grid(-beam.B / 2, beam.B / 2, h, yKeys);
        var xPlate = FeMesh.Grid(-g.Lp / 2, g.Lp / 2, h, xKeys);
        var yPlate = FeMesh.Grid(-g.Bp / 2, g.Bp / 2, h, yKeys);
        var zWeb = FeMesh.Grid(zBf, zTf, h, Array.Empty<double>());
        var zCol = FeMesh.Grid(zP - lc, zP, h, Array.Empty<double>());

        var m = new FeMesh();
        m.Plate("PLATE", xPlate, yPlate, (x, y) => new Vec3(x, y, zP));
        m.Plate("BFLANGE", xAll, yFlange, (x, y) => new Vec3(x, y, zBf));
        m.Plate("TFLANGE", xAll, yFlange, (x, y) => new Vec3(x, y, zTf));
        m.Plate("WEB", xAll, zWeb, (x, z) => new Vec3(x, 0, z));
        if (g.Stiffeners is not null)
        {
            var yStiff = FeMesh.Grid(-bs, bs, h, yKeys);
            m.Plate("STIFF", yStiff, zWeb, (y, z) => new Vec3(0, y, z));
        }

        // Column walls: grids along the wall need the corner coordinates ±xc / ±yc.
        var yWall = FeMesh.Grid(-yc, yc, h, yKeys);
        var xWall = FeMesh.Grid(-xc, xc, h, xKeys);
        m.Plate("COLWALL", yWall, zCol, (y, z) => new Vec3(xc, y, z));
        m.Plate("COLWALL", yWall, zCol, (y, z) => new Vec3(-xc, y, z));
        m.Plate("COLWALL", xWall, zCol, (x, z) => new Vec3(x, yc, z));
        m.Plate("COLWALL", xWall, zCol, (x, z) => new Vec3(x, -yc, z));

        m.ShellSections.Add(new ShellSection("PLATE", g.Tp, "PLATESTEEL"));
        m.ShellSections.Add(new ShellSection("BFLANGE", beam.Tf, "BEAMSTEEL"));
        m.ShellSections.Add(new ShellSection("TFLANGE", beam.Tf, "BEAMSTEEL"));
        m.ShellSections.Add(new ShellSection("WEB", beam.Tw, "BEAMSTEEL"));
        if (g.Stiffeners is { } st) m.ShellSections.Add(new ShellSection("STIFF", st.Ts, "PLATESTEEL"));
        m.ShellSections.Add(new ShellSection("COLWALL", col.T, "COLSTEEL"));

        // Bolts
        var bolts = new List<(int, int, double, double)>();
        foreach (var sx in new[] { -1, 1 })
            foreach (var sy in new[] { -1, 1 })
            {
                double x = sx * g.P / 2, y = sy * g.G / 2;
                int np = m.FindNode(new Vec3(x, y, zP)) ?? throw new InvalidOperationException("Bolt not on plate grid.");
                int nf = m.FindNode(new Vec3(x, y, zBf)) ?? throw new InvalidOperationException("Bolt not on flange grid.");
                m.Add(ElementKind.Beam2, "BOLTS", np, nf);
                bolts.Add((np, nf, x, y));
            }

        // Contact: every coincident plate/flange node pair except at the bolts
        var boltPlateNodes = new HashSet<int>(bolts.Select(b => b.Item1));
        foreach (var x in xPlate)
            foreach (var y in yPlate)
            {
                if (Math.Abs(y) > beam.B / 2 + 1e-6) continue;
                int np = m.FindNode(new Vec3(x, y, zP))!.Value;
                if (boltPlateNodes.Contains(np)) continue;
                int? nf = m.FindNode(new Vec3(x, y, zBf));
                if (nf is int f) m.Add(ElementKind.Gap, "CONTACT", np, f);
            }

        // Rigid bodies
        int Rigid(string name, Func<Vec3, bool> select, Vec3 refPos)
        {
            var nodes = Enumerable.Range(1, m.NodeCount).Where(i => select(m.Nodes[i])).ToList();
            int r = m.FreeNode(refPos), rot = m.FreeNode(refPos);
            m.RigidBodies.Add(new RigidBody(name, r, rot, nodes));
            m.AddToNodeSet(name, new[] { r });
            m.AddToNodeSet(name + "_ROT", new[] { rot });
            return r;
        }
        double zColBottom = zP - lc;
        int colRef = Rigid("COLREF", p => Math.Abs(p.Z - zColBottom) < 1e-3, new Vec3(0, 0, zColBottom));
        int beamNeg = Rigid("BEAMREF_NEG", p => Math.Abs(p.X + ls) < 1e-3 && p.Z > 0, new Vec3(-ls, 0, beam.H / 2));
        int beamPos = Rigid("BEAMREF_POS", p => Math.Abs(p.X - ls) < 1e-3 && p.Z > 0, new Vec3(ls, 0, beam.H / 2));

        return new Result(m, colRef, beamNeg, beamPos, bolts, ls, lc);
    }
}
