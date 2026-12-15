using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.BasePlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class BasePlateTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private static readonly BasePlateMembers Shs100 = new(new RhsSection("SHS 100x100x12.5", 100, 100, 12.5), SteelGrade.S355);
    // Papentorenvest node 21: N = -489.8 kN, V = 2.2 kN
    private static readonly BasePlateForces Node21 = new("2: ULS 1.35 DL1", -489.8e3, 2.2e3, 0);

    [Fact]
    public void Bearing_strength_C20_25_alpha_1()
    {
        var g = new BasePlateGeometry(20, 220, 220, SteelGrade.S355, BoltSize.Get("M16"), BoltGrade.G4_6, 160, 160, 6, Concrete.C20_25);
        // fjd = 2/3 · 1.0 · 20/1.5 = 8.889 N/mm²
        Assert.Equal(8.889, BasePlateChecks.BearingStrength(g).Fjd, 3);
    }

    [Fact]
    public void Compression_hand_calc_tp20()
    {
        var g = new BasePlateGeometry(20, 220, 220, SteelGrade.S355, BoltSize.Get("M16"), BoltGrade.G4_6, 160, 160, 6, Concrete.C20_25);
        // c = 20·√(355/(3·8.889)) = 72.98 mm → outer = min(100+146, 220) = 220; inner = max(0, 75 − 146) = 0
        // Aeff = 220² = 48 400 mm² → Nc,Rd = 430.2 kN
        var r = BasePlateChecks.Run(Shs100, g, Node21, NL).Single(c => c.Name.StartsWith("Base plate in compression"));
        Assert.Equal(430.2e3, r.Rd, 200.0);
        Assert.False(r.Passes); // 489.8 > 430.2
    }

    [Fact]
    public void Design_node21_passes()
    {
        var d = BasePlateDesigner.Design(Shs100, new[] { Node21 }, NL);
        Assert.True(d.Passes, d.Outcome.Critical?.ToString());
    }
}
