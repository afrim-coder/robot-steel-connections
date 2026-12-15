using System;
using System.Collections.Generic;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Members;

/// <summary>
/// Pair of transverse load-bearing stiffeners, one each side of the web, directly over the support.
/// EN 1993-1-5 §9.1(2) and §9.4: effective section of stiffeners plus 15εtw of web each side,
/// buckling about the web plane with ℓ = 0.75hw and curve c. Units N, mm.
/// </summary>
public sealed record BearingStiffenerPair(double Bs, double Ts, double Snipe)
{
    /// <param name="contactWidth">Width of each stiffener in direct contact with the load path; defaults to bs − snipe.</param>
    public IEnumerable<CheckResult> Checks(ISection s, double fyBeam, double fyStiff, double fEd, NationalAnnex na,
        double? contactWidth = null)
    {
        double eps = Math.Sqrt(235.0 / fyBeam);
        double webStrip = 2 * 15 * eps * s.Tw + Ts;
        double area = 2 * Bs * Ts + webStrip * s.Tw;
        double inertia = Ts * Math.Pow(2 * Bs + s.Tw, 3) / 12 + (webStrip - Ts) * Math.Pow(s.Tw, 3) / 12;
        double radius = Math.Sqrt(inertia / area);
        double lcr = 0.75 * s.Hw;
        double lambda = lcr / radius / (93.9 * Math.Sqrt(235.0 / fyStiff));
        double phi = 0.5 * (1 + 0.49 * (lambda - 0.2) + lambda * lambda);
        double chi = Math.Min(1.0, 1 / (phi + Math.Sqrt(phi * phi - lambda * lambda)));
        double nbRd = chi * area * Math.Min(fyBeam, fyStiff) / na.GammaM1;

        yield return new CheckResult(
            $"Web stiffeners, buckling (2 × {Bs:0}×{Ts:0})", "EN 1993-1-5 §9.4, EN 1993-1-1 §6.3.1",
            "Nb,Rd = χ · A · fy / γM1,  ℓcr = 0.75 · hw, curve c",
            $"A = {area:0} mm², i = {radius:0.#} mm, λ̄ = {lambda:0.###}, χ = {chi:0.###} → {chi:0.###} · {area:0} · {Math.Min(fyBeam, fyStiff):0} / {na.GammaM1:0.00}",
            Math.Abs(fEd), nbRd, "N");

        double bc = Math.Min(contactWidth ?? Bs - Snipe, Bs - Snipe);
        double contact = 2 * bc * Ts;
        double crushRd = contact * fyStiff / na.GammaM0;
        yield return new CheckResult(
            $"Web stiffeners, end bearing (2 × {Bs:0}×{Ts:0})", "EN 1993-1-1 §6.2.4",
            "Nc,Rd = 2 · bc · ts · fy / γM0,  bc = contact width under the column",
            $"2 · {bc:0} · {Ts:0} · {fyStiff:0} / {na.GammaM0:0.00}",
            Math.Abs(fEd), crushRd, "N");
    }
}
