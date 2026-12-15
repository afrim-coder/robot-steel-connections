using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Connections.CapPlate;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Joints;

/// <summary>
/// Turns a recognised joint into the input of the cap plate design.
///
/// Axis mapping. The connection uses x = along the beam, y = across the beam. Robot gives column
/// forces in the column's local axes, where My/Vz act in the local x-z plane and Mz/Vy in x-y:
///   local z along the beam:  Vx = Vz, MAboutY = My;  Vy = Vy, MAboutX = Mz;  column depth H lies along the beam
///   local y along the beam:  Vx = Vy, MAboutY = Mz;  Vy = Vz, MAboutX = My;  column width B lies along the beam
/// The checks use absolute values of shears and moments, so the direction (sign) does not matter.
/// A column at any other angle to the beam is refused.
/// </summary>
public sealed record CapPlateInput(CapPlateMembers Members, IReadOnlyList<CapPlateForces> Forces)
{
    public static CapPlateInput? TryCreate(BeamOverColumn joint, out string reason)
    {
        reason = "";
        var (c, b) = (joint.Column, joint.BeamA);
        if (c.Section.Shape != SectionShape.Box) return Fail($"the column {c.Section.Name} is not a square or rectangular hollow section", out reason);
        if (Math.Abs(c.Section.Tw - c.Section.Tf) > 0.01) return Fail("the column walls have different thicknesses", out reason);
        if (joint.Forces.Count == 0) return Fail("there are no ULS combinations", out reason);

        double alongZ = Math.Abs(c.Zx * b.Dx + c.Zy * b.Dy);   // |cos| of the angle between local z and the beam
        bool zAlongBeam = alongZ > 0.9999;
        if (!zAlongBeam && alongZ > 0.01)
        {
            double angle = Math.Acos(Math.Min(1, alongZ)) * 180 / Math.PI;
            return Fail($"the column is turned at an angle to the beam ({Math.Min(angle, 90 - angle):0.#}°). Only square joints are supported", out reason);
        }
        if (c.Zx * c.Zx + c.Zy * c.Zy < 0.99) return Fail("the column's local axes could not be read", out reason);

        SteelGrade beamSteel, columnSteel;
        try { beamSteel = SteelGrade.Parse(b.Material); columnSteel = SteelGrade.Parse(c.Material); }
        catch (ArgumentException ex) { return Fail(ex.Message, out reason); }

        var s = b.Section;
        var members = new CapPlateMembers(
            new ISection(s.Name, s.H, s.B, s.Tw, s.Tf, s.R), beamSteel,
            new RhsSection(c.Section.Name, zAlongBeam ? c.Section.H : c.Section.B, zAlongBeam ? c.Section.B : c.Section.H, c.Section.Tw), columnSteel);

        var forces = joint.Forces.Select(f => zAlongBeam
            ? new CapPlateForces(f.CaseName, -f.ColumnCompression, f.ColumnVz, f.ColumnVy, f.ColumnMy, f.ColumnMz, f.BeamMyMax, VBeam: f.BeamVzMax, NOpposite: -f.OppositeCompression)
            : new CapPlateForces(f.CaseName, -f.ColumnCompression, f.ColumnVy, f.ColumnVz, f.ColumnMz, f.ColumnMy, f.BeamMyMax, VBeam: f.BeamVzMax, NOpposite: -f.OppositeCompression)).ToList();
        return new CapPlateInput(members, forces);
    }

    private static CapPlateInput? Fail(string why, out string reason) { reason = why; return null; }
}
