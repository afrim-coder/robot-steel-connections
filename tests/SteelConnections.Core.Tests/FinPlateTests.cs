using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.FinPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class FinPlateTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private static readonly ISection HEA200 = new("HEA 200", 190, 200, 6.5, 10, 18);
    private static readonly ISection IPE300 = new("IPE 300", 300, 150, 7.1, 10.7, 15);
    private static readonly FinPlateMembers SameDepth = new(HEA200, SteelGrade.S355, HEA200, SteelGrade.S355);

    [Fact]
    public void Fin_plate_gross_shear_hand_calc()
    {
        // 2 × M20, p1 = 55, e1 = 30 → hp = 115; 115·10·355/(1.27·√3·1.0) = 185.6 kN
        var g = new FinPlateGeometry(10, SteelGrade.S355, BoltSize.Get("M20"), BoltGrade.G8_8, 2, 55, 60, 30, 10, 35, 35, 5, 30, 30, 85);
        var r = FinPlateChecks.Run(SameDepth, g, new FinPlateForces("x", 100e3), NL).Single(c => c.Name == "Fin plate, gross shear");
        Assert.Equal(185_588, r.Rd, 100.0);
    }

    [Fact]
    public void Node20_double_notched_HEA200_cannot_carry_188kN()
    {
        // Papentorenvest node 20: V = 188.6 kN. Remaining web after two 30 mm notches = 130 mm:
        // 130 · 6.5 · 355 / √3 = 173.2 kN < 188.6 kN, so no fin plate can work without changing the detail.
        var d = FinPlateDesigner.Design(SameDepth, new[] { new FinPlateForces("2: ULS 1.35 DL1", 188.6e3) }, NL);
        Assert.False(d.Passes);
        var web = d.Outcome.Governing.Single(c => c.Name == "Secondary web, gross shear");
        Assert.Equal(173_200, web.Rd, 200.0);
        Assert.False(web.Passes);
    }

    [Fact]
    public void Deeper_primary_lets_a_fin_plate_work()
    {
        var mem = new FinPlateMembers(IPE300, SteelGrade.S355, HEA200, SteelGrade.S355);
        var d = FinPlateDesigner.Design(mem, new[] { new FinPlateForces("x", 120e3) }, NL);
        Assert.True(d.Passes, d.Outcome.Critical?.ToString());
    }
}
