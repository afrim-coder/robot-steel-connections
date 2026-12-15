using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class HeaderPlateTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private static readonly ISection HEA200 = new("HEA 200", 190, 200, 6.5, 10, 18);
    private static readonly HeaderPlateMembers SameDepth = new(HEA200, SteelGrade.S355, HEA200, SteelGrade.S355);

    [Theory]
    [InlineData(188.6)]   // node 20
    [InlineData(141.6)]   // node 25
    [InlineData(137.3)]   // node 26
    public void Level_HEA200_joints_pass_with_stiffened_notches(double vKN)
    {
        var d = HeaderPlateDesigner.Design(SameDepth, new[] { new HeaderPlateForces("2: ULS 1.35 DL1", vKN * 1e3) }, NL);
        Assert.True(d.Passes, d.Outcome.Critical?.ToString() ?? d.Detailing.OrderByDescending(x => x.Utilization).First().ToString());
        Assert.True(d.Geometry.HasNotchStiffeners);
    }

    [Fact]
    public void Node20_needs_web_doubler_for_notch_shear()
    {
        // 130 · 6.5 · 355 / √3 = 173.2 kN < 188.6 kN → doubler required
        var d = HeaderPlateDesigner.Design(SameDepth, new[] { new HeaderPlateForces("x", 188.6e3) }, NL);
        Assert.True(d.Geometry.WebDoublerThickness > 0);
    }
}
