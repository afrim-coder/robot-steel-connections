using SteelConnections.Core.Joints;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Loads;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>Forces are the values read from Robot at node 22 for ULS 1.35 x dead load.</summary>
public class BeamOverColumnTests
{
    private static readonly SectionSize Hea200 = new("HEA 200", SectionShape.ISection, 190, 200, 6.5, 10, 18);
    private static readonly SectionSize Shs = new("SHS 100x100x12.5", SectionShape.Box, 100, 100, 12.5, 12.5, 0);

    private static JointMember Bar(int no, bool start, double dx, double dy, double dz, SectionSize s, double n, double vz, double my) =>
        new(no, start, dx, dy, dz, s, "S 355", new[] { ForceSet.FromKiloNewtons("2: ULS", n, 0, vz, 0, my, 0) });

    private static JointMember Column => Bar(11, false, 0, 0, -1, Shs, -488.430, -2.220, -6.661);
    private static JointMember Left => Bar(20, false, 0, 1, 0, Hea200, 1.886, -210.223, -175.808);
    private static JointMember Right => Bar(21, true, 0, -1, 0, Hea200, -0.335, 278.207, -182.469);

    [Fact]
    public void Recognises_node_22_and_the_statics_close()
    {
        var j = BeamOverColumn.TryCreate(new[] { Column, Left, Right }, out var reason);
        Assert.NotNull(j);
        Assert.Equal("", reason);
        Assert.Empty(j!.Warnings);
        var f = Assert.Single(j.Forces);
        Assert.Equal(488.430e3, f.ColumnCompression, 0);
        Assert.Equal(278.207e3, f.BeamVzMax, 0);
        Assert.Equal(182.469e6, f.BeamMyMax, 0);
    }

    [Theory]
    [InlineData(0, 1, 2.2e3, 6.661e6, 0, 120)]   // local z along the beam (as in the model): My bends in the beam's plane
    [InlineData(1, 0, 0, 0, 6.661e6, 80)]        // local y along the beam: My bends across it
    public void Maps_column_axes_to_the_beam(double zx, double zy, double vx, double mInPlane, double mAcross, double depthAlongBeam)
    {
        var rhs = new SectionSize("RHS 120x80x8", SectionShape.Box, 120, 80, 8, 8, 0);
        var col = Bar(11, false, 0, 0, -1, rhs, -488.430, -2.2, -6.661) with { Zx = zx, Zy = zy };
        var input = CapPlateInput.TryCreate(BeamOverColumn.TryCreate(new[] { col, Left, Right }, out _)!, out _)!;
        var f = Assert.Single(input.Forces);
        Assert.Equal(-488.430e3, f.NColumn, 0);
        Assert.Equal(vx, System.Math.Abs(f.Vx), 0);
        Assert.Equal(mInPlane, System.Math.Abs(f.MAboutY), 0);
        Assert.Equal(mAcross, System.Math.Abs(f.MAboutX), 0);
        Assert.Equal(depthAlongBeam, input.Members.Column.H);
        Assert.Equal(182.469e6, f.MBeam, 0);
        Assert.Equal(278.207e3, f.VBeam, 0);
    }

    [Fact]
    public void Refuses_a_turned_column()
    {
        var col = Column with { Zx = 0.7071, Zy = 0.7071 };
        Assert.Null(CapPlateInput.TryCreate(BeamOverColumn.TryCreate(new[] { col, Left, Right }, out _)!, out var reason));
        Assert.Contains("angle", reason);
    }

    [Fact]
    public void Warns_when_column_force_and_beam_shears_disagree()
    {
        var col = Bar(11, false, 0, 0, -1, Shs, -550, 0, 0);
        Assert.Single(BeamOverColumn.TryCreate(new[] { col, Left, Right }, out _)!.Warnings);
    }

    [Fact]
    public void Rejects_other_joints_with_a_reason()
    {
        Check(new[] { Column }, "expected one beam");
        Check(new[] { Left, Right }, "one column");
        Check(new[] { Column, Bar(12, false, 0, 0, -1, Shs, -1, 0, 0), Left, Right }, "same side");
        Check(new[] { Column, Left, Bar(21, true, 1, 0, 0, Hea200, 0, 1, 1) }, "at an angle");
        Check(new[] { Column, Left, Bar(21, true, 0, 1, 0, Hea200, 0, 1, 1) }, "same side");
        Check(new[] { Column, Left, Bar(21, true, 0, -1, 0, Hea200 with { Name = "HEA 220", H = 210 }, 0, 1, 1) }, "same I-section");

        static void Check(JointMember[] m, string expected)
        {
            Assert.Null(BeamOverColumn.TryCreate(m, out var reason));
            Assert.Contains(expected, reason);
        }
    }
}
