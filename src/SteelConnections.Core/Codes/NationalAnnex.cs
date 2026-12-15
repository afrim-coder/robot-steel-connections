namespace SteelConnections.Core.Codes;

/// <summary>
/// Nationally Determined Parameters used by EN 1993-1-1 and EN 1993-1-8.
/// All design checks read partial factors from here, never from hard-coded numbers.
/// </summary>
public sealed class NationalAnnex
{
    public string Name { get; }
    public string Reference { get; }

    /// <summary>Resistance of cross-sections (EN 1993-1-1 §6.1).</summary>
    public double GammaM0 { get; }
    /// <summary>Resistance of members to instability (EN 1993-1-1 §6.1).</summary>
    public double GammaM1 { get; }
    /// <summary>Net section in tension, bolts, welds, plates in bearing (EN 1993-1-8 Table 2.1).</summary>
    public double GammaM2 { get; }
    /// <summary>Slip resistance at ULS, category C (EN 1993-1-8 Table 2.1).</summary>
    public double GammaM3 { get; }
    /// <summary>Slip resistance at SLS, category B (EN 1993-1-8 Table 2.1).</summary>
    public double GammaM3Ser { get; }
    /// <summary>Preload of high-strength bolts (EN 1993-1-8 Table 2.1).</summary>
    public double GammaM7 { get; }

    public NationalAnnex(string name, string reference,
        double gM0, double gM1, double gM2, double gM3, double gM3ser, double gM7)
    {
        Name = name; Reference = reference;
        GammaM0 = gM0; GammaM1 = gM1; GammaM2 = gM2;
        GammaM3 = gM3; GammaM3Ser = gM3ser; GammaM7 = gM7;
    }

    /// <summary>EN 1993 recommended values.</summary>
    public static NationalAnnex Recommended { get; } = new(
        "Recommended (CEN)", "EN 1993-1-1:2005, EN 1993-1-8:2005",
        1.00, 1.00, 1.25, 1.25, 1.10, 1.10);

    /// <summary>
    /// The Netherlands: NEN-EN 1993-1-1+C2+A1/NB and NEN-EN 1993-1-8+C2/NB.
    /// TODO(verify): confirm every value against the current NB editions before release.
    /// </summary>
    public static NationalAnnex Netherlands { get; } = new(
        "Netherlands (NL)", "NEN-EN 1993-1-1/NB:2016, NEN-EN 1993-1-8/NB:2011",
        1.00, 1.00, 1.25, 1.25, 1.10, 1.10);
}
