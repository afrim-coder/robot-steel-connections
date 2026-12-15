using System;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Components;

/// <summary>
/// Equivalent T-stub flange in tension, EN 1993-1-8 §6.2.4 Table 6.2 (prying assumed possible,
/// i.e. Lb ≤ Lb*, which is the usual case for short bolts through plates). Units N, mm.
/// </summary>
public static class TStub
{
    /// <param name="leff">Effective length of the T-stub (both modes taken equal here; caller passes the governing value).</param>
    /// <param name="tf">Flange (plate) thickness.</param>
    /// <param name="m">Distance from bolt centre to the plastic hinge line (0.8·weld or 0.8·root radius from the web face).</param>
    /// <param name="e">Edge distance from bolt centre to plate edge, perpendicular to the T-stub web.</param>
    /// <param name="ftRdTotal">Σ Ft,Rd of the bolts in the T-stub.</param>
    public static CheckResult Resistance(string name, double leff, double tf, double fy, double m, double e,
        double ftRdTotal, double ftEd, NationalAnnex na)
    {
        double n = Math.Min(e, 1.25 * m);
        double mpl = 0.25 * leff * tf * tf * fy / na.GammaM0;
        double f1 = 4 * mpl / m;                         // Mode 1, method 1
        double f2 = (2 * mpl + n * ftRdTotal) / (m + n); // Mode 2
        double f3 = ftRdTotal;                           // Mode 3
        double rd = Math.Min(f1, Math.Min(f2, f3));
        string mode = rd == f1 ? "Mode 1" : rd == f2 ? "Mode 2" : "Mode 3";

        return new CheckResult(
            $"{name}, T-stub in tension ({mode})", "EN 1993-1-8 §6.2.4 Table 6.2",
            "FT,Rd = min(4·Mpl,1/m ; (2·Mpl,2 + n·ΣFt,Rd)/(m+n) ; ΣFt,Rd),  Mpl = 0.25·ℓeff·tf²·fy/γM0",
            $"ℓeff = {leff:0} mm, tf = {tf:0.#} mm, m = {m:0.#} mm, n = {n:0.#} mm → " +
            $"FT,1 = {f1 / 1e3:0.0} kN, FT,2 = {f2 / 1e3:0.0} kN, FT,3 = {f3 / 1e3:0.0} kN",
            Math.Abs(ftEd), rd, "N");
    }

    /// <summary>Effective length per bolt for an end/edge bolt row: min(circular, non-circular) patterns, EN 1993-1-8 Table 6.6 (end plate, outer row).</summary>
    public static double LeffPerBolt(double m, double e, double maxWidth) =>
        Math.Min(Math.Min(2 * Math.PI * m, 4 * m + 1.25 * e), maxWidth);
}
