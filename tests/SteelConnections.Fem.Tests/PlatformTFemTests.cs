using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.PlatformT;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using Xunit;
using Xunit.Abstractions;

namespace SteelConnections.Fem.Tests;

public class PlatformTFemTests
{
    private readonly ITestOutputHelper _out;
    public PlatformTFemTests(ITestOutputHelper o) => _out = o;

    /// <summary>Node 20 of a real model: beam 21 ends against beam 18, with the sizes that the user chose.</summary>
    internal static PlatformTResult Node20(bool moment, double v = -93.007, double my = -0.3, params (string, object)[] change)
    {
        var hea = new SectionSize("HEA 200", SectionShape.ISection, 190, 200, 6.5, 10, 18);
        JointMember Bar(int n, bool start, double dx, double dy, double vz, double m) => new(n, start, dx, dy, 0, hea, "S 355", new[] { ForceSet.FromKiloNewtons("ULS/1", 0, 0, vz, 0, m, 0) }, 0, 1);
        var type = ConnectionTypes.All.First(t => t.Name == "Platform T");
        var c = type.TryCreate(new JointInfo(20, new[] { Bar(18, true, -1, 0, v / 2, 0), Bar(18, false, 1, 0, -v / 2, 0), Bar(21, false, 0, 1, v, my) }), out _)!;
        var values = c.Fields(c.Design(NationalAnnex.Netherlands).Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        foreach (var (key, value) in new (string, object)[]
        {
            ("hp", 180.0), ("bp", 150.0), ("tp", 8.0), ("ptop", 5.0), ("a", 4.0), ("afl", 3.0), ("th", 180.0), ("tb", 150.0), ("tf", 13.0), ("tt", 5.0), ("tips", true), ("aft", 3.0),
            ("full", true), ("cope", 25.0), ("tw", 10.0), ("as", 5.0), ("af", 10.0), ("bolt", "M16"), ("boltGrade", "8.8"), ("rows", 2.0), ("p1", 90.0), ("p3", 100.0), ("moment", moment),
        }.Concat(change)) values[key] = value;
        return (PlatformTResult)c.Verify(c.Geometry(values), NationalAnnex.Netherlands);
    }

    private static HashSet<int> Nodes(FeMesh m, string set) => m.InSet(set).SelectMany(e => e.Nodes).ToHashSet();
    private static PlatformTModel Mesh(PlatformTResult d, bool up = false) => PlatformTMesher.Build(d.Design.Members, d.Sizes.Geometry, up, new(15, PlateLayers: 2), 18, 21);

    [Fact]
    public void Parts_are_joined_where_they_are_welded_and_only_touch_elsewhere()
    {
        var m = Mesh(Node20(false)).Mesh;
        foreach (var (a, b) in new[] { ("STEM", "TPLATE"), ("STEM", "MAINWEB"), ("STEM", "MAINTOP"), ("STEM", "MAINLOW"), ("TPLATE", "MAINTOP"), ("TPLATE", "MAINLOW"), ("ENDPLATE", "WEB"), ("ENDPLATE", "TFLANGE"), ("ENDPLATE", "BFLANGE") })
            Assert.True(Nodes(m, a).Overlaps(Nodes(m, b)), $"{a} {b}");
        Assert.False(Nodes(m, "ENDPLATE").Overlaps(Nodes(m, "TPLATE")));
        Assert.True(m.InSet("CONTACT").Count() > 50);
        Assert.Empty(m.InSet("AGAINST"));
        foreach (string plate in new[] { "ENDPLATE", "TPLATE" }) Assert.False(Nodes(m, plate).Overlaps(Nodes(m, "BOLT1")));
    }

    [Fact]
    public void Without_flange_welds_the_plates_only_stand_against_the_flanges()
    {
        var d = Node20(false, change: new[] { ("afl", (object)0.0), ("tt", 25.0), ("th", 140.0) });
        Assert.False(d.Sizes.Geometry.EndPlateWeldedToSecondaryFlanges);
        var m = Mesh(d).Mesh;
        Assert.NotEmpty(m.InSet("AGAINST"));
        // Only the line at the web is shared with the plate
        Assert.All(Nodes(m, "ENDPLATE").Intersect(Nodes(m, "TFLANGE")), n => Assert.True(Math.Abs(m.Nodes[n].Y) < 3.3));
    }

    [Fact]
    public void Parts_have_their_real_volume()
    {
        var r = Mesh(Node20(false));
        var m = r.Mesh;
        double Volume(string set) => m.InSet(set).Sum(e => { var d = m.Nodes[e.Nodes[6]] - m.Nodes[e.Nodes[0]]; return d.X * d.Y * d.Z; });
        Assert.All(m.Elements.Where(e => e.Kind == ElementKind.Solid8), e => { var d = m.Nodes[e.Nodes[6]] - m.Nodes[e.Nodes[0]]; Assert.True(d.X > 0 && d.Y > 0 && d.Z > 0); });
        Assert.InRange(Volume("ENDPLATE") / ((180 * 150 - 4 * 157) * 8), 0.999, 1.001);
        Assert.InRange(Volume("TPLATE") / ((180 * 150 - 4 * 157) * 13), 0.999, 1.001);
        Assert.InRange(Volume("MAINTOP") / (760 * 200 * 10), 0.999, 1.001);
        Assert.InRange(Volume("WEB") / (380 * 170 * 6.5), 0.999, 1.001);
        Assert.InRange(Volume("STEM") / (96.75 * 170 * 10 - 25 * 25 * 10), 0.97, 1.03);   // the cut corners are stairs
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Loads_give_the_moment_at_the_bolts_that_is_designed_for(bool moment)
    {
        var d = Node20(moment);
        var l = PlatformTFem.Loads(d, ((PlatformTCase)d.Case).EndForces[0], 388);
        Assert.Equal(-93007, l.Case.BeamPos.Fz, 0);
        double atBolts = -l.Case.BeamPos.My + l.Case.BeamPos.Fz * 388;
        Assert.Equal(moment ? d.Sizes.Geometry.BoltMoment(d.Design.Members.Primary, -0.3e6, 93007) : 0, atBolts, 0);
        Assert.Equal(93007, l.Support.Fz, 0);
    }

    [Fact]
    public void The_shank_starts_against_the_pressed_side_of_the_hole()
    {
        foreach (bool up in new[] { false, true })
        {
            var m = Mesh(Node20(false), up).Mesh;
            foreach (var e in m.Elements.Where(e => e.Kind == ElementKind.Gap && e.Set.StartsWith("HOLEZ")))
                Assert.Equal((m.Gaps[e.Set].Direction.Z > 0 == m.Nodes[e.Nodes[0]].X > 0) != up ? 0 : 2, m.Gaps[e.Set].Clearance);
        }
    }

    /// <summary>Needs CalculiX; does nothing on a PC without it. FEM_SIZE sets the element size, FEM_T one of the two, FEM_TIMES multiplies the load.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Node_20_runs_and_balances(bool moment)
    {
        if (!File.Exists(CalculixRunner.DefaultPath)) { _out.WriteLine("CalculiX not found, not run."); return; }
        if (Environment.GetEnvironmentVariable("FEM_T") is { Length: > 0 } only && only != (moment ? "moment" : "hinge")) return;
        double size = double.Parse(Environment.GetEnvironmentVariable("FEM_SIZE") ?? "15");
        string dir = Path.Combine(AppContext.BaseDirectory, $"fem-node20-{(moment ? "moment" : "hinge")}-{size}-{Environment.GetEnvironmentVariable("FEM_TIMES")}");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        double times = double.Parse(Environment.GetEnvironmentVariable("FEM_TIMES") ?? "1", System.Globalization.CultureInfo.InvariantCulture);
        var d = Node20(moment, -93.007 * times, -0.3 * times);
        var r = PlatformTFem.Run(d, "ULS/1", size, CalculixRunner.DefaultPath, dir);
        _out.WriteLine($"{r.Seconds:0} s, {r.Model.Mesh.Elements.Count} elements, load {r.LoadFactor:P1} {r.StopReason}");
        _out.WriteLine($"u {r.MaxDisplacement:0.00} mm, stress {r.MaxStress:0.0} in {r.MaxStressPart}, strain {r.MaxPlasticStrain:P3} in {r.MaxStrainPart}");
        _out.WriteLine($"reaction {r.Reaction / 1e3:0.00} kN, load {r.ExpectedReaction / 1e3:0.00} kN, error {r.EquilibriumError:P2}");
        foreach (var t in r.Steps)
            _out.WriteLine($"step {t.Number}: {t.Load:P1}, {t.Iterations} rounds, {t.Cuts} cuts, u {t.MaxDisplacement:0.00}, stress {t.MaxStress:0.0} {t.MaxStressPart}, strain {t.MaxPlasticStrain:P3} {t.MaxStrainPart}, bolt {t.MaxBoltTension / 1e3:0.0} / {t.MaxBoltShear / 1e3:0.0} kN");
        foreach (var b in r.Bolts) _out.WriteLine($"{r.Model.BoltName(b)}: N {b.Axial / 1e3:0.0} Vy {b.ShearX / 1e3:0.0} Vz {b.ShearY / 1e3:0.0}");
        foreach (var (name, b, c) in r.BoltChecks) _out.WriteLine($"FEM bolt check, {name}: {c.Utilization:P1} ({r.Model.BoltName(b)})");
        foreach (var part in r.Model.Parts)
        {
            var ids = r.Model.Mesh.InSet(part.Set).Select(e => e.Id).ToList();
            _out.WriteLine($"{part.Name,-26} {part.Size,-22} stress {ids.Max(i => r.Stress[i]):0.0}, strain {ids.Max(i => r.PlasticStrain[i]):P3}");
        }
        double press = r.Contact().Sum(c => c.Force), pull = r.Bolts.Sum(b => b.Axial);
        _out.WriteLine($"contact {press / 1e3:0.0} kN at z {r.Contact().Sum(c => c.Force * c.At.Z) / press:0.0}, bolts {pull / 1e3:0.0} kN, moment at the bolted face {(r.Contact().Sum(c => c.Force * c.At.Z) - r.Bolts.Sum(b => b.Axial * b.Y)) / 1e6:0.00} kNm");
        Assert.InRange(r.EquilibriumError, -0.02, 0.02);
        Assert.InRange(r.Bolts.Sum(b => b.ShearY) / 1e3 / (93.007 * times * r.LoadFactor), -1.05, 1.05);
        Assert.InRange((press - pull) / Math.Max(press, 1e3), -0.05, 0.05);
    }
}
