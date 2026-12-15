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
    public void Mesh_has_bolts_contact_and_rigid_bodies()
    {
        var r = CapPlateMesher.Build(Node22, Proposed);
        Assert.Equal(4, r.Bolts.Count);
        Assert.Equal(4, r.Mesh.InSet("BOLTS").Count());
        Assert.True(r.Mesh.InSet("CONTACT").Count() > 100);
        Assert.True(r.Mesh.InSet("STIFF").Any());
        Assert.Equal(3, r.Mesh.RigidBodies.Count);
        Assert.All(r.Mesh.RigidBodies, rb => Assert.NotEmpty(rb.Nodes));
        // column walls share nodes with the cap plate (welded): every wall-top node must be a plate node
        double zP = -Proposed.Tp / 2;
        var plateNodes = r.Mesh.InSet("PLATE").SelectMany(e => e.Nodes).ToHashSet();
        var wallTop = r.Mesh.InSet("COLWALL").SelectMany(e => e.Nodes)
            .Where(n => System.Math.Abs(r.Mesh.Nodes[n].Z - zP) < 1e-6).Distinct().ToList();
        Assert.NotEmpty(wallTop);
        Assert.All(wallTop, n => Assert.Contains(n, plateNodes));
        // web shares nodes with both flanges
        var web = r.Mesh.InSet("WEB").SelectMany(e => e.Nodes).ToHashSet();
        Assert.Contains(r.Mesh.InSet("BFLANGE").SelectMany(e => e.Nodes), web.Contains);
    }

    [Fact]
    public void Deck_contains_all_keywords()
    {
        var r = CapPlateMesher.Build(Node22, Proposed);
        var mat = new FemMaterials(SteelGrade.S355, 10, SteelGrade.S355, 10, SteelGrade.S355, 12.5, System.Math.Sqrt(157 / System.Math.PI));
        var deck = CalculixDeck.Write(r, mat, new FemLoadCase("test", NodalLoad.Zero, new NodalLoad(0, 0, -100e3, 0, 0, 0)));
        foreach (var k in new[] { "*NODE", "TYPE=S4", "TYPE=B31", "TYPE=GAPUNI", "*RIGID BODY", "*PLASTIC", "*GAP", "*STATIC", "*CLOAD", "PEEQ" })
            Assert.Contains(k, deck);
        Assert.Contains("BEAMREF_POS, 3, -1E+05", deck);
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
