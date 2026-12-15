using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Components;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Sections;
using SteelConnections.Core.Welds;

namespace SteelConnections.Core.Connections.BasePlate;

/// <summary>Concrete strength class for the foundation (EN 1992-1-1 Table 3.1).</summary>
public sealed record Concrete(string Name, double Fck)
{
    public static Concrete C20_25 { get; } = new("C20/25", 20);
    public static Concrete C25_30 { get; } = new("C25/30", 25);
    public static Concrete C30_37 { get; } = new("C30/37", 30);
    /// <summary>fcd = αcc · fck / γc with αcc = 1.0 (NL NA) and γc = 1.5.</summary>
    public double Fcd => 1.0 * Fck / 1.5;
}

/// <summary>
/// Pinned column base for a square/rectangular hollow section: column welded all round to a base plate,
/// four anchor bolts at (±Px/2, ±Py/2), grout under the plate. x = column local "H" direction.
/// </summary>
public sealed record BasePlateGeometry(
    double Tp, double Lp, double Bp, SteelGrade PlateSteel,
    BoltSize Anchor, BoltGrade AnchorGrade, double Px, double Py,
    double WeldThroat, Concrete Concrete, double GroutThickness = 30,
    double? FoundationL = null, double? FoundationB = null) : IConnectionGeometry
{
    public string Describe() =>
        $"Base plate {Lp:0}×{Bp:0}×{Tp:0} {PlateSteel}, 4 anchors {Anchor} {AnchorGrade} ({Px:0} × {Py:0}), " +
        $"weld a = {WeldThroat:0}, {Concrete.Name}, grout {GroutThickness:0} mm";
}

public sealed record BasePlateMembers(RhsSection Column, SteelGrade ColumnSteel);

/// <summary>Column forces at the base. N tension positive; Vx, Vy shears; M must be ~0 for a pinned base.</summary>
public sealed record BasePlateForces(string CaseName, double N, double Vx, double Vy, double Mx = 0, double My = 0);

public sealed record BasePlateDesign(BasePlateMembers Members, BasePlateGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing, GoverningCaseSelector.Outcome Outcome, IReadOnlyList<string> Warnings)
{
    public bool Passes => Detailing.All(d => d.Passes) && Outcome.AllPass;
}

public static class BasePlateChecks
{
    /// <summary>Joint bearing strength fjd = βj · α · fcd, EN 1993-1-8 §6.2.5(7) with EN 1992-1-1 (6.63).</summary>
    public static (double Fjd, double Alpha, string Text) BearingStrength(BasePlateGeometry g)
    {
        double alpha = 1.0;
        if (g.FoundationL is double fl && g.FoundationB is double fb)
        {
            // Ac1 limited to the similar area that fits in the foundation (concentric)
            double k = Math.Min(fl / g.Lp, fb / g.Bp);
            alpha = Math.Min(Math.Max(k, 1.0), 3.0);  // sqrt(Ac1/Ac0) for a similar shape = k
        }
        double betaJ = 2.0 / 3.0;
        double fjd = betaJ * alpha * g.Concrete.Fcd;
        return (fjd, alpha, $"fjd = βj · α · fcd = 0.667 · {alpha:0.##} · {g.Concrete.Fcd:0.##} = {fjd:0.##} N/mm²");
    }

    public static IEnumerable<CheckResult> Detailing(BasePlateMembers mem, BasePlateGeometry g)
    {
        double d0 = g.Anchor.D0 + 4; // anchor holes are usually oversized: d + 6 mm
        yield return Detail("Detailing: anchor edge distance (x)", "EN 1993-1-8 Table 3.3", "(Lp − Px)/2 ≥ 1.2·d0", 1.2 * d0, (g.Lp - g.Px) / 2);
        yield return Detail("Detailing: anchor edge distance (y)", "EN 1993-1-8 Table 3.3", "(Bp − Py)/2 ≥ 1.2·d0", 1.2 * d0, (g.Bp - g.Py) / 2);
        // Corner anchors only need to clear the column weld in one direction.
        double clearX = mem.Column.H + 2 * g.WeldThroat * Math.Sqrt(2) + g.Anchor.Dm + 10;
        double clearY = mem.Column.B + 2 * g.WeldThroat * Math.Sqrt(2) + g.Anchor.Dm + 10;
        yield return g.Px / clearX >= g.Py / clearY
            ? Detail("Detailing: anchors clear of column weld", "Fabrication", "Px ≥ hc + 2·a·√2 + dm + 10 (or the same across in y)", clearX, g.Px)
            : Detail("Detailing: anchors clear of column weld", "Fabrication", "Py ≥ bc + 2·a·√2 + dm + 10 (or the same across in x)", clearY, g.Py);
        yield return Detail("Detailing: grout thickness", "EN 1993-1-8 §6.2.5(7)",
            "tg ≤ 0.2 · min(Lp, Bp) for βj = 2/3", g.GroutThickness, 0.2 * Math.Min(g.Lp, g.Bp));
    }

    public static IEnumerable<CheckResult> Run(BasePlateMembers mem, BasePlateGeometry g, BasePlateForces f, NationalAnnex na)
    {
        var col = mem.Column;
        double fyP = g.PlateSteel.Fy(g.Tp), fuP = g.PlateSteel.Fu(g.Tp);
        var (fjd, _, fjdText) = BearingStrength(g);

        // --- Compression: T-stubs in compression around the column walls, EN 1993-1-8 §6.2.5
        double c = g.Tp * Math.Sqrt(fyP / (3 * fjd * na.GammaM0));
        double outerL = Math.Min(col.H + 2 * c, g.Lp), outerB = Math.Min(col.B + 2 * c, g.Bp);
        double innerL = Math.Max(0, col.H - 2 * col.T - 2 * c), innerB = Math.Max(0, col.B - 2 * col.T - 2 * c);
        double aeff = outerL * outerB - innerL * innerB;
        double ncRd = aeff * fjd;
        yield return new CheckResult("Base plate in compression (T-stubs)", "EN 1993-1-8 §6.2.5, (6.5)",
            "Nc,Rd = Aeff · fjd,  c = tp · √(fy / (3 · fjd · γM0))",
            $"{fjdText}; c = {c:0.#} mm; Aeff = {outerL:0}·{outerB:0} − {innerL:0}·{innerB:0} = {aeff:0} mm²",
            Math.Max(0, -f.N), ncRd, "N");

        // --- Shear: friction + anchors, EN 1993-1-8 §6.2.2(6)-(8)
        double vEd = Math.Sqrt(f.Vx * f.Vx + f.Vy * f.Vy);
        double ffRd = 0.20 * Math.Max(0, -f.N);
        double alphaB = 0.44 - 0.0003 * g.AnchorGrade.Fyb;
        double fvbRd = alphaB * g.AnchorGrade.Fub * g.Anchor.As / na.GammaM2;
        var bolt = new BoltResistance(g.Anchor, g.AnchorGrade, na);
        double eX = (g.Lp - g.Px) / 2, eY = (g.Bp - g.Py) / 2;
        var pos = new BoltPosition(true, true, Math.Min(eX, eY), Math.Min(eX, eY), Math.Min(g.Px, g.Py), Math.Min(g.Px, g.Py));
        double fbRd = bolt.Bearing(0, g.Tp, fuP, pos).Rd;
        double perAnchor = Math.Min(fvbRd, fbRd);
        double vRd = ffRd + 4 * perAnchor;
        yield return new CheckResult("Base shear (friction + anchors)", "EN 1993-1-8 §6.2.2(6)-(8)",
            "Fv,Rd = Cf,d · Nc,Ed + n · min(Fvb,Rd ; Fb,Rd),  Fvb,Rd = αb · fub · As / γM2,  αb = 0.44 − 0.0003·fyb",
            $"0.20 · {Math.Max(0, -f.N) / 1e3:0.0} kN + 4 · min({fvbRd / 1e3:0.0} ; {fbRd / 1e3:0.0}) kN",
            vEd, vRd, "N");

        // --- Uplift: anchors in tension and base plate T-stub (anchorage in concrete is EN 1992-4, not checked here)
        if (f.N > 0)
        {
            double ftEd = f.N / 4;
            yield return Rename(bolt.Tension(ftEd), "Anchor tension");
            double m = (g.Px - col.H) / 2 - 0.8 * g.WeldThroat * Math.Sqrt(2);
            if (m > 0)
            {
                double leff = Math.Min(g.Bp, 2 * TStub.LeffPerBolt(m, eX, g.Bp / 2));
                // Long anchors: no prying (Lb > Lb*), so mode 1-2 combined: FT,1-2 = 2·Mpl,1/m
                double mpl = 0.25 * leff * g.Tp * g.Tp * fyP / na.GammaM0;
                double rd = Math.Min(2 * mpl / m, 2 * bolt.Tension(0).Rd);
                yield return new CheckResult("Base plate in bending under uplift", "EN 1993-1-8 §6.2.4 Table 6.2 (no prying)",
                    "FT,1-2,Rd = 2 · Mpl,1,Rd / m",
                    $"ℓeff = {leff:0} mm, m = {m:0.#} mm, Mpl = {mpl / 1e6:0.00} kNm", f.N / 2, rd, "N");
            }
        }

        // --- Column-to-plate weld: shear (and tension if any); compression by bearing through the weld conservatively
        var weld = new FilletWeld(mem.ColumnSteel, Math.Min(col.T, g.Tp), na);
        double L = col.Perimeter;
        double fPerp = Math.Abs(f.N) / L;
        double fPar = vEd / L;
        yield return Rename(weld.Simplified(Math.Sqrt(fPerp * fPerp + fPar * fPar), g.WeldThroat), "Column to base plate weld");
    }

    private static CheckResult Detail(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");

    private static CheckResult Rename(CheckResult c, string prefix) => c with { Name = $"{prefix}: {c.Name}" };
}

public static class BasePlateDesigner
{
    public static BasePlateDesign Verify(BasePlateMembers mem, BasePlateGeometry g, IReadOnlyList<BasePlateForces> combos, NationalAnnex na)
    {
        var warnings = new List<string>();
        if (combos.Any(c => Math.Abs(c.Mx) > 1e6 || Math.Abs(c.My) > 1e6))
            warnings.Add("Column moment at the base exceeds 1 kNm: this pinned base design ignores it.");
        if (combos.Any(c => c.N > 0))
            warnings.Add("Uplift: anchorage in the concrete (EN 1992-4) is not checked.");
        var byName = combos.ToDictionary(c => c.CaseName);
        var outcome = GoverningCaseSelector.Select(
            combos.Select(c => new ForceSet(c.CaseName, c.N, c.Vx, c.Vy, 0, c.My, c.Mx)),
            fs => BasePlateChecks.Run(mem, g, byName[fs.CaseName], na));
        return new BasePlateDesign(mem, g, BasePlateChecks.Detailing(mem, g).ToList(), outcome, warnings);
    }

    /// <summary>Lightest passing plate: anchors M16–M24 (4.6, then 8.8), plate 10–40 mm, weld 4–8 mm.</summary>
    public static BasePlateDesign Design(BasePlateMembers mem, IReadOnlyList<BasePlateForces> combos, NationalAnnex na,
        Concrete? concrete = null, SteelGrade? plateSteel = null)
    {
        concrete ??= Concrete.C20_25;
        plateSteel ??= SteelGrade.S355;
        var col = mem.Column;
        BasePlateDesign? best = null, fallback = null;
        double bestScore = double.MaxValue, fallbackU = double.MaxValue;
        foreach (var grade in new[] { BoltGrade.G4_6, BoltGrade.G8_8 })
        foreach (var name in new[] { "M16", "M20", "M24" })
        foreach (var a in new double[] { 4, 5, 6, 8 })
        foreach (var tp in new double[] { 10, 12, 15, 20, 25, 30, 35, 40 })
        {
            var b = BoltSize.Get(name);
            double edge = Math.Ceiling(1.5 * (b.D0 + 4) / 5) * 5;
            double px = Math.Ceiling((col.H + 2 * a * Math.Sqrt(2) + b.Dm + 10) / 5) * 5;
            double py = Math.Ceiling((col.B + 2 * a * Math.Sqrt(2) + b.Dm + 10) / 5) * 5;
            var g = new BasePlateGeometry(tp, px + 2 * edge, py + 2 * edge, plateSteel, b, grade, px, py, a, concrete);
            var d = Verify(mem, g, combos, na);
            double u = d.Outcome.Critical?.Utilization ?? 0;
            if (u < fallbackU) { fallbackU = u; fallback = d; }
            if (!d.Passes) continue;
            double score = g.Lp * g.Bp * tp + Array.IndexOf(new[] { "M16", "M20", "M24" }, name) * 20_000
                           + (grade == BoltGrade.G8_8 ? 15_000 : 0) + a * 2_000;
            if (score < bestScore) { bestScore = score; best = d; }
            break;
        }
        return best ?? fallback!;
    }
}
