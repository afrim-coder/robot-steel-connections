using System;

namespace SteelConnections.Core.Bolts;

/// <summary>Bolt property classes (EN 1993-1-8 Table 3.1).</summary>
public sealed class BoltGrade
{
    public string Name { get; }
    public double Fyb { get; }   // N/mm²
    public double Fub { get; }   // N/mm²

    private BoltGrade(string name, double fyb, double fub) { Name = name; Fyb = fyb; Fub = fub; }

    /// <summary>αv for shear through the threaded part (EN 1993-1-8 Table 3.4).</summary>
    public double AlphaVThreaded => Name is "4.6" or "5.6" or "8.8" ? 0.6 : 0.5;

    public static BoltGrade G4_6 { get; } = new("4.6", 240, 400);
    public static BoltGrade G5_6 { get; } = new("5.6", 300, 500);
    public static BoltGrade G8_8 { get; } = new("8.8", 640, 800);
    public static BoltGrade G10_9 { get; } = new("10.9", 900, 1000);

    public static BoltGrade Parse(string s) => s.Trim() switch
    {
        "4.6" => G4_6, "5.6" => G5_6, "8.8" => G8_8, "10.9" => G10_9,
        _ => throw new ArgumentException($"Unknown bolt grade '{s}'.")
    };

    public override string ToString() => Name;
}
