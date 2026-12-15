using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Core.Bolts;

/// <summary>Metric coarse-thread bolt geometry (ISO 898-1 / ISO 4014 / EN 14399).</summary>
public sealed class BoltSize
{
    public string Name { get; }
    /// <summary>Nominal diameter, mm.</summary>
    public double D { get; }
    /// <summary>Gross shank area, mm².</summary>
    public double A => Math.PI * D * D / 4.0;
    /// <summary>Tensile stress area, mm².</summary>
    public double As { get; }
    /// <summary>Normal-clearance hole diameter, mm (EN 1090-2 Table 11).</summary>
    public double D0 { get; }
    /// <summary>Mean of across-flats and across-points of head/nut, mm (for punching shear).</summary>
    public double Dm { get; }

    private BoltSize(string name, double d, double As, double d0, double dm)
    { Name = name; D = d; this.As = As; D0 = d0; Dm = dm; }

    public static IReadOnlyList<BoltSize> All { get; } = new[]
    {
        new BoltSize("M12", 12, 84.3, 13, 20.5),
        new BoltSize("M16", 16, 157, 18, 26.6),
        new BoltSize("M20", 20, 245, 22, 32.4),
        new BoltSize("M22", 22, 303, 24, 36.4),
        new BoltSize("M24", 24, 353, 26, 41.6),
        new BoltSize("M27", 27, 459, 30, 47.3),
        new BoltSize("M30", 30, 561, 33, 52.2),
        new BoltSize("M36", 36, 817, 39, 62.5),
    };

    public static BoltSize Get(string name) =>
        All.FirstOrDefault(b => string.Equals(b.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Unknown bolt size '{name}'.");

    public override string ToString() => Name;
}
