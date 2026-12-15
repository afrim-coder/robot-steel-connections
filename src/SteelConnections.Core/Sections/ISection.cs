using System;

namespace SteelConnections.Core.Sections;

/// <summary>Rolled or welded doubly-symmetric I/H section. Dimensions in mm.</summary>
public sealed record ISection(string Name, double H, double B, double Tw, double Tf, double R)
{
    /// <summary>Clear web depth between flanges, hw = h − 2tf (EN 1993-1-5 notation).</summary>
    public double Hw => H - 2 * Tf;
    /// <summary>Depth of straight web, d = h − 2tf − 2r.</summary>
    public double D => H - 2 * Tf - 2 * R;
    public double A => 2 * B * Tf + (H - 2 * Tf) * Tw + (4 - Math.PI) * R * R;
    /// <summary>Plastic modulus about y-y, mm³ (includes root fillets).</summary>
    public double WplY => B * Tf * (H - Tf) + Tw * Math.Pow(H - 2 * Tf, 2) / 4
                          + (4 - Math.PI) * R * R * (H / 2 - Tf - (10 - 3 * Math.PI) / (12 - 3 * Math.PI) * R);
    /// <summary>Shear area for load parallel to web, EN 1993-1-1 §6.2.6(3)a, taking η = 1.0 (conservative).</summary>
    /// <summary>Second moment of area about y-y, mm⁴ (root fillets approximated as point areas).</summary>
    public double Iy => (B * Math.Pow(H, 3) - (B - Tw) * Math.Pow(H - 2 * Tf, 3)) / 12
                        + 4 * (1 - Math.PI / 4) * R * R * Math.Pow(H / 2 - Tf - 0.2234 * R, 2);
    public double AvZ => Math.Max(A - 2 * B * Tf + (Tw + 2 * R) * Tf, Hw * Tw);
}

/// <summary>Square or rectangular hollow section. Dimensions in mm.</summary>
public sealed record RhsSection(string Name, double H, double B, double T)
{
    public bool IsSquare => Math.Abs(H - B) < 1e-6;
    /// <summary>Weld length around the perimeter at the section's outer faces.</summary>
    public double Perimeter => 2 * (H + B);
}
