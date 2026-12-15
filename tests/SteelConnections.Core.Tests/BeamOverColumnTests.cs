using SteelConnections.Core.Joints;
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

    [Fact]
    public void Warns_when_column_force_and_beam_shears_disagree()
    {
        var col = Bar(11, false, 0, 0, -1, Shs, -550, 0, 0);
        Assert.Single(BeamOverColumn.TryCreate(new[] { col, Left, Right }, out _)!.Warnings);
    }

    [Fact]
    public void Rejects_other_joints_with_a_reason()
    {
        Check(new[] { Column, Left }, "two beam parts");
        Check(new[] { Left, Right }, "one column");
        Check(new[] { Bar(11, true, 0, 0, 1, Shs, -1, 0, 0), Left, Right }, "above the node");
        Check(new[] { Column, Left, Bar(21, true, 1, 0, 0, Hea200, 0, 1, 1) }, "one line");
        Check(new[] { Column, Left, Bar(21, true, 0, 1, 0, Hea200, 0, 1, 1) }, "one line");
        Check(new[] { Column, Left, Bar(21, true, 0, -1, 0, Hea200 with { Name = "HEA 220", H = 210 }, 0, 1, 1) }, "same I-section");

        static void Check(JointMember[] m, string expected)
        {
            Assert.Null(BeamOverColumn.TryCreate(m, out var reason));
            Assert.Contains(expected, reason);
        }
    }
}
