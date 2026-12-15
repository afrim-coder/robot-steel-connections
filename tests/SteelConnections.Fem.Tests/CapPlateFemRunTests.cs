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

    [Fact]
    public void A_beam_end_is_free_on_one_side()
    {
        var m = CapPlateMesher.Build(Members, Geometry with { BeamEndDistance = 105 }, new(15, 380, 200)).Mesh;
        Assert.False(m.Ends.ContainsKey("BEAM_NEG"));
        Assert.Equal(-105, m.InSet("WEB").SelectMany(e => e.Nodes).Min(n => m.Nodes[n].X), 3);
        Assert.Equal(-105, m.InSet("PLATE").SelectMany(e => e.Nodes).Min(n => m.Nodes[n].X), 3);
        var l = CapPlateFemLoads.From("end", new BarCut(true, X, Y, Z, new[] { 0, 0, 141.6e3, 0, 0, 0 }, new[] { 0, 0, 100e3, 0, 45.9e6, 0 }), null,
            new BarCut(false, Z, Y, new Vec3(-1, 0, 0), new[] { 141.6e3, 0, 0, 0, 0, 0 }, new[] { 141.6e3, 0, 0, 0, 0, 0 }));
        Assert.Null(l.Case.LineNeg);
        Assert.Equal(-l.Column.Fz, l.Case.BeamPos.Fz + l.Case.LinePos!.Fz, 0);
        Assert.NotEmpty(CalculixDeck.Write(CapPlateMesher.Build(Members, Geometry with { BeamEndDistance = 105 }, new(15, 380, 200)),
            new FemMaterials(SteelGrade.S355, 10, SteelGrade.S355, 10, SteelGrade.S355, 12.5), l.Case, 0));
    }

    /// <summary>Loads without the large column force, to see the prying: 22.2 kN per bolt from uplift or from the column moment.</summary>
    private static CapPlateFemLoads Loads(string? name) => name switch
    {
        "uplift" => new(new FemLoadCase("Uplift 88.8 kN", NodalLoad.Zero, NodalLoad.Zero,
            LineNeg: NodalLoad.Zero with { Fz = 44.4e3 }, LinePos: NodalLoad.Zero with { Fz = 44.4e3 }), NodalLoad.Zero with { Fz = -88.8e3 }),
        "moment" => new(new FemLoadCase("Moment 6.66 kNm", NodalLoad.Zero with { My = 3330.7e3 }, NodalLoad.Zero with { My = 3330.7e3 }), NodalLoad.Zero),
        _ => Node22(),
    };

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
        string dir = Path.Combine(AppContext.BaseDirectory, "fem-node22-" + scale + string.Concat(new[] { "CASE", "LOAD", "FITTED", "MU" }.Select(v => Environment.GetEnvironmentVariable("FEM_" + v))));
        var (Members, Geometry) = Variant(Environment.GetEnvironmentVariable("FEM_CASE"));
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var size = CapPlateFem.Size(Members, Geometry, 2257, 3000, scale) with { FittedBolts = Environment.GetEnvironmentVariable("FEM_FITTED") == "fitted" };
        var loads = Loads(Environment.GetEnvironmentVariable("FEM_LOAD"));
        double mu = double.Parse(Environment.GetEnvironmentVariable("FEM_MU") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var r = CapPlateFem.Run(Members, Geometry, size, loads, SteelConnections.Core.Codes.NationalAnnex.Netherlands, CalculixRunner.DefaultPath, dir, friction: mu);
        _out.WriteLine($"{r.Seconds:0} s, {r.Model.Mesh.Elements.Count} elements, load {r.LoadFactor:P1} {r.StopReason}");
        _out.WriteLine($"u {r.MaxDisplacement:0.00} mm, stress {r.MaxStress:0.0} in {r.MaxStressPart}, strain {r.MaxPlasticStrain:P2} in {r.MaxStrainPart}");
        _out.WriteLine($"column {r.ColumnReaction / 1e3:0.00} kN, Robot {r.RobotColumnForce / 1e3:0.00} kN, error {r.EquilibriumError:P2}");
        foreach (var t in r.Steps)
            _out.WriteLine($"step {t.Number}: {t.Load:P1}, {t.Iterations} rounds, {t.Cuts} cuts, u {t.MaxDisplacement:0.00}, stress {t.MaxStress:0.0} {t.MaxStressPart}, strain {t.MaxPlasticStrain:P2} {t.MaxStrainPart}, bolt {t.MaxBoltTension / 1e3:0.0} / {t.MaxBoltShear / 1e3:0.0} kN");
        foreach (var (load, bolts) in r.BoltSteps)
            _out.WriteLine($"{load:P0} " + string.Join("  ", bolts.Select(b => $"[{b.X:0},{b.Y:0}] N {b.Axial / 1e3:0.0} Vx {b.ShearX / 1e3:0.0} Vy {b.ShearY / 1e3:0.0}")));
        if (mu == 0)
        {
            double Press(Func<Vec3, bool> at) => r.Contact().Where(c => at(c.At)).Sum(c => c.Force) / 1e3;
            double hx = Members.Column.H / 2 + 12, hy = Members.Column.B / 2 + 12;
            _out.WriteLine($"contact: all {Press(_ => true):0.0} kN, over the column {Press(p => Math.Abs(p.X) < hx && Math.Abs(p.Y) < hy):0.0}, " +
                $"beyond the bolts in x {Press(p => Math.Abs(p.X) > Geometry.P / 2):0.0}, beyond the bolts in y {Press(p => Math.Abs(p.Y) > Geometry.G / 2):0.0}");
        }
        foreach (var (name, b, c) in r.BoltChecks) _out.WriteLine($"FEM bolt check, {name}: {c.Utilization:P1} (bolt {b.X:0},{b.Y:0})");
        foreach (var part in r.Model.Mesh.Materials.Where(x => x.Value != "BOLTSTEEL" && r.Model.Mesh.InSet(x.Key).Any()).Select(x => x.Key))
        {
            var ids = r.Model.Mesh.InSet(part).Select(e => e.Id).ToList();
            _out.WriteLine($"{part,-8} stress {ids.Max(i => r.Stress[i]):0.0}, strain {ids.Max(i => r.PlasticStrain[i]):P2}");
        }
        if (loads.Column.Fz != Node22().Column.Fz) return;
        Assert.InRange(r.EquilibriumError, -0.02, 0.02);
        var shown = r.Steps.Single(t => t.Load > r.LoadFactor - 1e-6 && t.Load < r.LoadFactor + 1e-6);
        Assert.Equal(r.MaxStress, shown.MaxStress, 6);
        Assert.Equal(r.MaxPlasticStrain, shown.MaxPlasticStrain, 9);
        Assert.Equal(r.MaxDisplacement, shown.MaxDisplacement, 9);
        Assert.True(r.MaxStress < 375);
    }
}
