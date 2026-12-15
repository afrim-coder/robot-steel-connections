using System;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Welds;

/// <summary>Fillet weld resistance, EN 1993-1-8 §4.5.3. Stresses in N/mm², throat a in mm.</summary>
public sealed class FilletWeld
{
    private readonly SteelGrade _steel;
    private readonly double _tWeakerPart;
    private readonly NationalAnnex _na;

    /// <param name="steel">Weaker of the connected parts.</param>
    /// <param name="tWeakerPart">Thickness of the weaker part, mm (for fu).</param>
    public FilletWeld(SteelGrade steel, double tWeakerPart, NationalAnnex na)
    { _steel = steel; _tWeakerPart = tWeakerPart; _na = na; }

    private double Fu => _steel.Fu(_tWeakerPart);

    /// <summary>Simplified method §4.5.3.3: resistance per unit length, Fw,Rd = fvw,d · a (N/mm).</summary>
    public CheckResult Simplified(double fwEdPerLength, double a)
    {
        double fvwd = Fu / (Math.Sqrt(3) * _steel.BetaW * _na.GammaM2);
        double rd = fvwd * a;
        return new CheckResult(
            $"Fillet weld, simplified (a = {a:0.#} mm)", "EN 1993-1-8 §4.5.3.3",
            "Fw,Rd = fu / (√3 · βw · γM2) · a",
            $"{Fu:0} / (√3 · {_steel.BetaW:0.00} · {_na.GammaM2:0.00}) · {a:0.#}",
            fwEdPerLength, rd, "N/mm");
    }

    /// <summary>Directional method §4.5.3.2: both conditions of eq. (4.1); returns the governing one.</summary>
    public CheckResult Directional(double sigmaPerp, double tauPerp, double tauPar)
    {
        double vm = Math.Sqrt(sigmaPerp * sigmaPerp + 3 * (tauPerp * tauPerp + tauPar * tauPar));
        double rd1 = Fu / (_steel.BetaW * _na.GammaM2);
        double rd2 = 0.9 * Fu / _na.GammaM2;
        double u1 = vm / rd1, u2 = Math.Abs(sigmaPerp) / rd2;
        return u1 >= u2
            ? new CheckResult("Fillet weld, directional", "EN 1993-1-8 §4.5.3.2 (4.1)",
                "√(σ⊥² + 3(τ⊥² + τ∥²)) ≤ fu / (βw · γM2)",
                $"√({sigmaPerp:0.#}² + 3({tauPerp:0.#}² + {tauPar:0.#}²)) ≤ {Fu:0} / ({_steel.BetaW:0.00} · {_na.GammaM2:0.00})",
                vm, rd1, "N/mm²")
            : new CheckResult("Fillet weld, directional (σ⊥)", "EN 1993-1-8 §4.5.3.2 (4.1)",
                "σ⊥ ≤ 0.9 · fu / γM2",
                $"{Math.Abs(sigmaPerp):0.#} ≤ 0.9 · {Fu:0} / {_na.GammaM2:0.00}",
                Math.Abs(sigmaPerp), rd2, "N/mm²");
    }
}
