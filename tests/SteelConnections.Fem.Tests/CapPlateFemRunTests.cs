using System;
using System.IO;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;
using SteelConnections.Core.Sections;
using Xunit;
using Xunit.Abstractions;

namespace SteelConnections.Fem.Tests;

public class CapPlateFemRunTests
{
    private readonly ITestOutputHelper _out;
    public CapPlateFemRunTests(ITestOutputHelper o) => _out = o;

    internal static readonly CapPlateMembers Members = new(
        new ISection("HEA 200", 190, 200, 6.5, 10, 18), SteelGrade.S355, new RhsSection("SHS 100x100x12.5", 100, 100, 12.5), SteelGrade.S355);
    internal static readonly CapPlateGeometry Geometry = new(10, 210, 200, SteelGrade.S355, BoltSize.Get("M16"), BoltGrade.G8_8, P: 150, G: 140,
        ColumnWeldThroat: 8, Stiffeners: new BearingStiffenerPair(90, 15, 25), StiffenerWeldThroat: 5);

    private static readonly Vec3 X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1);
    /// <summary>Node 22 as read from Robot (2: ULS 1.35 DL1): bar 20 ends there, bar 21 starts there, the column ends there.</summary>
    internal static CapPlateFemLoads Node22() => CapPlateFemLoads.From("2: ULS 1.35 DL1",
        new BarCut(true, X, Y, Z, new[] { 334.8, -3.8, 278207.3, -11.9e3, -182469.2e3, 12.0e3 }, new[] { 334.8, -3.8, 234492.3, -11.9e3, -85056.3e3, 13.4e3 }),
        new BarCut(false, X, Y, Z, new[] { -1885.6, -5.3, -210223.1, -15.9e3, -175807.8e3, 12.0e3 }, new[] { -1885.6, -5.3, -166508.0, -15.9e3, -104228.9e3, 9.9e3 }),
        new BarCut(false, Z, Y, new Vec3(-1, 0, 0), new[] { 488430.4, 1.3, -2220.5, 0, -6661.4e3, -4.0e3 }, new[] { 488498.6, 1.3, -2220.5, 0, -6000e3, -3.6e3 }));

    [Fact]
    public void Loads_from_robot_balance_the_column()
    {
        var l = Node22();
        double down = l.Case.BeamNeg.Fz + l.Case.BeamPos.Fz + l.Case.LineNeg!.Fz + l.Case.LinePos!.Fz;
        Assert.Equal(-43715, l.Case.LinePos.Fz, 0);
        Assert.InRange(-down / l.Column.Fz, 0.999, 1.001);
        Assert.InRange(-(l.Case.BeamNeg.Fx + l.Case.BeamPos.Fx) / l.Column.Fx, 0.99, 1.01);
        // Moments about the node: both cuts, shear times arm, and half the arm for the line load
        double my = l.Case.BeamNeg.My + l.Case.BeamPos.My + 380 * (l.Case.BeamNeg.Fz - l.Case.BeamPos.Fz) + 190 * (l.Case.LineNeg.Fz - l.Case.LinePos.Fz);
        Assert.InRange(Math.Abs(my) / 6661.4e3, 0.99, 1.01);
    }

    /// <summary>Other connections for the same loads, to see that edits do not break the model. Set FEM_CASE to use one.</summary>
    private static (CapPlateMembers, CapPlateGeometry) Variant(string? name) => name switch
    {
        "bare" => (Members, Geometry with { Stiffeners = null }),
        "m24" => (Members, Geometry with { Bolt = BoltSize.Get("M24"), P = 180, G = 125, Lp = 260, Tp = 20 }),
        "heb260" => (Members with { Beam = new ISection("HEB 260", 260, 260, 10, 17.5, 24) }, Geometry with { Bp = 240, G = 160, P = 155, Stiffeners = new BearingStiffenerPair(110, 15, 30) }),
        _ => (Members, Geometry),
    };

    /// <summary>Needs CalculiX; does nothing on a PC without it.</summary>
    [Fact]
    public void Node_22_runs_and_balances()
    {
        if (!File.Exists(CalculixRunner.DefaultPath)) { _out.WriteLine("CalculiX not found, not run."); return; }
        double scale = double.Parse(Environment.GetEnvironmentVariable("FEM_SIZE") ?? "15");
        string dir = Path.Combine(AppContext.BaseDirectory, "fem-node22-" + scale + Environment.GetEnvironmentVariable("FEM_CASE"));
        var (Members, Geometry) = Variant(Environment.GetEnvironmentVariable("FEM_CASE"));
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var size = CapPlateFem.Size(Members, Geometry, 2257, 3000) with { ElementSize = scale };
        var r = CapPlateFem.Run(Members, Geometry, size, Node22(), CalculixRunner.DefaultPath, dir);
        _out.WriteLine($"{r.Seconds:0} s, {r.Model.Mesh.Elements.Count} elements, load {r.LoadFactor:P1} {r.StopReason}");
        _out.WriteLine($"u {r.MaxDisplacement:0.00} mm, stress {r.MaxStress:0.0} in {r.MaxStressPart}, strain {r.MaxPlasticStrain:P2} in {r.MaxStrainPart}");
        _out.WriteLine($"column {r.ColumnReaction / 1e3:0.00} kN, Robot {r.RobotColumnForce / 1e3:0.00} kN, error {r.EquilibriumError:P2}");
        foreach (var b in r.Bolts) _out.WriteLine($"bolt {b.X},{b.Y}: N {b.Axial / 1e3:0.0} kN, V {b.Shear / 1e3:0.0} kN");
        foreach (var part in r.Model.Mesh.Materials.Where(x => x.Value != "BOLTSTEEL" && r.Model.Mesh.InSet(x.Key).Any()).Select(x => x.Key))
        {
            var ids = r.Model.Mesh.InSet(part).Select(e => e.Id).ToList();
            _out.WriteLine($"{part,-8} stress {ids.Max(i => r.Stress[i]):0.0}, strain {ids.Max(i => r.PlasticStrain[i]):P2}");
        }
        Assert.InRange(r.EquilibriumError, -0.02, 0.02);
        Assert.True(r.MaxStress < 375);
    }
}
