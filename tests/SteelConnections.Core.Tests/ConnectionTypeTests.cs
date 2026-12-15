using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.BasePlate;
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
    internal static JointInfo Node21() => new(21, new[] { Bar(11, true, 0, 0, 1, Shs, -489.8, 0.4, -2.2, 0) }, "Pinned");

    [Fact]
    public void Finds_the_type_for_each_joint()
    {
        Assert.Equal("Cap plate", Fits(Node22()));
        Assert.Equal("Column base plate", Fits(Node21()));
        Assert.Equal("", Fits(Node21() with { Support = null }));   // a column end in the air
        static string Fits(JointInfo j) => string.Join(", ", ConnectionTypes.All.Where(t => t.TryCreate(j, out _) != null).Select(t => t.Name));
    }

    [Fact]
    public void Every_refusal_says_why() =>
        Assert.All(ConnectionTypes.All.SelectMany(t => new[] { Node21() with { Support = null }, Node22() with { Members = Node22().Members.Take(2).ToArray() } }
            .Select(j => (Found: t.TryCreate(j, out string why), Why: why))), r => { Assert.Null(r.Found); Assert.NotEqual("", r.Why); });

    /// <summary>What the ribbon shows must give back exactly the same connection.</summary>
    [Theory]
    [InlineData(22)]
    [InlineData(21)]
    public void Ribbon_values_give_the_same_geometry(int node)
    {
        var c = ConnectionTypes.All.Select(t => t.TryCreate(node == 22 ? Node22() : Node21(), out _)).First(x => x != null)!;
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
