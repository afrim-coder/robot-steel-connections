using System;

namespace SteelConnections.Core.Materials;

/// <summary>Structural steel to EN 10025-2, with yield/ultimate strength by thickness (EN 1993-1-1 Table 3.1).</summary>
public sealed class SteelGrade
{
    public string Name { get; }
    private readonly double _fyThin, _fuThin, _fyThick, _fuThick;

    public const double E = 210000.0;   // N/mm²
    public const double G = 81000.0;    // N/mm²

    private SteelGrade(string name, double fyThin, double fuThin, double fyThick, double fuThick)
    {
        Name = name; _fyThin = fyThin; _fuThin = fuThin; _fyThick = fyThick; _fuThick = fuThick;
    }

    /// <summary>Yield strength in N/mm² for element thickness t in mm.</summary>
    public double Fy(double t) => Check(t) <= 40 ? _fyThin : _fyThick;
    /// <summary>Ultimate strength in N/mm² for element thickness t in mm.</summary>
    public double Fu(double t) => Check(t) <= 40 ? _fuThin : _fuThick;

    /// <summary>Correlation factor βw for fillet welds (EN 1993-1-8 Table 4.1).</summary>
    public double BetaW => Name switch
    {
        "S235" => 0.80,
        "S275" => 0.85,
        "S355" => 0.90,
        "S420" => 1.00,
        "S460" => 1.00,
        _ => throw new InvalidOperationException($"No βw for {Name}")
    };

    private static double Check(double t)
    {
        if (t <= 0 || t > 80) throw new ArgumentOutOfRangeException(nameof(t), t, "EN 1993-1-1 Table 3.1 covers t ≤ 80 mm.");
        return t;
    }

    public static SteelGrade S235 { get; } = new("S235", 235, 360, 215, 360);
    public static SteelGrade S275 { get; } = new("S275", 275, 430, 255, 410);
    public static SteelGrade S355 { get; } = new("S355", 355, 490, 335, 470);
    public static SteelGrade S420 { get; } = new("S420", 420, 520, 390, 520); // EN 10025-4 (M)
    public static SteelGrade S460 { get; } = new("S460", 460, 540, 430, 540); // EN 10025-4 (M)

    /// <summary>
    /// Maps a Robot material name to a grade. Robot databases use names like "S355", "S 355",
    /// "S355J2" or "Metal - Steel 50-355", so this looks for a standalone yield value.
    /// </summary>
    public static SteelGrade Parse(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"(?<!\d)(235|275|355|420|460)(?!\d)");
        if (!m.Success) throw new ArgumentException($"Unknown steel grade '{name}'.");
        return m.Value switch
        {
            "235" => S235, "275" => S275, "355" => S355, "420" => S420, _ => S460
        };
    }

    public override string ToString() => Name;
}
