using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.BasePlate;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Connections.Corner;
using SteelConnections.Core.Connections.FinPlate;
using SteelConnections.Core.Connections.FlangePlate;
using SteelConnections.Core.Connections.HeaderPlate;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>Which type fits which joint, and the way from the model to the design and the ribbon. Forces are those read from Robot.</summary>
public class ConnectionTypeTests
{
    private static readonly SectionSize Hea200 = new("HEA 200", SectionShape.ISection, 190, 200, 6.5, 10, 18);
    private static readonly SectionSize Shs = new("SHS 100x100x12.5", SectionShape.Box, 100, 100, 12.5, 12.5, 0);

    private static JointMember Bar(int no, bool start, double dx, double dy, double dz, SectionSize s, double n, double vy, double vz, double my, double mz = 0, int cases = 1) =>
        new(no, start, dx, dy, dz, s, "S 355", Enumerable.Range(0, cases)
            .Select(i => ForceSet.FromKiloNewtons($"{i + 2}: ULS", n * (1 - i * 0.01), vy, vz * (1 - i * 0.01), 0, my, mz)).ToArray(), 0, 1);

    internal static JointInfo Node22(int cases = 1) => new(22, new[]
    {
        Bar(11, false, 0, 0, -1, Shs, -488.430, 0, -2.220, -6.661, 0, cases), Bar(20, false, 0, 1, 0, Hea200, 1.886, 0, -210.223, -175.808, 0, cases),
        Bar(21, true, 0, -1, 0, Hea200, -0.335, 0, 278.207, -182.469, 0, cases),
    });
    internal static JointInfo Node14() => new(14, new[] { Bar(7, false, 0, 0, -1, Shs, -141.6, 0, -0.5, -1.4), Bar(15, true, 0, -1, 0, Hea200, -0.5, 0, 141.6, -1.4) });
    /// <summary>Bar 21 ends against bar 18, which runs past the node.</summary>
    internal static JointInfo Node20() => new(20, new[]
    {
        Bar(18, true, -1, 0, 0, Hea200, -2.5, -0.1, -59.1, 88.5, -0.2), Bar(18, false, 1, 0, 0, Hea200, -2.5, 0.2, 129.6, 88.3, -0.2),
        Bar(21, false, 0, 1, 0, Hea200, -0.3, 0, -188.6, -0.7),
    });
    /// <summary>Column 23 stands on beam 18, which runs on.</summary>
    internal static JointInfo Node6() => new(6, new[]
    {
        Bar(23, true, 0, 0, 1, Shs, -122.3, 0, 0, 0), Bar(18, false, -1, 0, 0, Hea200, -2.5, 0, 108.4, 46.8), Bar(18, true, 1, 0, 0, Hea200, -2.5, 0, -14.0, 46.8),
    });
    /// <summary>Beam 17 ends between column 8 below and column 22 above.</summary>
    internal static JointInfo Node16() => new(16, new[]
    {
        Bar(8, false, 0, 0, -1, Shs, -241.2, 0, 0, 0), Bar(22, true, 0, 0, 1, Shs, -118.6, 0, 0, 0), Bar(17, true, 0, 1, 0, Hea200, 0, 0, 122.6, -13.3),
    });
    internal static JointInfo Node21() => new(21, new[] { Bar(11, true, 0, 0, 1, Shs, -489.8, 0.4, -2.2, 0) }, "Pinned");

    /// <summary>Beam 27 ends on column 25 at about 10 degrees. Forces and local axes as in the model.</summary>
    internal static JointInfo Node30()
    {
        var (dx, dy) = (0.46, -2.616992559); double l = System.Math.Sqrt(dx * dx + dy * dy);
        return new(30, new[]
        {
            new JointMember(25, false, 0, 0, -1, Shs, "S 355", new[] { new ForceSet("2: ULS", -41238.967, 757.512, -4367.395, -4149, -5918488.3, -1040322.1) }, 0, 1),
            new JointMember(27, true, dx / l, dy / l, 0, Hea200, "S 355", new[] { new ForceSet("2: ULS", -4432.591, -10.010, 41238.967, 3.95, -6009224.0, -4149.2) }),
        });
    }
    /// <summary>Beams 17 and 18 meet square on column 9.</summary>
    internal static JointInfo Node18() => new(18, new[]
    {
        Bar(9, false, 0, 0, -1, Shs, -237.036, 1.625, 2.790, 8.371, -4.874), Bar(17, false, 0, 1, 0, Hea200, 0.1, -0.5, -119.143, -8.819, 1.4),
        Bar(18, true, 1, 0, 0, Hea200, -1.1, 2.9, 117.893, -4.889, 1.4),
    });

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Forces_of_a_turned_column_are_the_end_forces_of_the_beam(int mirror)
    {
        // Mirrored in the y-z plane, as node 31 is to node 30: x, and what turns about y or z, changes sign
        var j = Node30() with { Members = Node30().Members.Select(m => m with { Dx = mirror * m.Dx,
            Forces = m.Forces.Select(f => m.Bar == 25 ? f with { Vy = mirror * f.Vy, Mz = mirror * f.Mz } : f).ToArray() }).ToArray() };
        var c = (CapPlateCase)ConnectionTypes.All[0].TryCreate(j, out _)!;
        var f = Assert.Single(c.Input.Forces);
        Assert.Equal(-9.97 * -mirror, c.Input.SkewDeg, 2);
        Assert.Equal((4433, 10, 6009, 1), (System.Math.Round(System.Math.Abs(f.Vx)), System.Math.Round(System.Math.Abs(f.Vy)), System.Math.Round(System.Math.Abs(f.MAboutY) / 1e3), System.Math.Ceiling(System.Math.Abs(f.MAboutX) / 1e3)));
        var d = (CapPlateResult)c.Design(NationalAnnex.Netherlands);
        Assert.True(d.Passes && !d.HasFem);
        Assert.Contains(d.Warnings, w => w.StartsWith("Assumption"));
    }

    [Fact]
    public void A_corner_can_be_made_two_ways()
    {
        var found = ConnectionTypes.All.Select(t => t.TryCreate(Node18(), out _)).OfType<CornerCase>().ToList();
        Assert.Equal(new[] { "Corner: 17 on column", "Corner: 18 on column" }, found.Select(c => c.Name));
        Assert.All(found, c =>
        {
            Assert.DoesNotContain(c.Warnings, w => w.Contains("differ") || w.Contains("but the column"));   // both beams together give the column force
            var d = c.Design(NationalAnnex.Netherlands);
            Assert.True(d.Passes);
            Assert.StartsWith("Assumption", d.Warnings[0]);
            var g = (CornerGeometry)d.Geometry;
            Assert.Equal(g.Cap.BeamEndDistance, g.Header.PrimaryEndDistance);
            Assert.Equal(d.Governing.Count, d.Governing.Select(x => x.Name).Distinct().Count());
            Assert.Equal(4, d.Views().Count);
            Assert.NotEmpty(d.View3D().Primitives);
        });
        Assert.Equal((118, 119), (System.Math.Round(System.Math.Abs(found[0].Header.EndForces[0].V) / 1e3), System.Math.Round(System.Math.Abs(found[1].Header.EndForces[0].V) / 1e3)));
    }

    [Fact]
    public void Finds_the_type_for_each_joint()
    {
        Assert.Equal("Cap plate", Fits(Node22()));
        Assert.Equal("Cap plate", Fits(Node14()));
        Assert.Equal("Column base plate", Fits(Node21()));
        Assert.Equal("Fin plate, Header plate, Moment: flange plates, Clip angle, Platform T", Fits(Node20()));
        Assert.Equal("Cap plate", Fits(Node6()));
        Assert.Equal("Cap plate", Fits(Node16()));
        Assert.Equal("", Fits(Node21() with { Support = null }));   // a column end in the air
        static string Fits(JointInfo j) => string.Join(", ", ConnectionTypes.All.Where(t => t.TryCreate(j, out _) != null).Select(t => t.Name));
    }

    [Fact]
    public void A_beam_end_gets_an_end_distance_and_a_corner_is_refused()
    {
        var c = ConnectionTypes.All[0].TryCreate(Node14(), out _)!;
        Assert.Empty(c.Warnings);   // the beam shear equals the column force
        Assert.Contains("beam end", c.Title);
        var g = (CapPlateGeometry)c.Design(NationalAnnex.Netherlands).Geometry;
        Assert.Equal(105, g.BeamEndDistance);
        Assert.Null(((CapPlateGeometry)ConnectionTypes.All[0].TryCreate(Node22(), out _)!.Design(NationalAnnex.Netherlands).Geometry).BeamEndDistance);

        var corner = Node14() with { Members = Node14().Members.Append(Bar(18, true, 1, 0, 0, Hea200, 0, 0, 100, 0)).ToArray() };
        Assert.Null(ConnectionTypes.All[0].TryCreate(corner, out string why));
        Assert.Contains("angle", why);
    }

    [Fact]
    public void A_beam_into_a_beam_takes_the_shear_of_the_one_that_ends()
    {
        var c = (FinPlateCase)new FinPlateType().TryCreate(Node20(), out _)!;
        Assert.Equal((21, 18), (c.Joint.Secondary.Bar, c.Joint.Primary.Bar));
        Assert.Equal(188.6e3, System.Math.Abs(Assert.Single(c.EndForces).V), 1.0);
        Assert.Contains("rigid", Assert.Single(c.Warnings));   // shears balance
        Assert.Empty(new FinPlateType().TryCreate(Released(Node20()), out _)!.Warnings);
        var d = c.Design(NationalAnnex.Netherlands);
        Assert.False(d.Passes);
        Assert.Contains(d.Warnings, w => w.Contains("header plate"));
        Assert.Equal(2, d.Views().Count);
        Assert.NotEmpty(d.View3D().Primitives);

        var skew = Node20() with { Members = Node20().Members.Take(2).Append(Bar(21, true, 0.5, 0.866, 0, Hea200, 0, 0, -188.6, 0)).ToArray() };
        Assert.Null(new FinPlateType().TryCreate(skew, out string why));
        Assert.Contains("60", why);
    }

    [Fact]
    public void An_extended_fin_plate_has_no_notches_and_its_twist_is_a_warning()
    {
        var c = (FinPlateCase)new FinPlateType().TryCreate(Node20(), out _)!;
        var g = new FinPlateGeometry(10, SteelConnections.Core.Materials.SteelGrade.S355, SteelConnections.Core.Bolts.BoltSize.Get("M20"), SteelConnections.Core.Bolts.BoltGrade.G8_8,
            2, 55, 60, 30, 10, 35, 35, 5, 30, 30, 100);
        var v = c.Fields(g).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        Assert.Equal(g, c.Geometry(v));
        v["extended"] = true;
        var e = (FinPlateGeometry)c.Geometry(v);
        Assert.Equal((0, 0, 0, 96.75, 141.75), (e.NotchTop, e.NotchBottom, e.NotchLength, e.PrimaryOutstand, e.Z));
        var d = c.Verify(e, NationalAnnex.Netherlands);
        Assert.DoesNotContain(d.Governing, x => double.IsInfinity(x.Rd));   // never shown as passed
        Assert.Contains(d.Warnings, w => w.Contains("26.7 kNm"));
        Assert.All(d.Views().Append(d.View3D()).SelectMany(x => x.Primitives).OfType<SteelConnections.Core.Drawing.Polygon>(),
            x => Assert.True(x.Light is >= 0 and <= 1 && x.Points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y))));   // can be drawn
        // Back to a plate that is not extended: the needed notches are there again
        v = c.Fields(e).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        v["extended"] = false;
        Assert.Equal(g, c.Geometry(v));
        Assert.Contains(c.Verify(g with { NotchTop = 0 }, NationalAnnex.Netherlands).Detailing, x => !x.Passes && x.Name.Contains("top notch"));
        // A lower beam needs no top notch
        var low = c.Verify(g with { NotchTop = 0, NotchBottom = 60, SecondaryTopDrop = 30 }, NationalAnnex.Netherlands);
        Assert.DoesNotContain(low.Detailing, x => !x.Passes && x.Name.Contains("notch clears"));
        Assert.Equal(low.Geometry, c.Geometry(c.Fields(low.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!)));
    }

    [Fact]
    public void A_header_plate_design_goes_to_the_ribbon_and_back()
    {
        var c = (HeaderPlateCase)new HeaderPlateType().TryCreate(Released(Node20()), out _)!;
        Assert.Empty(c.Warnings);
        var d = c.Design(NationalAnnex.Netherlands);
        var g = (HeaderPlateGeometry)d.Geometry;
        Assert.Equal((g, d.Passes), ((HeaderPlateGeometry)c.Geometry(Values(g)), true));
        Assert.Contains(d.Warnings, w => w.Contains($"{188.6 * (3.25 + g.Tp) / 1000:0.0} kNm"));   // twist of beam 18
        var bare = g with { NotchStiffenerOutstand = 0, NotchStiffenerThickness = 0, WebDoublerThickness = 0 };
        Assert.Equal(bare, c.Geometry(Values(bare)));
        Assert.False(c.Verify(bare, NationalAnnex.Netherlands).Passes);
        foreach (var x in new[] { d, c.Verify(bare, NationalAnnex.Netherlands), c.Verify(bare with { NotchTop = 0, NotchBottom = 0, NotchLength = 0 }, NationalAnnex.Netherlands) })
            Assert.All(x.Views().Append(x.View3D()).SelectMany(w => w.Primitives).OfType<SteelConnections.Core.Drawing.Polygon>(),
                q => Assert.True(q.Light is >= 0 and <= 1 && q.Points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y))));

        System.Collections.Generic.Dictionary<string, object> Values(HeaderPlateGeometry x) => c.Fields(x).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
    }

    private static JointInfo Released(JointInfo j) => j with { Members = j.Members.Select(m => m with { Released = true }).ToArray() };
    /// <summary>Beams 15 and 16 end on both sides of bar 18. Not in the model.</summary>
    private static JointInfo Crossing(double my15, double v15, double my16, double v16) => new(99, new[]
    {
        Bar(18, true, -1, 0, 0, Hea200, 0, 0, -(v15 + v16) / 2, 50), Bar(18, false, 1, 0, 0, Hea200, 0, 0, (v15 + v16) / 2, 50),
        Bar(15, false, 0, 1, 0, Hea200, 0, 0, -v15, my15), Bar(16, true, 0, -1, 0, Hea200, 0, 0, v16, my16),
    });

    [Fact]
    public void Flange_plates_carry_the_moment_over_the_beam()
    {
        var c = (FlangePlateCase)new FlangePlateType().TryCreate(Crossing(-20, 60, -20, 60), out _)!;
        Assert.Empty(c.Warnings);
        Assert.Equal(new[] { (20e6, 20e6), (20e6, 20e6) }, c.EndForces.Select(f => (f.M, f.MOther)));   // hogging is positive
        var d = (FlangePlateResult)c.Design(NationalAnnex.Netherlands);
        Assert.True(d.Passes);
        Assert.Equal("", d.Missing);
        Assert.DoesNotContain(d.Warnings, w => w.Contains("twisted") || w.Contains("other side"));
        Assert.Equal(20e6 / (190 + d.Design.Geometry.Tf), d.Governing.First(x => x.Name == "Flange bolts in shear").Ed, 1.0);
        Assert.Equal(120e3, d.Governing.First(x => x.Name.Contains("Primary web, local shear")).Ed, 1.0);   // both beams hang on this web
        Assert.Equal(60e3, d.Governing.First(x => x.Name.Contains("Secondary web shear")).Ed, 1.0);
        Assert.All(new[] { d, c.Verify(((FlangePlateGeometry)d.Geometry) with { Tf = 4, RowsPerSide = 3 }, NationalAnnex.Netherlands) },
            x => Assert.All(x.Views().Append(x.View3D()), w => Assert.NotEmpty(w.Primitives)));

        var uneven = new FlangePlateType().TryCreate(Crossing(-20, 60, -12, 60), out _)!.Design(NationalAnnex.Netherlands);
        Assert.Contains(uneven.Warnings, w => w.Contains("8.0 kNm"));
        Assert.Null(new HeaderPlateType().TryCreate(Crossing(-20, 60, -20, 60), out string why));
        Assert.Contains("both sides", why);
    }

    [Fact]
    public void The_connection_must_match_the_bar_end_in_Robot()
    {
        var rigid = new FlangePlateType().TryCreate(Node20(), out _)!;
        Assert.Empty(rigid.Warnings);
        Assert.Contains("not designed", rigid.Design(NationalAnnex.Netherlands).Missing);   // nothing on the other side
        Assert.Contains("released", Assert.Single(new FlangePlateType().TryCreate(Released(Node20()), out _)!.Warnings));
        Assert.Contains("0.7 kNm", Assert.Single(new HeaderPlateType().TryCreate(Node20(), out _)!.Warnings));
        var g = rigid.Design(NationalAnnex.Netherlands).Geometry;
        Assert.Equal(g, rigid.Geometry(rigid.Fields(g).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!)));
    }

    [Fact]
    public void Columns_on_top_and_on_both_sides_get_their_own_forces()
    {
        var post = (CapPlateCase)ConnectionTypes.All[0].TryCreate(Node6(), out _)!;
        Assert.Empty(post.Warnings);   // the beam shears equal the column force
        Assert.Contains("on top", post.Title);
        Assert.Equal((-122.3e3, 0), (post.Input.Forces[0].NColumn, post.Input.Forces[0].NOpposite));

        var c = (StackedColumnCase)ConnectionTypes.All[0].TryCreate(Node16(), out _)!;
        Assert.Empty(c.Warnings);      // 241.2 below = 118.6 above + 122.6 from the beam
        Assert.Equal((-241.2e3, -118.6e3), (c.Below.Input.Forces[0].NColumn, c.Below.Input.Forces[0].NOpposite));
        Assert.Equal((-118.6e3, -241.2e3), (c.Above.Input.Forces[0].NColumn, c.Above.Input.Forces[0].NOpposite));
        Assert.Equal((8, 22), (c.Below.Joint.Column.Bar, c.Above.Joint.Column.Bar));
        var d = c.Design(NationalAnnex.Netherlands);
        var g = (StackedGeometry)d.Geometry;
        Assert.Equal((g.Below.Stiffeners, g.Below.BeamEndDistance), (g.Above.Stiffeners, g.Above.BeamEndDistance));
        Assert.Single(d.Governing, d.IsMemberCheck);
        Assert.Equal(d.Governing.Count, d.Governing.Select(x => x.Name).Distinct().Count());
        Assert.Equal(4, d.Views().Count);
        Assert.NotEmpty(d.View3D().Primitives);

        var wrong = Node16() with { Members = Node16().Members.Select(m => m.Bar == 22 ? Bar(22, true, 0, 0, 1, Shs, -50, 0, 0, 0) : m).ToArray() };
        Assert.Single(ConnectionTypes.All[0].TryCreate(wrong, out _)!.Warnings);
    }

    [Fact]
    public void Every_refusal_says_why() =>
        Assert.All(ConnectionTypes.All.SelectMany(t => new[] { Node21() with { Support = null }, Node22() with { Members = Node22().Members.Take(1).ToArray() } }
            .Select(j => (Found: t.TryCreate(j, out string why), Why: why))), r => { Assert.Null(r.Found); Assert.NotEqual("", r.Why); });

    /// <summary>What the ribbon shows must give back exactly the same connection.</summary>
    [Theory]
    [InlineData(22)]
    [InlineData(21)]
    [InlineData(14)]
    [InlineData(20)]
    [InlineData(6)]
    [InlineData(16)]
    [InlineData(30)]
    [InlineData(18)]
    public void Ribbon_values_give_the_same_geometry(int node)
    {
        var c = ConnectionTypes.All.Select(t => t.TryCreate(node switch { 22 => Node22(), 14 => Node14(), 20 => Node20(), 6 => Node6(), 16 => Node16(), 30 => Node30(), 18 => Node18(), _ => Node21() }, out _)).First(x => x != null)!;
        var d = c.Design(NationalAnnex.Netherlands);
        var fields = c.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        Assert.Equal(d.Geometry, c.Geometry(fields));
        Assert.All(c.Fields(d.Geometry), f => Assert.True(f.Options is null || f.Options.Contains((string)f.Value!)));
        Assert.All(c.Fields(d.Geometry), f => Assert.True(f.Value is not double v || v >= f.Min && v <= f.Max));
        Assert.Equal(d.Critical, c.Verify(c.Geometry(fields), NationalAnnex.Netherlands).Critical);
    }

    [Fact]
    public void Base_plate_x_follows_the_column_depth()
    {
        var rhs = new SectionSize("RHS 120x80x8", SectionShape.Box, 120, 80, 8, 8, 0);
        var j = new JointInfo(1, new[] { Bar(1, true, 0, 0, 1, rhs, -100, 3, 7, 11, 13) }, "Pinned");
        var c = (BasePlateCase)new BasePlateType().TryCreate(j, out _)!;
        Assert.Equal((120, 80), (c.Members.Column.H, c.Members.Column.B));
        var f = Assert.Single(c.ColumnForces);
        Assert.Equal((-100e3, 7e3, 3e3, 13e6, 11e6), (f.N, f.Vx, f.Vy, f.Mx, f.My));   // local z is x: Vz and My act along x
        Assert.Contains(c.Design(NationalAnnex.Netherlands).Warnings, w => w.Contains("moment"));
    }

    [Fact]
    public void Foundation_size_zero_means_not_known()
    {
        var c = new BasePlateType().TryCreate(Node21(), out _)!;
        var v = c.Fields(c.Design(NationalAnnex.Netherlands).Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        Assert.Null(((BasePlateGeometry)c.Geometry(v)).FoundationL);
        v["fl"] = v["fb"] = 800.0;
        var g = (BasePlateGeometry)c.Geometry(v);
        Assert.Equal(800, g.FoundationL);
        Assert.True(BasePlateChecks.BearingStrength(g).Alpha > 1);
    }
}
