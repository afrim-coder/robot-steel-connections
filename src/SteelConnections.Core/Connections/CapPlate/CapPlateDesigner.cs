using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Members;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Connections.CapPlate;

/// <summary>Result of verifying (or designing) one cap plate connection over all ULS combinations.</summary>
public sealed record CapPlateDesign(
    CapPlateMembers Members,
    CapPlateGeometry Geometry,
    IReadOnlyList<CheckResult> Detailing,
    GoverningCaseSelector.Outcome Outcome,
    NationalAnnex Annex)
{
    /// <summary>Connection checks only; the beam member check is informational and does not fail the connection.</summary>
    public bool ConnectionPasses =>
        Detailing.All(d => d.Passes) &&
        Outcome.Governing.Where(c => !IsMemberCheck(c)).All(c => c.Passes);

    public bool BeamMemberPasses => Outcome.Governing.Where(IsMemberCheck).All(c => c.Passes);

    public static bool IsMemberCheck(CheckResult c) => c.Name.StartsWith("Beam bending at the support");

    public CheckResult? CriticalConnectionCheck =>
        Outcome.Governing.Where(c => !IsMemberCheck(c)).OrderByDescending(c => c.Utilization).FirstOrDefault();
}

public static class CapPlateDesigner
{
    /// <summary>Verify a given geometry against all combinations; governing combination per check.</summary>
    public static CapPlateDesign Verify(CapPlateMembers mem, CapPlateGeometry g,
        IReadOnlyList<CapPlateForces> combinations, NationalAnnex na)
    {
        var detailing = CapPlateChecks.Detailing(mem, g).ToList();
        var byName = combinations.ToDictionary(c => c.CaseName);
        var forceSets = combinations.Select(c => new ForceSet(c.CaseName, c.NColumn, c.Vx, c.Vy, 0, c.MAboutY, c.MAboutX));
        var outcome = GoverningCaseSelector.Select(forceSets, fs => CapPlateChecks.Run(mem, g, byName[fs.CaseName], na));
        return new CapPlateDesign(mem, g, detailing, outcome, na);
    }

    private static double Up5(double x) => Math.Ceiling(x / 5.0) * 5.0;

    /// <summary>
    /// Proposes the lightest passing geometry: bolts M16–M24 8.8, plate 10–40 mm, column weld 4–10 mm,
    /// then web stiffeners (with stiffener welds 4–8 mm) if the unstiffened web fails. Returns the best candidate even if nothing passes,
    /// so the report can show why.
    /// </summary>
    public static CapPlateDesign Design(CapPlateMembers mem, IReadOnlyList<CapPlateForces> combinations,
        NationalAnnex na, SteelGrade? plateSteel = null, bool contactBearing = false,
        double? beamEndDistance = null, double skewDeg = 0)
    {
        plateSteel ??= mem.BeamSteel;
        var beam = mem.Beam;
        var col = mem.Column;
        double[] tps = { 10, 12, 15, 20, 25, 30, 35, 40 };
        double[] welds = { 4, 5, 6, 8, 10 };
        string[] bolts = { "M16", "M20", "M24" };

        var stiffenerOptions = new List<BearingStiffenerPair?> { null };
        double bsMax = Math.Floor(((beam.B - beam.Tw) / 2 - 5) / 5) * 5;
        foreach (var ts in new double[] { 8, 10, 12, 15, 20 })
            stiffenerOptions.Add(new BearingStiffenerPair(bsMax, ts, Snipe: Up5(beam.R + 5)));

        CapPlateDesign? best = null;
        double bestScore = double.MaxValue;
        CapPlateDesign? fallback = null;
        double fallbackUtil = double.MaxValue;

        double[] stiffWelds = { 4, 5, 6, 8 };
        foreach (var stiff in stiffenerOptions)
        foreach (var aSt in stiff is null ? new double[] { 4 } : stiffWelds)
        foreach (var bName in bolts)
        foreach (var a in welds)
        foreach (var tp in tps)
        {
            var b = BoltSize.Get(bName);
            double e = Up5(1.5 * b.D0);
            double gauge = beam.B - 2 * e;
            double clear = col.H + 2 * a * Math.Sqrt(2) + b.Dm;
            double cos = Math.Cos(Math.Abs(skewDeg) * Math.PI / 180), sin = Math.Sin(Math.Abs(skewDeg) * Math.PI / 180);
            double pitch = Up5((clear + gauge * sin) / cos);                // nearest bolt clears the column weld
            double lp = Up5(pitch * cos + gauge * sin + 2 * e);             // plate square to the column
            double bp = Math.Max(beam.B, Up5(pitch * sin + gauge * cos + 2 * e));
            var geom = new CapPlateGeometry(tp, lp, bp, plateSteel, b, BoltGrade.G8_8,
                pitch, gauge, a, stiff, aSt, contactBearing, beamEndDistance, skewDeg);
            var d = Verify(mem, geom, combinations, na);

            double util = d.CriticalConnectionCheck?.Utilization ?? double.MaxValue;
            if (util < fallbackUtil) { fallbackUtil = util; fallback = d; }
            if (!d.ConnectionPasses) continue;

            // Score: steel volume (plate + stiffeners) plus a penalty per bolt size step and per stiffener.
            double score = geom.Lp * geom.Bp * tp
                           + (stiff is { } s ? 2 * s.Bs * s.Ts * beam.Hw + 50_000 : 0)
                           + Array.IndexOf(bolts, bName) * 20_000 + a * 2_000 + aSt * 3_000;
            if (score < bestScore) { bestScore = score; best = d; }
            break; // thicker plates with the same bolts/weld only get heavier
        }
        return best ?? fallback!;
    }
}
