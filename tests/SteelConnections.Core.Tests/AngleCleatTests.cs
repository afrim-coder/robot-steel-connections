using System;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.Cleat;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class AngleCleatTests
{
    static readonly ISection Hea200 = new("HEA200", 190, 200, 6.5, 10, 18);
    static readonly AngleCleatMembers Mem = new(Hea200, SteelGrade.S355, Hea200, SteelGrade.S355);

    [Fact]
    public void Starting_sizes_meet_detailing_rules()
    {
        var d = AngleCleatDesigner.Design(Mem, Array.Empty<AngleCleatForces>(), NationalAnnex.Netherlands);
        Assert.True(d.Detailing.All(x => x.Passes), string.Join("\n", d.Detailing.Where(x => !x.Passes).Select(x => x.Name + " " + x.Substitution)));
        Assert.True(d.Geometry.Rows >= 2);
    }

    [Fact]
    public void Moderate_shear_passes_and_capacity_drops_with_load()
    {
        var d = AngleCleatDesigner.Design(Mem, new[] { new AngleCleatForces("ULS", 80e3) }, NationalAnnex.Netherlands);
        Assert.True(d.Passes, string.Join("\n", d.Detailing.Concat(d.Outcome.Governing).Where(x => !x.Passes).Select(x => x.Name)));
        var heavy = AngleCleatDesigner.Verify(Mem, d.Geometry, new[] { new AngleCleatForces("ULS", 400e3) }, NationalAnnex.Netherlands);
        Assert.False(heavy.Passes);
    }
}
