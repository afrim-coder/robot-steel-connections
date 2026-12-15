using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Welds;
using Xunit;

namespace SteelConnections.Core.Tests;

// Expected values are hand calculations to EN 1993-1-8 Table 3.4 / §4.5.3.3 with NL partial factors.
public class BoltAndWeldTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private readonly BoltResistance _m20 = new(BoltSize.Get("M20"), BoltGrade.G8_8, NL);

    [Fact] public void Shear_M20_88_threaded() =>
        Assert.Equal(94_080, _m20.Shear(0).Rd, 0);

    [Fact] public void Shear_M20_88_shank() =>
        Assert.Equal(0.6 * 800 * System.Math.PI * 100 / 1.25, _m20.Shear(0, false).Rd, 0);

    [Fact] public void Tension_M20_88() =>
        Assert.Equal(141_120, _m20.Tension(0).Rd, 0);

    [Fact] public void Bearing_M20_end_edge_bolt_10mm_S355()
    {
        var pos = new BoltPosition(true, true, E1: 40, E2: 40, P1: 70, P2: 70);
        Assert.Equal(118_788, _m20.Bearing(0, 10, 490, pos).Rd, 0);
    }

    [Fact] public void Combined_interaction()
    {
        var r = _m20.CombinedShearTension(47_040, 98_784);   // 0.5 + 98784/(1.4·141120) = 1.0
        Assert.Equal(1.0, r.Utilization, 3);
    }

    [Fact] public void Fillet_weld_simplified_S355_a5()
    {
        var w = new FilletWeld(SteelGrade.S355, 10, NL);
        Assert.Equal(1257.3, w.Simplified(0, 5).Rd, 1);   // 490 / (√3 · 0.9 · 1.25) · 5 = 1257.34
    }

    [Theory]
    [InlineData("S355", "S355")]
    [InlineData("S 355", "S355")]
    [InlineData("S355J2", "S355")]
    [InlineData("Metal - Steel 50-355", "S355")]
    [InlineData("S 235", "S235")]
    public void Steel_grade_parses_robot_material_names(string robotName, string expected) =>
        Assert.Equal(expected, SteelGrade.Parse(robotName).Name);

    [Fact] public void Steel_grade_rejects_unknown() =>
        Assert.Throws<System.ArgumentException>(() => SteelGrade.Parse("C30/37"));

    [Fact] public void Steel_thickness_step()
    {
        Assert.Equal(355, SteelGrade.S355.Fy(40));
        Assert.Equal(335, SteelGrade.S355.Fy(41));
    }

    [Fact] public void Selector_keeps_governing_combination_per_check()
    {
        var combos = new[]
        {
            new ForceSet("CO1", 0, 0, 100_000, 0, 50e6, 0),
            new ForceSet("CO2", 0, 0, 200_000, 0, 20e6, 0),
        };
        var outcome = GoverningCaseSelector.Select(combos, f => new[]
        {
            new CheckResult("Shear", "", "", "", f.Vz, 250_000, "N"),
            new CheckResult("Moment", "", "", "", f.My, 60e6, "Nmm"),
        });
        Assert.Equal("CO2", outcome.Governing[0].GoverningCombination);
        Assert.Equal("CO1", outcome.Governing[1].GoverningCombination);
        Assert.Equal("Moment", outcome.Critical!.Name);
        Assert.True(outcome.AllPass);
    }
}
