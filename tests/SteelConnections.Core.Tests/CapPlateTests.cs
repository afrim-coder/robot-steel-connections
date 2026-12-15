using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Components;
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

    [Fact] public void Bolt_tension_includes_prying_hand_calc()
    {
        // Ft = 6.7e6 / (2 · 150) = 22.33 kN. Flange: m = (140 − 6.5)/2 − 0.8 · 18 = 52.35, n = min(30, 65.4) = 30 mm
        // Q = 22.33 · 3 · 52.35² / (2 · 30 · (3 · 52.35 + 30)) = 16.36 kN, so the bolt gets 38.70 kN
        // (FEM for 22.2 kN per bolt of pure uplift: 38.4 kN with fitted bolts, 37.3 kN with loose ones)
        var g = new CapPlateGeometry(10, 210, 200, SteelGrade.S355, BoltSize.Get("M16"), BoltGrade.G8_8,
            P: 150, G: 140, ColumnWeldThroat: 8, Stiffeners: new BearingStiffenerPair(90, 15, 25), StiffenerWeldThroat: 5);
        var r = CapPlateChecks.Run(Node22, g, Combo2, NL).ToList();
        Assert.Equal(38.70e3, r.Single(c => c.Name.StartsWith("Bolt tension")).Ed, 20.0);
        Assert.Equal(550 / 60288.0 + 38.70e3 / (1.4 * 90432), r.Single(c => c.Name.StartsWith("Bolt shear + tension")).Ed, 0.001);
        Assert.Equal(44.67e3, r.Single(c => c.Name.StartsWith("Beam flange in bending")).Ed, 20.0);   // T-stub: without Q
    }

    [Fact] public void Prying_hand_calc_before_and_after_the_hinge_at_the_web()
    {
        // ℓeff = 200, t = 10, fy = 355: Mpl = 1.775 kNm; m = 40, n = 30
        // 40 kN: Q = 40 · 3 · 1600 / (60 · 150) = 21.33 kN, web moment 40 · 40 − 21.33 · 30 = 0.96 kNm < Mpl
        Assert.Equal(21.333e3, TStub.Prying(40e3, 200, 10, 355, 40, 30, NL), 1.0);
        // 80 kN: the elastic web moment would be 1.92 kNm > Mpl, so Q = (80 · 40 − 1775) / 30 = 47.5 kN
        Assert.Equal(47.5e3, TStub.Prying(80e3, 200, 10, 355, 40, 30, NL), 1.0);
        Assert.Equal(0, TStub.Prying(0, 200, 10, 355, 40, 30, NL));
    }

    [Fact] public void Node22_design_finds_passing_connection_with_stiffeners()
    {
        var d = CapPlateDesigner.Design(Node22, new[] { Combo2 }, NL);
        Assert.True(d.ConnectionPasses, d.CriticalConnectionCheck?.ToString());
        Assert.NotNull(d.Geometry.Stiffeners);
        Assert.Equal("2: ULS 1.35 DL1", d.Outcome.Governing[0].GoverningCombination);
    }
}
