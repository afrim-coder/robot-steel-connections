using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Loads;

/// <summary>
/// Runs every design check for every combination and keeps, for each check, the combination
/// that gives the highest utilization. A single "worst" combination is rarely governing for
/// all checks (e.g. max hogging moment vs. max shear vs. max tension), so the report shows
/// the governing combination per check.
/// </summary>
public static class GoverningCaseSelector
{
    public sealed record Outcome(IReadOnlyList<CheckResult> Governing)
    {
        public CheckResult? Critical => Governing.OrderByDescending(c => c.Utilization).FirstOrDefault();
        public bool AllPass => Governing.All(c => c.Passes);
    }

    /// <param name="combinations">Forces at the connection for each ULS combination.</param>
    /// <param name="runChecks">The connection's checks for one force set. Check names must be stable across force sets.</param>
    public static Outcome Select(IEnumerable<ForceSet> combinations, Func<ForceSet, IEnumerable<CheckResult>> runChecks)
    {
        var best = new Dictionary<string, CheckResult>();
        var order = new List<string>();
        foreach (var f in combinations)
        {
            foreach (var c in runChecks(f))
            {
                if (!best.TryGetValue(c.Name, out var current))
                {
                    order.Add(c.Name);
                    best[c.Name] = c.WithCombination(f.CaseName);
                }
                else if (c.Utilization > current.Utilization)
                {
                    best[c.Name] = c.WithCombination(f.CaseName);
                }
            }
        }
        return new Outcome(order.Select(n => best[n]).ToList());
    }
}
