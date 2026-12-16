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
        var d = PlatformTDesigner.Design(Mem, new[] { new HeaderPlateForces("ULS", 60e3) }, NationalAnnex.Netherlands);
        Assert.True(d.Passes || d.Outcome.Governing.Where(x => !x.Passes).All(PlatformTDesigner.IsMemberCheck),
            string.Join("\n", d.Detailing.Concat(d.Outcome.Governing).Where(x => !x.Passes).Select(x => x.Name)));
        var heavy = PlatformTDesigner.Verify(Mem, d.Geometry, new[] { new HeaderPlateForces("ULS", 600e3) }, NationalAnnex.Netherlands);
        Assert.False(heavy.Outcome.AllPass);
    }
}
