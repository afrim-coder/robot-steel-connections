using System;
using System.Linq;
using System.Threading;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Connections.PlatformT;

namespace SteelConnections.Fem;

/// <summary>Meshes a Platform T, runs CalculiX and reads the result.</summary>
public static class PlatformTFem
{
    /// <summary>Null if there is an FEM model for this connection, otherwise what stands in the way.</summary>
    public static string? WhyNot(PlatformTResult d) =>
        d.Sizes.Geometry.EndPlate is { HasNotchStiffeners: true } or { WebDoublerThickness: > 0 } ? "FEM for a Platform T does not include notch stiffeners or a web doubler yet." : null;

    /// <summary>
    /// The end forces of the design as loads at the cut. The shear is that at the node, over the whole length. Moment
    /// connection: with Robot's moment at the middle of the beam that runs on. Hinge: without moment at the bolts.
    /// </summary>
    /// <param name="length">From the bolted face to the cut, mm.</param>
    public static FemLoads Loads(PlatformTResult d, HeaderPlateForces f, double length)
    {
        var t = d.Sizes.Geometry;
        double v = Math.Abs(f.V), atBolts = t.MomentConnection ? f.M + v * (d.Design.Members.Primary.Tw / 2 + t.Eccentricity) : 0;
        double down = Lifts(d, f) ? -1 : 1;
        // Sagging presses the top together, which is a negative moment about y at the end x = L. N is positive in tension.
        return new FemLoads(new FemLoadCase(f.CaseName, NodalLoad.Zero, new NodalLoad(f.N, 0, -down * v, 0, -down * (atBolts + v * length), 0)),
            new NodalLoad(-f.N, 0, down * v, 0, 0, 0));
    }

    private static bool Lifts(PlatformTResult d, HeaderPlateForces f) => (((PlatformTCase)d.Case).Joint.Secondary.NodeIsStart ? f.V : -f.V) < 0;

    /// <param name="elementSize">Element size near the joint, mm (2.5× that further out).</param>
    public static FemResult Run(PlatformTResult d, string caseName, double elementSize, string ccxPath, string workDir, Action<double>? progress = null, CancellationToken cancel = default)
    {
        if (WhyNot(d) is { } why) throw new InvalidOperationException(why);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (c, t, size) = ((PlatformTCase)d.Case, d.Sizes.Geometry, new PlatformTMesher.Options(elementSize, PlateLayers: elementSize <= 10 ? 3 : 2));
        var f = c.EndForces.First(x => x.CaseName == caseName);
        var model = PlatformTMesher.Build(d.Design.Members, t, Lifts(d, f), size, c.Joint.Primary.Bar, c.Joint.Secondary.Bar);
        return FemSolver.Run(model, new FemMaterials(model.Steel.ToDictionary(p => p.Set + "STEEL", p => (p.Steel, p.T))), Loads(d, f, model.Length), t.EndPlate.Bolt, t.EndPlate.BoltGrade, d.Annex,
            elementSize, size.PlateLayers, ccxPath, workDir, clock, progress, cancel);
    }
}
