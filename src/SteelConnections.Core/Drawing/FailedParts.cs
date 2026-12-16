using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Drawing;

/// <summary>
/// Which failing checks the drawings show in red. While the user is still modelling, only what does not fit
/// (spacing and clearance) is red. Strength is shown after the calculation.
/// </summary>
public static class FailedParts
{
    [ThreadStatic] private static bool _fitOnly;

    /// <summary>Makes drawings with (false) or without (true) the failing strength checks in red.</summary>
    public static T Draw<T>(bool fitOnly, Func<T> draw)
    {
        bool before = _fitOnly;
        _fitOnly = fitOnly;
        try { return draw(); }
        finally { _fitOnly = before; }
    }

    internal static IEnumerable<CheckResult> Strength(IEnumerable<CheckResult> checks) => _fitOnly ? Enumerable.Empty<CheckResult>() : checks;
}
