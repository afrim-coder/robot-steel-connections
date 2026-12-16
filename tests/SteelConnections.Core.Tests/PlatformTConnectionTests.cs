using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.Cleat;
using SteelConnections.Core.Connections.PlatformT;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Saving;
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
    public void The_plates_are_welded_to_the_flanges_and_the_stem_fills_the_main_beam()
    {
        var d = Design("Platform T", 93);
        var g = ((PlatformTSizes)d.Geometry).Geometry;
        Assert.True(d.Passes);
        Assert.Equal((180.0, 5.0, 170.0, true, 0.0), (g.EndPlate.Hp, g.EndPlate.PlateTopFromBeamTop, g.StemH, g.StemWeldedToFlanges, g.EndPlate.NotchTop));
        Assert.False(Design("Platform T", 400).Passes);
    }

    [Fact]
    public void The_heights_can_be_changed()
    {
        var d = Design("Platform T", 40);
        var v = d.Case.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        (v["hp"], v["ptop"], v["th"], v["tt"]) = (120.0, 35.0, 120.0, 35.0);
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
    public void The_flange_of_the_T_has_its_own_size()
    {
        var d = Design("Platform T", 93);
        var v = d.Case.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        (v["th"], v["tb"], v["tt"]) = (130.0, 140.0, 30.0);
        var s = (PlatformTSizes)d.Case.Geometry(v);
        Assert.Equal((180.0, 115.0, 130.0, 140.0, 30.0), (s.Geometry.EndPlate.Hp, s.Geometry.EndPlate.Bp, s.Geometry.TH, s.Geometry.TB, s.FlangeTop));
        double Of(ConnectionDesign x, string name) => x.Governing.First(c => c.Name.StartsWith(name)).Rd;
        var other = d.Case.Verify(s, Nl);
        Assert.Equal(Of(d, "T flange, shear") * 130 / 180, Of(other, "T flange, shear"), 3);
        Assert.Equal(Of(d, "End plate, gross"), Of(other, "End plate, gross"));
        Assert.Equal(d.Governing.Select(c => c.Name).OrderBy(n => n), other.Governing.Select(c => c.Name).OrderBy(n => n));
        (v["th"], v["tb"], v["tt"]) = (80.0, 70.0, 55.0);   // the bolts are too close to its edges
        Assert.Equal(3, d.Case.Verify(d.Case.Geometry(v), Nl).Detailing.Count(c => !c.Passes && c.Name.StartsWith("Detailing: T flange e")));
    }

    [Fact]
    public void The_end_plate_is_welded_to_the_flanges_if_it_covers_them()
    {
        var d = Design("Platform T", 93);
        var v = d.Case.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        Assert.Equal(d.Geometry, d.Case.Geometry(v));
        Assert.True(((PlatformTSizes)d.Geometry).Geometry.EndPlateWeldedToSecondaryFlanges);
        Assert.True(((PlatformTSizes)d.Geometry).Geometry.TFlangeWeldedToPrimaryFlanges);
        (v["hp"], v["ptop"]) = (190.0, 0.0);   // flush: the weld goes to the inside
        var flush = d.Case.Verify(d.Case.Geometry(v), Nl);
        Assert.True(flush.Passes);
        Assert.Contains(flush.Inputs, i => i.Text.Contains("on the inside"));
        (v["hp"], v["ptop"], v["afl"]) = (180.0, 5.0, 5.0);   // too big for the step
        Assert.Contains(d.Case.Verify(d.Case.Geometry(v), Nl).Detailing, c => !c.Passes && c.Name.Contains("end plate to beam top flange weld"));
        (v["hp"], v["ptop"], v["afl"]) = (150.0, 20.0, 3.0);
        var lower = (PlatformTSizes)d.Case.Geometry(v);
        Assert.False(lower.Geometry.EndPlateWeldedToSecondaryFlanges);
        Assert.True(d.Case.Verify(lower, Nl).Passes);
        Assert.Contains(d.Case.Verify(lower, Nl).EarlyWarnings, w => w.Contains("not welded to the flanges of beam 21"));
        Assert.Equal(v["afl"], d.Case.Fields(lower).Single(f => f.Key == "afl").Value);   // and it comes back with a higher plate
    }

    [Fact]
    public void As_a_moment_connection_the_bolts_get_the_moment_of_the_shear_too()
    {
        var hinge = Design("Platform T", 93);
        Assert.Contains(hinge.EarlyWarnings, w => w.Contains("as rigid: 0.0 kNm at the middle of beam 18, which is 10.2 kNm at the bolts"));   // and the connection is a hinge
        Assert.DoesNotContain(hinge.Governing, c => c.Name.StartsWith("Moment resistance"));
        var v = hinge.Case.Fields(hinge.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        Assert.Equal(false, v["moment"]);
        v["moment"] = true;
        var d = hinge.Case.Verify(hinge.Case.Geometry(v), Nl);
        Assert.DoesNotContain(d.EarlyWarnings, w => w.Contains("as rigid"));
        var c = d.Governing.Single(x => x.Name.StartsWith("Moment resistance"));
        var g = ((PlatformTSizes)d.Geometry).Geometry;
        Assert.Equal(93e3 * (6.5 / 2 + g.Eccentricity), c.Ed, 0);   // Robot's moment is zero in this joint
        Assert.True(((PlatformTSizes)hinge.Case.Design(Nl, d.Geometry).Geometry).Geometry.MomentConnection);
    }

    [Theory]
    [InlineData(true, 50, 4)]     // start of the bar: the support pushes up with a positive shear
    [InlineData(false, -50, 4)]
    [InlineData(true, -50, -4)]   // uplift
    public void The_moment_from_Robot_adds_to_that_of_the_shear_if_it_sags(bool start, double vz, double expected)
    {
        var node = Joint(93);
        node = node with { Members = node.Members.Select(m => m.Bar == 21 ? m with { NodeIsStart = start, Forces = new[] { ForceSet.FromKiloNewtons(m.Forces[0].CaseName, 0, 0, vz, 0, 4, 0) } } : m).ToArray() };
        var c = (PlatformTCase)ConnectionTypes.All.First(t => t.Name == "Platform T").TryCreate(node, out _)!;
        Assert.Equal(expected * 1e6, c.EndForces[0].M);
    }

    [Fact]
    public void The_bolt_check_with_prying_is_one_row_for_all_combinations()
    {
        var node = Joint(93);
        node = node with { Members = node.Members.Select(m => m with { Forces = new[] { 1.0, 0.5 }.Select((k, i) => ForceSet.FromKiloNewtons($"ULS/{i + 1}", 0, 0, m.Bar == 21 ? -93 * k : 0, 0, 0, 0)).ToArray() }).ToArray() };
        var c = ConnectionTypes.All.First(t => t.Name == "Platform T").TryCreate(node, out _)!;
        var sizes = (PlatformTSizes)c.Design(Nl).Geometry;
        var bolts = Assert.Single(c.Design(Nl, sizes with { Geometry = sizes.Geometry with { MomentConnection = true } }).Governing, x => x.Name.StartsWith("Bolts, shear"));
        Assert.Equal(("Bolts, shear + tension (outer tension row, with prying)", "ULS/1"), (bolts.Name, bolts.GoverningCombination));
        Assert.Contains("prying", bolts.Substitution);
    }

    [Fact]
    public void A_connection_saved_with_the_T_as_one_part_still_opens()
    {
        var c = Design("Platform T", 40).Case;
        static SavedConnection Saved(ConnectionCase c, System.Collections.Generic.List<ConnectionPart> parts) => new()
            { Connection = c.Name, Title = c.Title, Parts = parts.Select(p => new SavedPart { Part = p.Key, On = p.Host, Values = p.Values.ToDictionary(v => v.Key, v => v.Value) }).ToList() };
        var parts = PartList.Of(c, c.StartSizes(Nl));
        static System.Collections.Generic.KeyValuePair<string, object> V(string key, object value) => new(key, value);
        var old = parts.Where(p => p.Key != "plate:teeflange").Select(p => p.Key switch
        {
            "plate:tee" => p.With(new[] { V("tf", 14.0), V("af", 7.0) }),
            "plate:header" => new ConnectionPart(p.Key, p.Host, new[] { V("tp", 8.0), V("bp", 150.0), V("steel", "S355"), V("top", 10.0), V("hp", 170.0) }.ToDictionary(v => v.Key, v => v.Value)),
            _ => p,
        }).ToList();
        var now = PartList.In(c, Saved(c, old).Restore(new[] { c }, Nl, out _)!.Value.Parts, Nl);
        Assert.True(now.Complete);
        var (g, s) = (((PlatformTSizes)now.Geometry).Geometry, (PlatformTSizes)now.Geometry);
        Assert.Equal((170.0, 150.0, 10.0), (g.EndPlate.Hp, g.EndPlate.Bp, g.EndPlate.PlateTopFromBeamTop));
        Assert.Equal((200 - 6.5) / 2, g.StemLength);   // the flange of the T goes against the other beam
        Assert.Equal((170.0, 150.0, 10.0, 14.0, 7.0), (g.TH, g.TB, s.FlangeTop, g.TFlange, g.FlangeToStemWeldThroat));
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
