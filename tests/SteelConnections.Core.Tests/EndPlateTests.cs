using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.EndPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>
/// Worked example: Weynand, "Design of structural steel joints", Eurocodes workshop Brussels 2014 (project files):
/// IPE220 to HEB140, S235, flush end plate 240×140×15 (u = 10 above and below), 4 M16 8.8, w = 80, rows 60 / 180 from
/// the plate top, af = 5, aw = 3, γM0 = γM1 = 1.0, γM2 = 1.25. Result: Mj,Rd = 22.91 kNm (column flange in bending,
/// 138.5 kN), Sj,ini = 6234 kNm/rad (with α = 5.5 read from the chart; the curve fit gives 5.4).
/// </summary>
public class EndPlateTests
{
    static readonly ISection Ipe220 = new("IPE220", 220, 110, 5.9, 9.2, 12);
    static readonly ISection Heb140 = new("HEB140", 140, 140, 7, 12, 12);

    static (EndPlateMembers, EndPlateGeometry) Example() => (
        new EndPlateMembers(Ipe220, SteelGrade.S235, Heb140, SteelGrade.S235, 6000),
        new EndPlateGeometry(15, 140, 10, 10, SteelGrade.S235, BoltSize.Get("M16"), BoltGrade.G8_8, 80,
            new List<double> { 50, 170 }, 5, 3));

    [Fact]
    public void Alpha_matches_figure_6_11_example()
    {
        Assert.InRange(EndPlateChecks.Alpha(0.53, 0.55), 5.3, 5.6);
    }

    [Fact]
    public void Weynand_example_moment_resistance_and_stiffness()
    {
        var (mem, g) = Example();
        var cap = EndPlateChecks.Capacity(mem, g, new EndPlateForces("ULS", 20e6, 50e3, 0), NationalAnnex.Recommended);
        Assert.Equal(22.91e6, cap.MjRd, 0.25e6);
        Assert.Equal(165.4, cap.Z, 0.5);
        Assert.Equal(138.5e3, cap.Rows[0].Ft, 1.0e3);
        Assert.StartsWith("column flange", cap.Rows[0].LimitedBy);
        Assert.Equal(159.7e3, cap.VwpRd, 0.5e3);
        Assert.Equal(189.1e3, cap.FcWcRd, 1.0e3);
        Assert.Equal(318.2e3, cap.FcFbRd, 1.0e3);
        Assert.Equal(6234e6, cap.SjIni, 0.04 * 6234e6);   // N·mm/rad; bolt length taken a little shorter than the example
    }

    [Fact]
    public void Designer_finds_a_passing_plate()
    {
        var (mem, _) = Example();
        var d = EndPlateDesigner.Design(mem, new[] { new EndPlateForces("ULS", 18e6, 60e3, 0) }, NationalAnnex.Recommended);
        Assert.True(d.Passes, string.Join("\n", d.Detailing.Concat(d.Outcome.Governing).Where(c => !c.Passes).Select(c => c.Name)));
    }
}
