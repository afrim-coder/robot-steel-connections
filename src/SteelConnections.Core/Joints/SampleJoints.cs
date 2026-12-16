using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Loads;

namespace SteelConnections.Core.Joints;

/// <summary>Made-up joints of usual members, to show what a connection type looks like when no node is read. Never for a result.</summary>
public static class SampleJoints
{
    private static readonly SectionSize Beam = new("HEA 200", SectionShape.ISection, 190, 200, 6.5, 10, 18), Column = new("HEB 200", SectionShape.ISection, 200, 200, 9, 15, 18),
        Ipe = new("IPE 300", SectionShape.ISection, 300, 150, 7.1, 10.7, 15), Tube = new("SHS 100x100x10", SectionShape.Box, 100, 100, 10, 10, 0);

    /// <summary>The connection of this type between usual members, or null if the type is unknown.</summary>
    public static ConnectionCase? For(string type) =>
        ConnectionTypes.All.Where(t => t.Name == type).SelectMany(t => All.Select(j => t.TryCreate(j, out _))).FirstOrDefault(c => c != null);

    private static IEnumerable<JointInfo> All => new[]
    {
        new JointInfo(0, new[] { Bar(1, false, 0, 0, -1, Tube, -300, 0, 0), Bar(2, false, 0, 1, 0, Beam, 0, -80, -20), Bar(3, true, 0, -1, 0, Beam, 0, 80, -20) }),
        new JointInfo(0, new[] { Bar(1, true, 0, 0, 1, Tube, -300, 0, 0) }, "Pinned"),
        new JointInfo(0, new[] { Bar(1, true, -1, 0, 0, Beam, 0, -30, 20), Bar(1, false, 1, 0, 0, Beam, 0, 30, 20), Bar(2, false, 0, 1, 0, Beam, 0, -60, 0) }),
        new JointInfo(0, new[] { Bar(1, false, 0, 0, -1, Tube, -100, 0, 0), Bar(2, false, 0, 1, 0, Beam, 0, -40, 0), Bar(3, true, 1, 0, 0, Beam, 0, 40, 0) }),
        new JointInfo(0, new[]
        {
            Bar(1, false, 0, 0, -1, Column, -380, 0, 30) with { Length = 8000, At = 0.5 }, Bar(1, true, 0, 0, 1, Column, -300, 0, -15) with { Length = 8000, At = 0.5 },
            Bar(2, true, 0, 1, 0, Ipe, 0, 80, -45) with { Length = 6000 },
        }),
    };
    private static JointMember Bar(int number, bool start, double dx, double dy, double dz, SectionSize s, double n, double vz, double my) =>
        new(number, start, dx, dy, dz, s, "S 355", new[] { ForceSet.FromKiloNewtons("ULS", n, 0, vz, 0, my, 0) }, 0, 1);
}
