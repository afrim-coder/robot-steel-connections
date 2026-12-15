using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class CapPlateDrawingTests
{
    private static readonly NationalAnnex NL = NationalAnnex.Netherlands;
    private static readonly CapPlateMembers Members = new(new("HEA 200", 190, 200, 6.5, 10, 18), SteelGrade.S355,
        new RhsSection("SHS 100x100x12.5", 100, 100, 12.5), SteelGrade.S355);
    private static readonly CapPlateForces[] Forces = { new("ULS", -488.4e3, 2.2e3, 0, 6.7e6, 0, 182.5e6, VBeam: 278.2e3) };
    private static CapPlateDesign Design => CapPlateDesigner.Design(Members, Forces, NL);
    private static CapPlateDesign Edit(System.Func<CapPlateGeometry, CapPlateGeometry> change) => CapPlateDesigner.Verify(Members, change(Design.Geometry), Forces, NL);

    [Fact]
    public void Plan_has_four_bolts_at_the_right_places()
    {
        var d = Edit(g => g with { P = 160, G = 120, Bolt = BoltSize.Get("M20") });
        var bolts = CapPlateViews.Plan(d).Primitives.OfType<Circle>().Where(c => c.Radius == 10).Select(c => (System.Math.Abs(c.Centre.X), System.Math.Abs(c.Centre.Y))).ToList();
        Assert.Equal(4, bolts.Count);
        Assert.All(bolts, b => Assert.Equal((80.0, 60.0), b));
    }

    [Fact]
    public void Failing_parts_are_marked_and_the_beam_member_check_is_not()
    {
        Assert.False(Design.BeamMemberPasses);
        Assert.Equal(CapPlatePart.None, CapPlateParts.Failing(Design));
        Assert.True(CapPlateParts.Failing(Edit(g => g with { G = 190 })).HasFlag(CapPlatePart.Bolts));            // too close to the flange edge
        Assert.Equal(CapPlatePart.ColumnWeld, CapPlateParts.Failing(Edit(g => g with { ColumnWeldThroat = 4 })));
        Assert.Contains(CapPlateViews.Plan(Edit(g => g with { G = 190 })).Primitives.OfType<Circle>(), c => c.Fill == Tone.Fail);
    }

    [Fact]
    public void Every_check_belongs_to_a_part()
    {
        foreach (var d in new[] { Design, Edit(g => g with { Stiffeners = null }) })
            foreach (var c in d.Detailing.Concat(d.Outcome.Governing))
                Assert.True(CapPlateParts.For(c.Name) != CapPlatePart.None, c.Name);
    }

    [Fact]
    public void Three_d_view_works_from_every_side()
    {
        for (int yaw = 0; yaw < 360; yaw += 45)
            foreach (int pitch in new[] { -85, 0, 85 })
            {
                var v = CapPlate3D.Create(Design, yaw, pitch);
                Assert.InRange(v.Primitives.Count, 100, 20000);
                Assert.InRange(v.MaxX - v.MinX, 150, 1000);
            }
    }
}
