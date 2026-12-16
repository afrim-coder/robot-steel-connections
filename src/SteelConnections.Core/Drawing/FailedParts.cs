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
    [ThreadStatic] private static bool _fitOnly, _none;

    /// <summary>Makes drawings without any red: for a connection that is not complete.</summary>
    public static T DrawPlain<T>(Func<T> draw)
    {
        bool before = _none;
        _none = true;
        try { return draw(); }
        finally { _none = before; }
    }
    internal static IEnumerable<CheckResult> Fit(IEnumerable<CheckResult> checks) => _none ? Enumerable.Empty<CheckResult>() : checks;

    /// <summary>Makes drawings with (false) or without (true) the failing strength checks in red.</summary>
    public static T Draw<T>(bool fitOnly, Func<T> draw)
    {
        bool before = _fitOnly;
        _fitOnly = fitOnly;
        try { return draw(); }
        finally { _fitOnly = before; }
    }

    internal static IEnumerable<CheckResult> Strength(IEnumerable<CheckResult> checks) => _fitOnly || _none ? Enumerable.Empty<CheckResult>() : checks;
}
