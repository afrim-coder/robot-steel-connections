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
/// At any other angle the forces are turned into these axes. Robot's My and Mz are then the parts of one moment vector about
/// the local axes y and z = x × y (checked against the model: at node 30 they give exactly the beam's end forces).
/// </summary>
/// <param name="SkewDeg">Angle from the nearest column axis to the beam, degrees, counterclockwise seen from above. 0 for a square joint.</param>
public sealed record CapPlateInput(CapPlateMembers Members, IReadOnlyList<CapPlateForces> Forces, double SkewDeg = 0)
{
    /// <summary>Further turned, the checks of the plate and the column weld along the beam no longer fit. Degrees.</summary>
    private const double MaxSkew = 30;

    public static CapPlateInput? TryCreate(BeamOverColumn joint, out string reason)
    {
        reason = "";
        var (c, b) = (joint.Column, joint.BeamA);
        if (c.Section.Shape != SectionShape.Box) return Fail($"the column {c.Section.Name} is not a square or rectangular hollow section", out reason);
        if (Math.Abs(c.Section.Tw - c.Section.Tf) > 0.01) return Fail("the column walls have different thicknesses", out reason);
        if (joint.Forces.Count == 0) return Fail("there are no ULS combinations", out reason);

        double alongZ = Math.Abs(c.Zx * b.Dx + c.Zy * b.Dy);   // |cos| of the angle between local z and the beam
        if (c.Zx * c.Zx + c.Zy * c.Zy < 0.99) return Fail("the column's local axes could not be read", out reason);
        bool zAlongBeam = alongZ > Math.Sqrt(0.5), square = alongZ is > 0.9999 or < 0.01;
        // Local y = z × x, with x from the start to the end of the bar
        double up = (c.NodeIsStart ? 1 : -1) * Math.Sign(c.Dz), yx = c.Zy * up, yy = -c.Zx * up;
        double skew = 0;
        if (!square)
        {
            var (ax, ay) = zAlongBeam ? (c.Zx, c.Zy) : (yx, yy);
            skew = Math.Round(Math.Atan((ax * b.Dy - ay * b.Dx) / (ax * b.Dx + ay * b.Dy)) * 180 / Math.PI, 2);
            if (Math.Abs(skew) > MaxSkew)
                return Fail($"the column is turned at an angle to the beam ({Math.Abs(skew):0.#}°). Up to {MaxSkew:0}° is supported", out reason);
        }

        SteelGrade beamSteel, columnSteel;
        try { beamSteel = SteelGrade.Parse(b.Material); columnSteel = SteelGrade.Parse(c.Material); }
        catch (ArgumentException ex) { return Fail(ex.Message, out reason); }

        var s = b.Section;
        var members = new CapPlateMembers(
            new ISection(s.Name, s.H, s.B, s.Tw, s.Tf, s.R), beamSteel,
            new RhsSection(c.Section.Name, zAlongBeam ? c.Section.H : c.Section.B, zAlongBeam ? c.Section.B : c.Section.H, c.Section.Tw), columnSteel);

        CapPlateForces Turned(BeamOverColumnForces f)
        {
            // Parts along the beam (Dx, Dy) and across it (−Dy, Dx); bending along the beam turns about the axis across it
            double zAlong = c.Zx * b.Dx + c.Zy * b.Dy, yAlong = yx * b.Dx + yy * b.Dy, zAcross = c.Zy * b.Dx - c.Zx * b.Dy, yAcross = yy * b.Dx - yx * b.Dy;
            return new(f.CaseName, -f.ColumnCompression, f.ColumnVz * zAlong + f.ColumnVy * yAlong, f.ColumnVz * zAcross + f.ColumnVy * yAcross,
                f.ColumnMy * yAcross + f.ColumnMz * zAcross, f.ColumnMy * yAlong + f.ColumnMz * zAlong, f.BeamMyMax, VBeam: f.BeamVzMax, NOpposite: -f.OppositeCompression);
        }

        var forces = joint.Forces.Select(f => !square ? Turned(f) : zAlongBeam
            ? new CapPlateForces(f.CaseName, -f.ColumnCompression, f.ColumnVz, f.ColumnVy, f.ColumnMy, f.ColumnMz, f.BeamMyMax, VBeam: f.BeamVzMax, NOpposite: -f.OppositeCompression)
            : new CapPlateForces(f.CaseName, -f.ColumnCompression, f.ColumnVy, f.ColumnVz, f.ColumnMz, f.ColumnMy, f.BeamMyMax, VBeam: f.BeamVzMax, NOpposite: -f.OppositeCompression)).ToList();
        return new CapPlateInput(members, forces, skew);
    }

    private static CapPlateInput? Fail(string why, out string reason) { reason = why; return null; }
}
