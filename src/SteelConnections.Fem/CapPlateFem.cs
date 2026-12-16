using System;
using System.Threading;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Fem;

/// <summary>
/// Forces of one bar for one combination, as Robot gives them: the force and moment that the start side
/// puts on the end side, in the bar's local axes (Fx, Fy, Fz in N; Mx, My, Mz in N·mm; Fx positive in
/// compression). Checked on a real model: dMy/dx = Fz and dMz/dx = −Fy.
/// </summary>
/// <param name="X">Local x axis in global axes, start to end.</param>
/// <param name="AtNode">Values at the joint's node.</param>
/// <param name="AtCut">Values where the FEM model is cut.</param>
public sealed record BarCut(bool NodeIsStart, Vec3 X, Vec3 Y, Vec3 Z, double[] AtNode, double[] AtCut);

/// <summary>Loads on the FEM model and what Robot says the column must carry.</summary>
/// <param name="Column">Force and moment of the column on the model at its bottom cut, in FE axes.</param>
public sealed record CapPlateFemLoads(FemLoadCase Case, NodalLoad Column) : FemLoads(Case, Column)
{
    /// <param name="pos">Beam part on the side of +x.</param>
    /// <param name="neg">The other part, or null if the beam ends on the column.</param>
    public static CapPlateFemLoads From(string name, BarCut pos, BarCut? neg, BarCut column)
    {
        double to = pos.NodeIsStart ? 1 : -1;
        double length = Math.Sqrt(pos.X.X * pos.X.X + pos.X.Y * pos.X.Y);
        var ex = new Vec3(to * pos.X.X / length, to * pos.X.Y / length, 0);
        var ey = new Vec3(-ex.Y, ex.X, 0);   // z × x

        NodalLoad InFeAxes(BarCut b, Func<int, double> value)
        {
            Vec3 Global(int i) => new(
                value(i) * b.X.X + value(i + 1) * b.Y.X + value(i + 2) * b.Z.X,
                value(i) * b.X.Y + value(i + 1) * b.Y.Y + value(i + 2) * b.Z.Y,
                value(i) * b.X.Z + value(i + 1) * b.Y.Z + value(i + 2) * b.Z.Z);
            static double Dot(Vec3 a, Vec3 c) => a.X * c.X + a.Y * c.Y + a.Z * c.Z;
            Vec3 f = Global(0), m = Global(3);
            return new NodalLoad(Dot(f, ex), Dot(f, ey), f.Z, Dot(m, ex), Dot(m, ey), m.Z);
        }
        // What lies beyond the cut acts on the model: with the node at the start, that is the end side.
        NodalLoad OnModel(BarCut b) => InFeAxes(b, i => (b.NodeIsStart ? -1 : 1) * b.AtCut[i]);
        // The change in shear between node and cut is the line load on that piece.
        NodalLoad Line(BarCut b) => InFeAxes(b, i => i > 2 ? 0 : (b.NodeIsStart ? 1 : -1) * (b.AtCut[i] - b.AtNode[i]));

        return new CapPlateFemLoads(new FemLoadCase(name, neg is null ? NodalLoad.Zero : OnModel(neg), OnModel(pos), LineNeg: neg is null ? null : Line(neg), LinePos: Line(pos)), OnModel(column));
    }
}

/// <summary>Meshes the cap plate connection, runs CalculiX and reads the result.</summary>
public static class CapPlateFem
{
    /// <summary>Cut positions that fit in the bars: beam half length and column length below the plate, mm.</summary>
    /// <param name="elementSize">Element size near the joint, mm (2.5× that further out). On an
    /// HEA200 / SHS100 joint 12 mm takes about 2 minutes, 8 mm about 8, and 15 mm about 1.5.</param>
    public static CapPlateMesher.Options Size(CapPlateMembers m, CapPlateGeometry g, double shortestBeam, double columnLength,
        double elementSize = 8)
    {
        double beam = Math.Max(2 * m.Beam.H, g.Lp / 2 + m.Beam.H), column = Math.Max(2 * m.Column.H, 200);
        beam = Math.Min(beam, 0.95 * shortestBeam); column = Math.Min(column, 0.95 * columnLength - m.Beam.H / 2 - g.Tp);
        if (beam < g.Lp / 2 + 20 || column < 50) throw new InvalidOperationException("The bars at this node are too short for an FEM model.");
        return new CapPlateMesher.Options(ElementSize: elementSize, BeamHalfLength: beam, ColumnLength: column,
            PlateLayers: elementSize <= 10 ? 3 : 2);
    }

    /// <summary>Distance along the column from the node to the bottom cut. The node is at mid-height of the beam.</summary>
    public static double ColumnCut(CapPlateMembers m, CapPlateGeometry g, CapPlateMesher.Options o) => m.Beam.H / 2 + g.Tp / 2 + o.ColumnLength!.Value;

    public static FemResult Run(CapPlateMembers mem, CapPlateGeometry g, CapPlateMesher.Options size, CapPlateFemLoads loads, NationalAnnex na,
        string ccxPath, string workDir, Action<double>? progress = null, CancellationToken cancel = default, double friction = 0)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return FemSolver.Run(CapPlateMesher.Build(mem, g, size), new FemMaterials(g.PlateSteel, g.Tp, mem.BeamSteel, mem.Beam.Tf, mem.ColumnSteel, mem.Column.T),
            loads, g.Bolt, g.BoltGrade, na, size.ElementSize, Math.Max(2, size.PlateLayers), ccxPath, workDir, clock, progress, cancel, friction);
    }
}
