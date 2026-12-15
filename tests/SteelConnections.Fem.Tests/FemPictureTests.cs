using System.IO;
using System.Linq;
using SteelConnections.Core.Drawing;
using Xunit;

namespace SteelConnections.Fem.Tests;

public class FemPictureTests
{
    /// <summary>Two elements of different parts, side by side along x.</summary>
    private static FeMesh TwoParts(string second)
    {
        var m = new FeMesh();
        foreach (var (x, set) in new[] { (0, "PLATE"), (10, second) })
        {
            int N(int i, int j, int k) => m.Node(new Vec3(x + 10 * i, 10 * j, 10 * k), 0);
            m.Add(ElementKind.Solid8, set, N(0, 0, 0), N(1, 0, 0), N(1, 1, 0), N(0, 1, 0), N(0, 0, 1), N(1, 0, 1), N(1, 1, 1), N(0, 1, 1));
        }
        return m;
    }

    [Fact]
    public void Values_go_to_the_nearest_corner_and_are_averaged()
    {
        var m = TwoParts("PLATE");
        // CalculiX points run along the first direction, then the second, then the third. The value is x + 100 y + 10000 z of the corner.
        var rows = m.Elements.SelectMany(e => Enumerable.Range(0, 8).Select(i =>
            (e.Id, i + 1, (double)((e.Id - 1 + i % 2) * 10 + i / 2 % 2 * 1000 + i / 4 * 100000))));
        var values = FemSurface.AtNodes(m, rows);
        Assert.Equal(12, values.Count);
        foreach (var v in values)
        {
            var p = m.Nodes[v.Key.Node];
            Assert.Equal(p.X + 100 * p.Y + 10000 * p.Z, v.Value, 6);
        }
    }

    [Fact]
    public void Values_are_not_averaged_between_parts()
    {
        var m = TwoParts("WEB");
        var values = FemSurface.AtNodes(m, m.Elements.SelectMany(e => Enumerable.Range(1, 8).Select(i => (e.Id, i, e.Id == 1 ? 100.0 : 300.0))));
        int shared = m.FindNode(new Vec3(10, 0, 0), 0)!.Value;
        Assert.Equal(100, values[("PLATE", shared)]);
        Assert.Equal(300, values[("WEB", shared)]);
    }

    [Fact]
    public void Nearest_surface_wins_whatever_the_order()
    {
        foreach (bool nearFirst in new[] { true, false })
        {
            var r = new Raster(10, 10, 1);
            void Draw(double depth, int colour) => r.Triangle(new(-20, -20, depth, 0, 1), new(40, -20, depth, 0, 1), new(-20, 40, depth, 0, 1), _ => colour);
            if (nearFirst) { Draw(5, 0xFF0000); Draw(1, 0x0000FF); } else { Draw(1, 0x0000FF); Draw(5, 0xFF0000); }
            Assert.All(r.ToPicture(new Pt(0, 0), new Pt(1, 1)).Rgb.Take(50), c => Assert.Equal(0xFF0000, c));
        }
    }

    [Fact]
    public void Status_file_tells_solved_steps_from_failed_tries()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "SUMMARY OF JOB INFORMATION\n  STEP      INC     ATT  ITRS     TOT TIME     STEP TIME      INC TIME\n"
                + "     1         17     1     6  0.800000E+00  0.800000E+00  0.500000E-01\n"
                + "     1         18     1U    8  0.850000E+00  0.850000E+00  0.500000E-01\n"
                + "     1         18     2     6  0.812500E+00  0.812500E+00  0.125000E-01\n");
            var tries = CalculixRunner.Tries(file);
            Assert.Equal(new[] { (17, 6, 0.8, true), (18, 8, 0.85, false), (18, 6, 0.8125, true) }, tries);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Strain_watch_reads_on_where_it_stopped()
    {
        string file = Path.GetTempFileName();
        try
        {
            const string head = " equivalent plastic strain (elem, integ.pnt.,pe)for set STEEL and time  0.5\n\n";
            File.WriteAllText(file, head + "         1   1  1.000000E-02\n         1   2  4.0000");
            var watch = new CapPlateFem.StrainWatch(file);
            Assert.False(watch.Over(0.05));
            File.AppendAllText(file, "00E-02\n stresses (elem, integ.pnt.,sxx)for set STEEL and time  0.5\n\n         1   1  3.550000E+02\n");
            Assert.False(watch.Over(0.05));   // a stress is not a strain
            File.AppendAllText(file, head + "         1   1  6.000000E-02\n");
            Assert.True(watch.Over(0.05));
        }
        finally { File.Delete(file); }
    }
}
