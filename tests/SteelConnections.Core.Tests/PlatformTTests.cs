using System;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Connections.PlatformT;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class PlatformTTests
{
    static readonly ISection Hea200 = new("HEA200", 190, 200, 6.5, 10, 18);
    static readonly PlatformTMembers Mem = new(Hea200, SteelGrade.S355, Hea200, SteelGrade.S355);

    [Fact]
    public void Starting_sizes_clear_the_primary_flange_without_a_notch()
    {
        var d = PlatformTDesigner.Design(Mem, Array.Empty<HeaderPlateForces>(), NationalAnnex.Netherlands);
        Assert.True(d.Detailing.All(x => x.Passes), string.Join("\n", d.Detailing.Where(x => !x.Passes).Select(x => x.Name + " " + x.Substitution)));
        Assert.Equal(0, d.Geometry.EndPlate.NotchTop);
    }

    [Fact]
    public void Moderate_shear_passes_and_heavy_shear_fails()
    {
        var d = PlatformTDesigner.Design(Mem, new[] { new HeaderPlateForces("ULS", 50e3) }, NationalAnnex.Netherlands);
        Assert.True(d.Passes || d.Outcome.Governing.Where(x => !x.Passes).All(PlatformTDesigner.IsMemberCheck),
            string.Join("\n", d.Detailing.Concat(d.Outcome.Governing).Where(x => !x.Passes).Select(x => x.Name)));
        var heavy = PlatformTDesigner.Verify(Mem, d.Geometry, new[] { new HeaderPlateForces("ULS", 600e3) }, NationalAnnex.Netherlands);
        Assert.False(heavy.Outcome.AllPass);
    }

    [Fact]
    public void Full_depth_end_plate_is_welded_to_the_beam_flanges_and_the_T_flange_has_its_own_size()
    {
        var d = PlatformTDesigner.Design(Mem, new[] { new HeaderPlateForces("ULS", 50e3) }, NationalAnnex.Netherlands);
        Assert.True(d.Geometry.SecondaryFlangeWeldThroat > 0);
        Assert.Contains(d.Outcome.Governing, c => c.Name.StartsWith("Beam flanges to end plate welds"));
        // a T flange shorter than the end plate, still holding the bolts
        var ep = d.Geometry.EndPlate;
        double th = (ep.Rows - 1) * ep.P1 + 2 * Math.Ceiling(1.5 * ep.Bolt.D0);
        var g = d.Geometry with { TFlangeHeight = th, TFlangeTopFromPlateTop = null, TFlangeWeldThroat = 0 };
        var v = PlatformTDesigner.Verify(Mem, g, new[] { new HeaderPlateForces("ULS", 50e3) }, NationalAnnex.Netherlands);
        Assert.True(v.Detailing.Where(x => x.Name.StartsWith("Detailing: T flange")).All(x => x.Passes));
        Assert.Equal(th, g.TH);
    }

    [Fact]
    public void Default_welds_both_plates_to_the_beam_flanges_in_the_step()
    {
        var d = PlatformTDesigner.Design(Mem, new[] { new HeaderPlateForces("ULS", 50e3) }, NationalAnnex.Netherlands);
        var g = d.Geometry;
        Assert.True(g.TFlangeWeldedToPrimaryFlanges);
        Assert.Equal((Hea200.B - Hea200.Tw) / 2, g.StemLength, 3);
        Assert.Equal(180, g.TH, 3);
        Assert.Equal(180, g.Height, 3);
        Assert.Equal(FlangeWeldSide.Outside, g.TFlangeWeldSideTop(Hea200));
        Assert.Equal(FlangeWeldSide.Outside, g.TFlangeWeldSideBottom(Hea200));
        Assert.Equal(FlangeWeldSide.Outside, g.EndPlateWeldSideTop(Hea200));
        Assert.Equal(FlangeWeldSide.Outside, g.EndPlateWeldSideBottom(Hea200));
        Assert.True(d.Detailing.All(x => x.Passes), string.Join("\n", d.Detailing.Where(x => !x.Passes).Select(x => x.Name + " " + x.Substitution)));
    }
}
