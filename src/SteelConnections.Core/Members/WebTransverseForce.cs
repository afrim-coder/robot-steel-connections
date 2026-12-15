using System;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Members;

/// <summary>
/// Resistance of an unstiffened (or transversely stiffened) web to a transverse force applied
/// through a flange, EN 1993-1-5 §6, load type (a): force resisted by shear in the web on both sides.
/// Units N, mm.
/// </summary>
public static class WebTransverseForce
{
    /// <param name="ss">Stiff bearing length (§6.3), mm.</param>
    /// <param name="stiffenerSpacing">Clear spacing a of transverse stiffeners; null for none.</param>
    public static CheckResult Resistance(ISection s, double fyw, double fyf, double ss, double fEd,
        NationalAnnex na, double? stiffenerSpacing = null)
    {
        double hw = s.Hw, tw = s.Tw, tf = s.Tf;
        double kF = stiffenerSpacing is double a ? 6 + 2 * Math.Pow(hw / a, 2) : 6.0;
        double fcr = 0.9 * kF * 210000.0 * Math.Pow(tw, 3) / hw;              // (6.5)
        double m1 = fyf * s.B / (fyw * tw);                                    // (6.8)
        double m2Full = 0.02 * Math.Pow(hw / tf, 2);                           // (6.9)

        double LyFor(double m2)
        {
            double ly = ss + 2 * tf * (1 + Math.Sqrt(m1 + m2));               // (6.10)
            return stiffenerSpacing is double aa ? Math.Min(ly, aa) : ly;
        }
        double ly = LyFor(m2Full);
        double lambdaF = Math.Sqrt(ly * tw * fyw / fcr);                       // (6.4)
        double m2 = m2Full;
        if (lambdaF <= 0.5)
        {
            m2 = 0;
            ly = LyFor(0);
            lambdaF = Math.Sqrt(ly * tw * fyw / fcr);
        }
        double chiF = Math.Min(0.5 / lambdaF, 1.0);                            // (6.3)
        double leff = chiF * ly;                                               // (6.2)
        double rd = fyw * leff * tw / na.GammaM1;                              // (6.1)

        return new CheckResult(
            $"Beam web, transverse force ({s.Name})", "EN 1993-1-5 §6.2, type (a)",
            "FRd = fyw · Leff · tw / γM1,  Leff = χF · ℓy",
            $"kF = {kF:0.##}, Fcr = {fcr / 1e3:0} kN, m1 = {m1:0.##}, m2 = {m2:0.##}, ℓy = {ly:0.#} mm, " +
            $"λF = {lambdaF:0.###}, χF = {chiF:0.###}, Leff = {leff:0.#} mm → {fyw:0} · {leff:0.#} · {tw:0.#} / {na.GammaM1:0.00}",
            Math.Abs(fEd), rd, "N");
    }

    /// <summary>
    /// Load type (b): force applied through one flange and transferred through the web directly to the other flange
    /// (e.g. a column above and a column below the beam). EN 1993-1-5 §6.1(2)b, (6.6) kF = 3.5 + 2(hw/a)².
    /// </summary>
    public static CheckResult ResistanceThroughWeb(ISection s, double fyw, double fyf, double ss, double fEd,
        NationalAnnex na, double? stiffenerSpacing = null)
    {
        double hw = s.Hw, tw = s.Tw, tf = s.Tf;
        double kF = 3.5 + (stiffenerSpacing is double a ? 2 * Math.Pow(hw / a, 2) : 0);
        double fcr = 0.9 * kF * 210000.0 * Math.Pow(tw, 3) / hw;
        double m1 = fyf * s.B / (fyw * tw);
        double LyFor(double m2) { double ly = ss + 2 * tf * (1 + Math.Sqrt(m1 + m2)); return stiffenerSpacing is double aa ? Math.Min(ly, aa) : ly; }
        double m2 = 0.02 * Math.Pow(hw / tf, 2);
        double ly = LyFor(m2);
        double lambdaF = Math.Sqrt(ly * tw * fyw / fcr);
        if (lambdaF <= 0.5) { m2 = 0; ly = LyFor(0); lambdaF = Math.Sqrt(ly * tw * fyw / fcr); }
        double chiF = Math.Min(0.5 / lambdaF, 1.0);
        double leff = chiF * ly;
        double rd = fyw * leff * tw / na.GammaM1;
        return new CheckResult(
            $"Beam web, force through the web ({s.Name})", "EN 1993-1-5 §6.2, type (b)",
            "FRd = fyw · Leff · tw / γM1,  kF = 3.5 + 2(hw/a)²",
            $"kF = {kF:0.##}, Fcr = {fcr / 1e3:0} kN, m1 = {m1:0.##}, m2 = {m2:0.##}, ℓy = {ly:0.#} mm, λF = {lambdaF:0.###}, χF = {chiF:0.###}, Leff = {leff:0.#} mm",
            Math.Abs(fEd), rd, "N");
    }

    /// <summary>
    /// Load type (c): force applied through one flange near an unstiffened beam END, resisted by shear in the web
    /// on one side only. EN 1993-1-5 §6.1(2)c, (6.6), §6.5(3) (6.11)–(6.13).
    /// </summary>
    /// <param name="c">Distance from the end of the stiff bearing to the beam end, mm.</param>
    public static CheckResult ResistanceNearEnd(ISection s, double fyw, double fyf, double ss, double c, double fEd, NationalAnnex na)
    {
        double hw = s.Hw, tw = s.Tw, tf = s.Tf;
        double kF = Math.Min(2 + 6 * (ss + c) / hw, 6);                         // (6.6)
        double fcr = 0.9 * kF * 210000.0 * Math.Pow(tw, 3) / hw;              // (6.5)
        double m1 = fyf * s.B / (fyw * tw);
        double le = Math.Min(kF * 210000.0 * tw * tw / (2 * fyw * hw), ss + c);  // (6.13)
        double LyFor(double m2) => Math.Min(
            le + tf * Math.Sqrt(m1 / 2 + Math.Pow(le / tf, 2) + m2),          // (6.11)
            le + tf * Math.Sqrt(m1 + m2));                                     // (6.12)
        double m2 = 0.02 * Math.Pow(hw / tf, 2);
        double ly = LyFor(m2);
        double lambdaF = Math.Sqrt(ly * tw * fyw / fcr);
        if (lambdaF <= 0.5) { m2 = 0; ly = LyFor(0); lambdaF = Math.Sqrt(ly * tw * fyw / fcr); }
        double chiF = Math.Min(0.5 / lambdaF, 1.0);
        double leff = chiF * ly;
        double rd = fyw * leff * tw / na.GammaM1;
        // Far from the end the web behaves as type (a) (load resisted on both sides); a beam end can never be stronger.
        double rdA = Resistance(s, fyw, fyf, ss, 0, na).Rd;
        string capNote = rdA < rd ? $"; capped at the continuous-web value (type (a)) {rdA / 1e3:0.0} kN" : "";
        rd = Math.Min(rd, rdA);
        return new CheckResult(
            $"Beam web at beam end, transverse force ({s.Name})", "EN 1993-1-5 §6.2, type (c)",
            "FRd = fyw · Leff · tw / γM1,  kF = 2 + 6(ss + c)/hw ≤ 6,  ℓy = min((6.11), (6.12))",
            $"ss = {ss:0} mm, c = {c:0} mm, kF = {kF:0.##}, Fcr = {fcr / 1e3:0} kN, ℓe = {le:0.#} mm, m1 = {m1:0.##}, m2 = {m2:0.##}, " +
            $"ℓy = {ly:0.#} mm, λF = {lambdaF:0.###}, χF = {chiF:0.###}, Leff = {leff:0.#} mm{capNote}",
            Math.Abs(fEd), rd, "N");
    }

    /// <summary>Interaction of transverse force, bending moment and axial force, EN 1993-1-5 §7.2 (7.2).</summary>
    public static CheckResult Interaction(double eta1, double eta2) =>
        new("Beam web, transverse force + bending", "EN 1993-1-5 §7.2 (7.2)",
            "η2 + 0.8 · η1 ≤ 1.4",
            $"{eta2:0.###} + 0.8 · {eta1:0.###}",
            eta2 + 0.8 * eta1, 1.4, "-");
}
