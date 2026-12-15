using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class CapPlateBeamEndTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private static readonly ISection HEA200 = new("HEA 200", 190, 200, 6.5, 10, 18);
    private static readonly CapPlateMembers Node14 = new(HEA200, SteelGrade.S355,
        new RhsSection("SHS 100x100x12.5", 100, 100, 12.5), SteelGrade.S355);

    [Fact]
    public void Web_type_c_hand_calc()
    {
        // ss = 130, c = 35: kF = 6 (capped), ℓe = min(441, 165) = 165, ℓy = 225.5, λF = 0.533, χF = 0.938 → 488.1 kN
        var r = WebTransverseForce.ResistanceNearEnd(HEA200, 355, 355, 130, 35, 0, NL);
        Assert.Equal(488_117, r.Rd, 50.0);
    }

    [Fact]
    public void Node14_beam_end_design_passes()
    {
        // Papentorenvest node 14, ULS 1.35 DL1: N = -141.6 kN, beam V = 141.6 kN, M = 1.4 kNm
        var f = new CapPlateForces("2: ULS 1.35 DL1", -141.6e3, 0, 0, 1.4e6, 0, MBeam: 1.4e6, VBeam: 141.6e3);
        var d = CapPlateDesigner.Design(Node14, new[] { f }, NL, beamEndDistance: 120);
        Assert.True(d.ConnectionPasses, d.CriticalConnectionCheck?.ToString());
        Assert.Contains(d.Outcome.Governing, c => c.Name.StartsWith("Beam web at beam end") || c.Name.StartsWith("Web stiffeners"));
        Assert.Equal(120, d.Geometry.BeamEndDistance);
    }
}

public class StackedColumnTests
{
    [Fact]
    public void Web_type_b_hand_calc()
    {
        // HEA 200, ss = 130: kF = 3.5, Fcr = 0.9·3.5·210000·6.5³/170 = 1068.6 kN, m1 = 30.77, m2 = 5.78,
        // ℓy = 130 + 20(1 + √36.55) = 270.9, λF = √(270.9·6.5·355/1 068 614) = 0.7646, χF = 0.654, FRd = 408.7 kN
        var s = new SteelConnections.Core.Sections.ISection("HEA 200", 190, 200, 6.5, 10, 18);
        var r = SteelConnections.Core.Members.WebTransverseForce.ResistanceThroughWeb(s, 355, 355, 130, 0,
            SteelConnections.Core.Codes.NationalAnnex.Netherlands);
        Assert.Equal(408_700, r.Rd, 1500.0);
    }
}
