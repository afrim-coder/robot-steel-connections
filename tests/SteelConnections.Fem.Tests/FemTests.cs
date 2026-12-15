using System.IO;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;
using SteelConnections.Core.Sections;
using SteelConnections.Fem;
using Xunit;

namespace SteelConnections.Fem.Tests;

public class FemTests
{
    private static readonly CapPlateMembers Node22 = new(
        new ISection("HEA 200", 190, 200, 6.5, 10, 18), SteelGrade.S355,
        new RhsSection("SHS 100x100x12.5", 100, 100, 12.5), SteelGrade.S355);

    private static readonly CapPlateGeometry Proposed = new(10, 210, 200, SteelGrade.S355,
        BoltSize.Get("M16"), BoltGrade.G8_8, P: 150, G: 140, ColumnWeldThroat: 8,
        Stiffeners: new BearingStiffenerPair(90, 15, 25), StiffenerWeldThroat: 5);

    [Fact]
    public void Parts_are_joined_where_they_are_welded_and_only_touch_elsewhere()
    {
        var m = CapPlateMesher.Build(Node22, Proposed).Mesh;
        System.Collections.Generic.HashSet<int> Of(string set) => m.InSet(set).SelectMany(e => e.Nodes).ToHashSet();
        Assert.True(m.InSet("CONTACT").Count() > 100);
        Assert.True(Of("PLATE").Overlaps(Of("COLWALL")));
        foreach (var set in new[] { "BFLANGE", "TFLANGE", "STIFF" }) Assert.True(Of("WEB").Overlaps(Of(set)));
        Assert.False(Of("PLATE").Overlaps(Of("BFLANGE")));
        foreach (var bolt in new[] { "BOLT1", "BOLT2", "BOLT3", "BOLT4" }) Assert.True(Of(bolt).Overlaps(Of("HEADS")));
    }

    [Fact]
    public void Parts_have_their_real_volume()
    {
        var m = CapPlateMesher.Build(Node22, Proposed).Mesh;
        double Volume(string set) => m.InSet(set).Sum(e => { var d = m.Nodes[e.Nodes[6]] - m.Nodes[e.Nodes[0]]; return d.X * d.Y * d.Z; });
        Assert.All(m.Elements.Where(e => e.Kind == ElementKind.Solid8), e => { var d = m.Nodes[e.Nodes[6]] - m.Nodes[e.Nodes[0]]; Assert.True(d.X > 0 && d.Y > 0 && d.Z > 0); });
        Assert.Equal(760 * 200 * 10, Volume("TFLANGE"), 0);
        Assert.Equal(760 * 6.5 * 170, Volume("WEB"), 0);
        Assert.Equal(2 * 90 * 15 * 170, Volume("STIFF"), 0);
        Assert.Equal((100 * 100 - 75 * 75) * 200, Volume("COLWALL"), 0);
        Assert.Equal(157 * 20, Volume("BOLT1"), 0);
        Assert.InRange(Volume("PLATE") / ((210 * 200 - 4 * 157) * 10), 0.999, 1.001);
    }

    [Fact]
    public void Deck_contains_all_keywords()
    {
        var r = CapPlateMesher.Build(Node22, Proposed);
        var mat = new FemMaterials(SteelGrade.S355, 10, SteelGrade.S355, 10, SteelGrade.S355, 12.5);
        var deck = CalculixDeck.Write(r, mat, new FemLoadCase("test", NodalLoad.Zero, new NodalLoad(0, 0, -100e3, 0, 0, 0)));
        foreach (var k in new[] { "*NODE", "TYPE=C3D8I", "TYPE=GAPUNI", "*PLASTIC", "*GAP", "*STATIC", "*CLOAD", "PEEQ" })
            Assert.Contains(k, deck);
    }

    [Fact]
    public void End_forces_add_up_to_the_given_force_and_moment()
    {
        var r = CapPlateMesher.Build(Node22, Proposed);
        var load = new NodalLoad(1e3, 2e3, -3e4, 4e5, 5e7, 6e5);
        var f = CalculixDeck.EndForces(r.Mesh, "BEAM_NEG", load);
        var o = r.Mesh.Ends["BEAM_NEG"].Centre;
        Assert.Equal(load.Fx, f.Sum(i => i.Force.X), 3);
        Assert.Equal(load.Fy, f.Sum(i => i.Force.Y), 3);
        Assert.Equal(load.Fz, f.Sum(i => i.Force.Z), 3);
        var moment = f.Aggregate(default(Vec3), (sum, i) => sum + (r.Mesh.Nodes[i.Node] - o).Cross(i.Force));
        Assert.Equal(load.Mx, moment.X, 1);
        Assert.Equal(load.My, moment.Y, 1);
        Assert.Equal(load.Mz, moment.Z, 1);
    }

    [Fact]
    public void Frd_parser_reads_nodes_and_blocks()
    {
        const string frd =
            "    2C                             2                                     1\n" +
            " -1         1 0.00000E+00 0.00000E+00 0.00000E+00\n" +
            " -1         2 1.00000E+01 0.00000E+00 0.00000E+00\n" +
            " -3\n" +
            "  100CL  101 1.000000000           2                     0    1           1\n" +
            " -4  DISP        4    1\n" +
            " -5  D1          1    2    1    0\n" +
            " -1         1 0.00000E+00 0.00000E+00 0.00000E+00\n" +
            " -1         2 3.00000E-01 0.00000E+00-4.00000E-01\n" +
            " -3\n";
        var r = FrdResults.Parse(new StringReader(frd));
        Assert.Equal(2, r.Nodes.Count);
        Assert.Equal(10.0, r.Nodes[2].X);
        Assert.Equal(-0.4, r.Blocks["DISP"][2][2], 6);
    }

    [Fact]
    public void Dat_parser_keeps_last_time()
    {
        const string dat =
            " equivalent plastic strain (elem, integ.pnt.,pe)for set SHELLS and time  0.5000000E+00\n\n" +
            "        1   1  1.0E-03\n\n" +
            " equivalent plastic strain (elem, integ.pnt.,pe)for set SHELLS and time  0.1000000E+01\n\n" +
            "        1   1  2.0E-03\n        2   1  4.0E-03\n";
        var r = DatResults.Parse(new StringReader(dat));
        var rows = r.Get("equivalent plastic strain", "SHELLS");
        Assert.Equal(2, rows.Count);
        Assert.Equal(0.004, rows.Max(x => x[2]), 6);
    }

    [Fact]
    public void Von_mises_uniaxial() => Assert.Equal(355, FrdResults.VonMises(new double[] { 355, 0, 0, 0, 0, 0 }), 6);
}
