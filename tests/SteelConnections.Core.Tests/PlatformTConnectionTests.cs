using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.Cleat;
using SteelConnections.Core.Connections.PlatformT;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>Platform T and clip angle as the window uses them.</summary>
public class PlatformTConnectionTests
{
    private static readonly NationalAnnex Nl = NationalAnnex.Netherlands;

    /// <summary>Beam 21 ends against beam 18 with this shear, both HEA 200.</summary>
    private static JointInfo Joint(double v)
    {
        var node = ConnectionTypeTests.Node20();
        return node with { Members = node.Members.Select(m => m.Bar == 21 ? m with { Forces = new[] { ForceSet.FromKiloNewtons(m.Forces[0].CaseName, 0, 0, -v, 0, 0, 0) } } : m).ToArray() };
    }
    private static ConnectionDesign Design(string type, double v) => ConnectionTypes.All.First(t => t.Name == type).TryCreate(Joint(v), out _)!.Design(Nl);

    [Fact]
    public void The_plates_are_as_high_as_the_beam_and_the_stem_fills_the_main_beam()
    {
        var d = Design("Platform T", 93);
        var g = ((PlatformTSizes)d.Geometry).Geometry;
        Assert.True(d.Passes);
        Assert.Equal((190.0, 0.0, 170.0, true, 0.0), (g.EndPlate.Hp, g.EndPlate.PlateTopFromBeamTop, g.StemH, g.StemWeldedToFlanges, g.EndPlate.NotchTop));
        Assert.False(Design("Platform T", 400).Passes);
    }

    [Fact]
    public void The_heights_can_be_changed()
    {
        var d = Design("Platform T", 40);
        var v = d.Case.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        (v["hp"], v["top"]) = (120.0, 35.0);
        var lower = ((PlatformTSizes)d.Case.Geometry(v)).Geometry;
        Assert.Equal((120.0, 170.0), (lower.EndPlate.Hp, lower.StemH));   // the stem goes on up to the flanges
        Assert.Equal(lower.EndPlate.E1 * 2 + lower.EndPlate.P1, lower.EndPlate.Hp);
        Assert.True(d.Case.Verify(d.Case.Geometry(v), Nl).Passes);
        (v["full"], v["hs"]) = (false, 110.0);
        var g = ((PlatformTSizes)d.Case.Geometry(v)).Geometry;
        Assert.Equal((110.0, false), (g.StemH, g.StemWeldedToFlanges));
        v["hp"] = 250.0;
        Assert.Contains(d.Case.Verify(d.Case.Geometry(v), Nl).Detailing, c => !c.Passes && c.Name.Contains("within the beam depth"));
    }

    [Fact]
    public void A_T_cut_from_a_section_takes_its_thicknesses_and_must_be_big_enough()
    {
        var d = Design("Platform T", 40);
        var v = d.Case.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        Assert.Equal(d.Geometry, d.Case.Geometry(v));
        (v["built"], v["section"]) = (false, "IPE 300");
        var g = (PlatformTSizes)d.Case.Geometry(v);
        Assert.Equal((10.7, 7.1, 0.0), (g.Geometry.TFlange, g.Geometry.StemThickness, g.Geometry.FlangeToStemWeldThroat));
        Assert.Equal(g, d.Case.Geometry(d.Case.Fields(g).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!)));
        Assert.Contains(d.Case.Verify(g with { CutFrom = PlatformTSizes.Sections.First(s => s.Name == "HEB 160") }, Nl).Detailing, c => !c.Passes && c.Name.Contains("stem fits"));
    }

    [Fact]
    public void Clip_angles_get_a_web_doubler_when_the_notched_web_is_too_thin()
    {
        var d = Design("Clip angle", 93);
        Assert.True(d.Passes);
        Assert.True(((AngleCleatGeometry)d.Geometry).WebDoublerThickness > 0);
    }

    [Fact]
    public void Clip_angles_fit_a_column_flange_on_one_side_only()
    {
        var type = new AngleCleatType();
        var c = type.TryCreate(EndPlateConnectionTests.Joint(false, new EndPlateConnectionTests.Load(0, 60)), out _)!;
        var d = c.Design(Nl);
        Assert.True(((AngleCleatGeometry)d.Geometry).SupportIsColumnFlange);
        Assert.DoesNotContain(c.Slots, s => s.Key.StartsWith("cut:"));
        Assert.Null(type.TryCreate(EndPlateConnectionTests.Joint(true, new EndPlateConnectionTests.Load(0, 60, 0, 60)), out string why));
        Assert.Contains("both sides", why);
    }
}
