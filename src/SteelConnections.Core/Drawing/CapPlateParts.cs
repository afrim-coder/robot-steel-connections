using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;

namespace SteelConnections.Core.Drawing;

[Flags]
public enum CapPlatePart { None = 0, Bolts = 1, Plate = 2, Beam = 4, ColumnWeld = 8, Stiffeners = 16 }

/// <summary>Tells which parts to draw in red: those named by a failing check.</summary>
public static class CapPlateParts
{
    private static readonly (string Prefix, CapPlatePart Part)[] Map =
    {
        ("Bolt ", CapPlatePart.Bolts),
        ("Detailing: plate e", CapPlatePart.Bolts | CapPlatePart.Plate),
        ("Detailing: beam flange edge", CapPlatePart.Bolts),
        ("Detailing: bolt", CapPlatePart.Bolts),
        ("Detailing: stiffener", CapPlatePart.Stiffeners),
        ("Punching shear, cap plate", CapPlatePart.Plate),
        ("Bearing, cap plate", CapPlatePart.Plate),
        ("Cap plate in bending", CapPlatePart.Plate),
        ("Punching shear, beam flange", CapPlatePart.Beam),
        ("Bearing, beam flange", CapPlatePart.Beam),
        ("Beam ", CapPlatePart.Beam),
        ("Column to cap plate weld", CapPlatePart.ColumnWeld),
        ("Web stiffeners", CapPlatePart.Stiffeners),
        ("Stiffener to web welds", CapPlatePart.Stiffeners),
        ("Load spread", CapPlatePart.Stiffeners),
    };

    public static CapPlatePart For(string checkName) =>
        Map.Where(m => checkName.StartsWith(m.Prefix, StringComparison.Ordinal)).Select(m => m.Part).FirstOrDefault();

    /// <summary>Failing parts. The beam's own member check is left out: it has its own warning.</summary>
    public static CapPlatePart Failing(CapPlateDesign d) =>
        FailedParts.Fit(d.Detailing).Concat(FailedParts.Strength(d.Outcome.Governing).Where(c => !CapPlateDesign.IsMemberCheck(c)))
            .Where(c => !c.Passes).Aggregate(CapPlatePart.None, (all, c) => all | For(c.Name));
}
