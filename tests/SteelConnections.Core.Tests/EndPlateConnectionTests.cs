using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Connections.EndPlate;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Saving;
using SteelConnections.Reporting;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>The end plate as a connection type, on made-up joints. The formulas themselves are tested in EndPlateTests.</summary>
public class EndPlateConnectionTests
{
    private static readonly SectionSize Ipe300 = new("IPE 300", SectionShape.ISection, 300, 150, 7.1, 10.7, 15), Heb200 = new("HEB 200", SectionShape.ISection, 200, 200, 9, 15, 18);

    /// <summary>Forces of one combination: hogging moments and shears of the two beams, kNm and kN, and the axial force of the first.</summary>
    internal sealed record Load(double M1, double V1, double M2 = 0, double V2 = 0, double N1 = 0);

    /// <summary>Column 1 runs on past the node, beam 2 starts here along +x, beam 3 ends here from -x.</summary>
    internal static JointInfo Joint(bool both, params Load[] loads) => Joint(both, 1, 0, null, false, loads);
    internal static JointInfo Joint(bool both, double zx, double zy, double? spring, bool released, params Load[] loads)
    {
        ForceSet F(int i, double n, double vz, double my) => ForceSet.FromKiloNewtons($"{i + 5}: ULS", n, 0, vz, 0, my, 0);
        var list = new List<JointMember>
        {
            new(1, false, 0, 0, -1, Heb200, "S 355", loads.Select((l, i) => F(i, -300 - l.V1 - l.V2, 0, (l.M1 - l.M2) / 2)).ToArray(), zx, zy, 0.5, false, 8000),
            new(1, true, 0, 0, 1, Heb200, "S 355", loads.Select((l, i) => F(i, -300, 0, -(l.M1 - l.M2) / 2)).ToArray(), zx, zy, 0.5, false, 8000),
            new(2, true, 1, 0, 0, Ipe300, "S 355", loads.Select((l, i) => F(i, l.N1, l.V1, -l.M1)).ToArray(), 0, 0, 0, released, 6000, spring),
        };
        if (both) list.Add(new(3, false, -1, 0, 0, Ipe300, "S 355", loads.Select((l, i) => F(i, 0, -l.V2, -l.M2)).ToArray(), 0, 0, 1, released, 9000, spring));
        return new JointInfo(40, list);
    }
    private static EndPlateCase Case(JointInfo j) => Assert.IsType<EndPlateCase>(Assert.Single(ConnectionTypes.All.Select(t => t.TryCreate(j, out _)), c => c != null));
    private static EndPlateResult Design(JointInfo j) => (EndPlateResult)Case(j).Design(NationalAnnex.Netherlands);

    [Fact]
    public void One_beam_gets_a_plate_that_passes_the_engine_checks()
    {
        var d = Design(Joint(false, new Load(45, 80), new Load(-10, 30)));
        Assert.True(d.Passes, string.Join("; ", d.Detailing.Concat(d.Governing).Where(c => !c.Passes).Select(c => c.Name)));
        Assert.Equal("", d.Missing);
        Assert.Equal("5: ULS", d.Critical!.GoverningCombination);
        // same numbers as the engine gives for the same plate
        var f = d.Design.Outcome.Governing.First(c => c.Name == "Joint moment resistance");
        Assert.Equal((45e6, EndPlateChecks.Capacity(d.Design.Members, d.Design.Geometry, new EndPlateForces("", 45e6, 80e3, 0, 0, -380e3, 22.5e6), NationalAnnex.Netherlands).MjRd), (f.Ed, f.Rd));
        Assert.Contains(d.Governing, c => c.Name.StartsWith("Joint moment resistance (sagging"));
        Assert.Equal(3, d.Tables.Count);   // rows for hogging, rows for sagging, stiffness
        Assert.All(d.Governing.Concat(d.Detailing), c => Assert.False(double.IsInfinity(c.Rd)));
    }

    [Fact]
    public void Two_beams_each_see_the_moment_on_the_other_side()
    {
        var c = Case(Joint(true, new Load(50, 80, 45, 70)));
        Assert.Equal(new[] { (50e6, 45e6, 80e3), (45e6, 50e6, -70e3) }, c.EndForces.Select(f => (f.Mb, f.MbOther, f.Vb)));
        Assert.Empty(c.Warnings);   // the shears and the column forces balance
        Assert.Equal("", c.Design(NationalAnnex.Netherlands).Missing);
    }

    [Fact]
    public void Axial_force_is_not_calculated_so_it_never_counts_as_passed() => Assert.Contains("axial", Design(Joint(false, new Load(40, 60, N1: -150))).Missing);

    /// <summary>Opposite moments load the column web more (β = 2), high shear lowers what the beam flange can take.</summary>
    [Fact]
    public void Opposite_moments_and_high_shear_lower_the_resistance()
    {
        var plate = Design(Joint(false, new Load(40, 60))).Sizes with { Tp = 25 };   // the same plate for all three
        EndPlateCapacity Of(Load l, bool both = false)
        {
            var c = Case(Joint(both, l));
            return EndPlateChecks.Capacity(c.Members, plate.For(c.Members.Beam), c.EndForces[0], NationalAnnex.Netherlands);
        }
        var (one, opposite, shear) = (Of(new Load(40, 60)), Of(new Load(40, 60, -40, 60), true), Of(new Load(40, 450)));
        Assert.Equal((1.0, 2.0), (one.Beta, opposite.Beta));
        string all = string.Join("; ", new[] { one, opposite, shear }.Select(x => $"Mj {x.MjRd / 1e6:0.00} Fcwc {x.FcWcRd / 1e3:0.0} Fcfb {x.FcFbRd / 1e3:0.0} Vwp {x.VwpRd / 1e3:0.0} {x.Rows[0].LimitedBy}"));
        Assert.True(opposite.FcWcRd < one.FcWcRd && opposite.MjRd <= one.MjRd, all);
        Assert.True(shear.FcFbRd < one.FcFbRd, all);
        Assert.Equal("", Design(Joint(true, new Load(40, 60, -40, 60))).Missing);
        Assert.Equal("", Design(Joint(false, new Load(40, 300))).Missing);
    }

    /// <summary>The top is always in tension, so one row above the beam is the lightest plate.</summary>
    [Fact]
    public void A_large_moment_one_way_gets_a_plate_extended_at_the_top()
    {
        var joint = Joint(false, new Load(150, 100));
        var strong = new SectionSize("HEB 300", SectionShape.ISection, 300, 300, 11, 19, 27);
        var d = Design(joint with { Members = joint.Members.Select(m => m.Dz == 0 ? m : m with { Section = strong }).ToList() });
        Assert.True(d.Passes, d.Sizes.Describe() + ": " + string.Join("; ", d.Detailing.Concat(d.Governing).Where(c => !c.Passes).Select(c => $"{c.Name} {c.Utilization:0.00}")));
        Assert.True(d.Sizes is { RowAbove: true, RowBelow: false });
    }

    [Fact]
    public void Beams_over_600_mm_are_designed()
    {
        var joint = Joint(false, new Load(300, 200));
        SectionSize deep = new("IPE 750x134", SectionShape.ISection, 750, 264, 12, 15.5, 17), strong = new("HEB 400", SectionShape.ISection, 400, 300, 13.5, 24, 27);
        var d = Design(joint with { Members = joint.Members.Select(m => m with { Section = m.Dz == 0 ? deep : strong }).ToList() });
        Assert.True(d.Passes, d.Sizes.Describe() + ": " + string.Join("; ", d.Detailing.Concat(d.Governing).Where(c => !c.Passes).Select(c => $"{c.Name} {c.Utilization:0.00}")));
    }

    [Fact]
    public void The_end_in_Robot_is_compared_with_the_stiffness_of_the_joint()
    {
        string W(double? spring, bool released = false) => string.Join(" ", new[] { Design(Joint(false, 1, 0, spring, released, new Load(45, 80))) }.SelectMany(d => d.Warnings.Concat(d.Case.Warnings)));
        Assert.Contains("as fully rigid, but this connection is semi-rigid", W(null));
        Assert.Contains("is released in Robot", W(null, true));
        Assert.Contains("but this connection has", W(1e9));
        Assert.Contains("cannot read", W(double.NaN));

        var d = Design(Joint(false, new Load(45, 80)));
        double used = 45e6 / d.Governing.First(c => c.Name == "Joint moment resistance").Rd;
        double sj = EndPlateChecks.Capacity(d.Design.Members, d.Design.Geometry, d.Design.Outcome is null ? null! : ((EndPlateCase)d.Case).EndForces[0], NationalAnnex.Netherlands).SjIni;
        Assert.DoesNotContain("stiffness", W(used > 2.0 / 3 ? sj / 2 : sj));
    }

    [Fact]
    public void Says_why_other_joints_do_not_fit()
    {
        string Why(JointInfo j) { Assert.Null(new EndPlateType().TryCreate(j, out string why)); return why; }
        var ok = Joint(false, new Load(45, 80));
        Assert.Contains("web of the column", Why(Joint(false, 0, 1, null, false, new Load(45, 80))));
        Assert.Contains("run on above and below", Why(ok with { Members = ok.Members.Where(m => m.Dz <= 0).ToList() }));
        Assert.Contains("angle of 30", Why(Joint(false, Math.Cos(Math.PI / 6), 0.5, null, false, new Load(45, 80))));
        Assert.Contains("not an I or H section", Why(ConnectionTypeTests.Node16()));
        var narrow = Heb200 with { Name = "HEA 100", H = 96, B = 100, Tw = 5, Tf = 8, R = 12 };
        Assert.Contains("no room for two M16", Why(ok with { Members = ok.Members.Select(m => m.Dz == 0 ? m : m with { Section = narrow }).ToList() }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Comes_back_after_saving_and_writes_a_report(bool both)
    {
        var loads = new[] { new Load(45, 80, 40, 70), new Load(20, 90, 25, 60), new Load(-8, 10, -8, 10) };
        var joint = Joint(both, both ? loads : loads.Select(l => l with { M2 = 0, V2 = 0 }).ToArray());
        Assert.Empty(Case(joint).Warnings);
        var d = Design(joint);
        var saved = SavedConnection.From(40, PartList.In(d.Case, PartList.Of(d.Case, d.Geometry), NationalAnnex.Netherlands), PartList.Of(d.Case, d.Geometry), joint.Members, false, 12, new DateTime(2026, 12, 16), "tester", "1.0");
        var (found, parts) = saved.Restore(new[] { Case(joint) }, NationalAnnex.Netherlands, out string why)!.Value;
        var geometry = PartList.In(found, parts, NationalAnnex.Netherlands).Geometry;
        Assert.Equal("", why);
        Assert.Equal(d.Geometry, geometry);
        Assert.Equal(d.Governing.Select(c => c.Utilization), found.Verify(geometry, NationalAnnex.Netherlands).Governing.Select(c => c.Utilization));

        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"Moment end plate-{(both ? 2 : 1)}.pdf");
        ConnectionReport.Save(path, d, new ReportInfo("Test project", @"C:\models\test.rtd", 40, new DateTime(2026, 12, 16), "40.0", "test", "tester", false, d.Case.Warnings.Concat(d.Warnings).ToList()));
        Assert.True(new FileInfo(path).Length > 20_000);
    }
}
