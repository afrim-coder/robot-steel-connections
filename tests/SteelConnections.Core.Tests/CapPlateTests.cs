using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class CapPlateTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private static readonly ISection HEA200 = new("HEA 200", 190, 200, 6.5, 10, 18);
    private static readonly RhsSection SHS100 = new("SHS 100x100x12.5", 100, 100, 12.5);
    private static readonly CapPlateMembers Node22 = new(HEA200, SteelGrade.S355, SHS100, SteelGrade.S355);

    // Papentorenvest node 22, ULS 1.35 DL1 (forces read from Robot, N and N·mm).
    private static readonly CapPlateForces Combo2 =
        new("2: ULS 1.35 DL1", NColumn: -488.4e3, Vx: 2.2e3, Vy: 0, MAboutY: 6.7e6, MAboutX: 0, MBeam: 182.5e6, VBeam: 278.2e3);

    [Fact] public void HEA200_plastic_modulus_matches_tables() =>
        Assert.Equal(429.5e3, HEA200.WplY, 50.0);   // tables: 429.5 cm³

    [Fact] public void HEA200_web_transverse_resistance_hand_calc()
    {
        // ss = 100 + 2·20 = 140 mm; λF = 0.595, χF = 0.841, FRd = 544.9 kN (hand calc, EN 1993-1-5 §6)
        var r = WebTransverseForce.Resistance(HEA200, 355, 355, 140, 0, NL);
        Assert.Equal(544_851, r.Rd, 0);
    }

    [Fact] public void Node22_unstiffened_web_fails_interaction_with_beam_moment()
    {
        var g = new CapPlateGeometry(20, 260, 200, SteelGrade.S355, BoltSize.Get("M20"), BoltGrade.G8_8,
            P: 190, G: 120, ColumnWeldThroat: 6);
        var d = CapPlateDesigner.Verify(Node22, g, new[] { Combo2 }, NL);
        var inter = d.Outcome.Governing.Single(c => c.Name.StartsWith("Beam web, transverse force + bending"));
        Assert.False(inter.Passes);              // 0.896 + 0.8·1.197 = 1.85 > 1.4
        Assert.False(d.BeamMemberPasses);        // 182.5 kNm > 152.5 kNm
    }

    [Fact] public void Node22_beam_moment_resistance_reduced_for_shear()
    {
        // V/Vpl = 278.2/370.6 = 0.751 → ρ = 0.251 → My,V,Rd = 148.3 kNm (hand calc)
        var g = new CapPlateGeometry(20, 260, 200, SteelGrade.S355, BoltSize.Get("M20"), BoltGrade.G8_8,
            P: 190, G: 120, ColumnWeldThroat: 6);
        var beam = CapPlateChecks.Run(Node22, g, Combo2, NL).Single(c => c.Name.StartsWith("Beam bending"));
        Assert.Equal(148.28e6, beam.Rd, 0.05e6);
    }

    [Fact] public void Node22_design_finds_passing_connection_with_stiffeners()
    {
        var d = CapPlateDesigner.Design(Node22, new[] { Combo2 }, NL);
        Assert.True(d.ConnectionPasses, d.CriticalConnectionCheck?.ToString());
        Assert.NotNull(d.Geometry.Stiffeners);
        Assert.Equal("2: ULS 1.35 DL1", d.Outcome.Governing[0].GoverningCombination);
    }
}
