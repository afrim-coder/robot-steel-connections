using System;
using System.Collections.Generic;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Components;
using SteelConnections.Core.Members;
using SteelConnections.Core.Reporting;
using SteelConnections.Core.Welds;

namespace SteelConnections.Core.Connections.CapPlate;

/// <summary>
/// All ULS checks for a column cap plate under a continuous beam, for one set of forces.
/// Check names are stable so the governing combination can be selected per check.
/// </summary>
public static class CapPlateChecks
{
    public static IEnumerable<CheckResult> Detailing(CapPlateMembers mem, CapPlateGeometry g)
    {
        double d0 = g.Bolt.D0;
        var beam = mem.Beam;
        yield return Detail("Detailing: plate end distance e1", "EN 1993-1-8 Table 3.3", "e1 ≥ 1.2·d0", 1.2 * d0, g.E1);
        yield return Detail("Detailing: plate edge distance e2", "EN 1993-1-8 Table 3.3", "e2 ≥ 1.2·d0", 1.2 * d0, g.E2Plate);
        yield return Detail("Detailing: beam flange edge distance", "EN 1993-1-8 Table 3.3", "(b − g)/2 ≥ 1.2·d0", 1.2 * d0, (beam.B - g.G) / 2);
        yield return Detail("Detailing: bolt gauge g", "EN 1993-1-8 Table 3.3", "g ≥ 2.4·d0", 2.4 * d0, g.G);
        yield return Detail("Detailing: bolt pitch p", "EN 1993-1-8 Table 3.3", "p ≥ 2.2·d0", 2.2 * d0, g.P);
        double clearCol = mem.Column.H + 2 * g.ColumnWeldThroat * Math.Sqrt(2) + g.Bolt.Dm;
        if (g.SkewDeg == 0)
            yield return Detail("Detailing: bolts clear of column weld", "Fabrication",
                "p ≥ hcol + 2·a·√2 + dm (spanner/nut clearance)", clearCol, g.P);
        else
            yield return Detail("Detailing: bolts clear of column weld (skewed beam)", "Fabrication",
                "2 · max(|x′|, |y′|) of the bolt nearest the column ≥ hcol + 2·a·√2 + dm", clearCol, g.PNearColumn);
        double clearWeb = beam.Tw + 2 * beam.R + g.Bolt.Dm;
        yield return Detail("Detailing: bolts clear of beam root radius", "Fabrication",
            "g ≥ tw + 2r + dm", clearWeb, g.G);
        if (g.BeamEndDistance is double endDist)
            yield return Detail("Detailing: bolts to beam end", "EN 1993-1-8 Table 3.3",
                "beam end distance − p/2 ≥ 1.2·d0", 1.2 * d0, endDist - g.P / 2);
        if (g.Stiffeners is { } st)
            yield return Detail("Detailing: stiffener outstand", "Fabrication",
                "2·bs + tw ≤ b", 2 * st.Bs + beam.Tw, beam.B);
    }

    public static IEnumerable<CheckResult> Run(CapPlateMembers mem, CapPlateGeometry g, CapPlateForces f, NationalAnnex na)
    {
        var beam = mem.Beam;
        var col = mem.Column;
        double fyBeamF = mem.BeamSteel.Fy(beam.Tf), fyBeamW = mem.BeamSteel.Fy(beam.Tw);
        double fuBeamF = mem.BeamSteel.Fu(beam.Tf);
        double fyPlate = g.PlateSteel.Fy(g.Tp), fuPlate = g.PlateSteel.Fu(g.Tp);
        var bolt = new BoltResistance(g.Bolt, g.BoltGrade, na);

        // ---- Bolt forces (rigid plate, conservative lever arms between bolt lines; compression ignored as relief)
        double ftFromN = Math.Max(0, f.NColumn) / 4;
        double ftFromMy = Math.Abs(f.MAboutY) / (2 * g.P);
        double ftFromMx = Math.Abs(f.MAboutX) / (2 * g.G);
        double ftEd = ftFromN + ftFromMy + ftFromMx;
        double fvEd = Math.Sqrt(f.Vx * f.Vx + f.Vy * f.Vy) / 4;

        // T-stub sizes, one bolt row (2 bolts) per T-stub
        double eBeam = (beam.B - g.G) / 2;
        // Plate T-stub in plate (column) axes; with a skewed beam the outermost bolt governs (largest m)
        double mPlate = (g.PAcross - col.H) / 2 - 0.8 * g.ColumnWeldThroat * Math.Sqrt(2);
        double leffPlate = Math.Min(g.Bp, 2 * TStub.LeffPerBolt(mPlate, g.E1, g.Bp / 2));
        double mFlange = (g.G - beam.Tw) / 2 - 0.8 * beam.R;
        double leffFlange = Math.Min(2 * Math.PI * mFlange, 4 * mFlange + 1.25 * eBeam);

        // Bending of the flange or plate presses its edge down and adds prying force to the bolt
        double qPlate = TStub.Prying(ftEd, leffPlate, g.Tp, fyPlate, mPlate, g.E1, na);
        double qFlange = TStub.Prying(ftEd, leffFlange, beam.Tf, fyBeamF, mFlange, eBeam, na);
        double q = Math.Max(qPlate, qFlange), ftBolt = ftEd + q;
        CheckResult WithPrying(CheckResult c) => q <= 0 ? c : c with
        {
            Clause = c.Clause + ", §3.11", Formula = c.Formula + ",  Ft,Ed = Ft + Q (Q: elastic T-stub, or Table 6.2 mode 2)",
            Substitution = c.Substitution + $"  |  Ft = {ftEd / 1e3:0.0} kN, Q = {q / 1e3:0.0} kN from the {(qFlange >= qPlate ? "beam flange" : "cap plate")} → Ft,Ed = {ftBolt / 1e3:0.0} kN",
        };

        yield return WithPrying(bolt.Tension(ftBolt));
        yield return bolt.Shear(fvEd);
        yield return WithPrying(bolt.CombinedShearTension(fvEd, ftBolt));
        yield return WithPrying(Rename(bolt.PunchingShear(ftBolt, g.Tp, fuPlate), "Punching shear, cap plate"));
        yield return WithPrying(Rename(bolt.PunchingShear(ftBolt, beam.Tf, fuBeamF), "Punching shear, beam flange"));

        // Bearing: shear direction varies by combination, so take the smaller edge/pitch values (corner bolt).
        var platePos = new BoltPosition(true, true, Math.Min(g.E1, g.E2Plate), Math.Min(g.E1, g.E2Plate),
            Math.Min(g.P, g.G), Math.Min(g.P, g.G));
        double e1Beam = g.BeamEndDistance is double ed ? Math.Min(eBeam, ed - g.P / 2) : eBeam;
        var beamPos = new BoltPosition(true, true, e1Beam, eBeam, Math.Min(g.P, g.G), Math.Min(g.P, g.G));
        yield return Rename(bolt.Bearing(fvEd, g.Tp, fuPlate, platePos), "Bearing, cap plate");
        yield return Rename(bolt.Bearing(fvEd, beam.Tf, fuBeamF, beamPos), "Bearing, beam flange");

        // ---- T-stubs. Table 6.2 already includes prying, so these use the applied force.
        double ftRdRow = 2 * bolt.Tension(0).Rd;
        double rowForce = 2 * ftEd;

        if (mPlate > 0)
            yield return TStub.Resistance("Cap plate in bending", leffPlate, g.Tp, fyPlate, mPlate, g.E1, ftRdRow, rowForce, na);
        if (mFlange > 0)
            yield return TStub.Resistance("Beam flange in bending", leffFlange, beam.Tf, fyBeamF, mFlange, eBeam, ftRdRow, rowForce, na);

        // ---- Column-to-plate weld (simplified method), weld lines on the column's outer faces
        var weld = new FilletWeld(mem.ColumnSteel, Math.Min(col.T, g.Tp), na);
        double L = col.Perimeter;
        double iY = 2 * col.B * Math.Pow(col.H / 2, 2) + 2 * Math.Pow(col.H, 3) / 12;  // bending in beam plane
        double iX = 2 * col.H * Math.Pow(col.B / 2, 2) + 2 * Math.Pow(col.B, 3) / 12;  // bending across
        double wY = iY / (col.H / 2), wX = iX / (col.B / 2);
        double nForWeld = f.NColumn > 0 ? f.NColumn : (g.ContactBearing ? 0 : -f.NColumn);
        // Moments come in beam axes; with a skewed beam turn them into the column's axes (upper bound, signs unknown).
        double cs = Math.Cos(g.SkewDeg * Math.PI / 180), sn = Math.Abs(Math.Sin(g.SkewDeg * Math.PI / 180));
        double mColY = Math.Abs(f.MAboutY) * cs + Math.Abs(f.MAboutX) * sn;
        double mColX = Math.Abs(f.MAboutY) * sn + Math.Abs(f.MAboutX) * cs;
        double fPerp = nForWeld / L + mColY / wY + mColX / wX;
        double fPar = Math.Sqrt(f.Vx * f.Vx + f.Vy * f.Vy) / L;
        double fw = Math.Sqrt(fPerp * fPerp + fPar * fPar);
        yield return Rename(weld.Simplified(fw, g.ColumnWeldThroat), "Column to cap plate weld");

        // ---- Beam web under the column force
        double fWeb = Math.Max(0, -f.NColumn);
        double eta1 = Math.Abs(f.MBeam) / (fyBeamF * beam.WplY / na.GammaM0);
        // Column on the opposite flange (stacked columns): the common compression passes through the web, type (b).
        double through = Math.Min(fWeb, Math.Max(0, -f.NOpposite));
        if (through > 0 && g.Stiffeners is null)
        {
            double ssB = Math.Min(g.Lp, col.H + 2 * g.Tp);
            yield return WebTransverseForce.ResistanceThroughWeb(beam, fyBeamW, fyBeamF, ssB, through, na);
        }
        if (g.Stiffeners is { } st)
        {
            // Only the part of each stiffener under the column footprint takes load by direct contact.
            double contactWidth = Math.Min(st.Bs - st.Snipe, col.B / 2 - beam.Tw / 2);
            foreach (var c in st.Checks(beam, fyBeamW, g.PlateSteel.Fy(st.Ts), fWeb, na, contactWidth)) yield return c;

            // Spread of the column force from the SHS walls through cap plate and flange (1:1) into web + stiffeners.
            double spread = col.H + 2 * (g.Tp + beam.Tf + beam.R);
            double webPart = beam.Tw * Math.Min(spread, g.Lp + 2 * (beam.Tf + beam.R));
            double stiffPart = 2 * contactWidth * st.Ts;
            double fyS = g.PlateSteel.Fy(st.Ts);
            double spreadRd = (webPart * fyBeamW + stiffPart * fyS) / na.GammaM0;
            yield return new CheckResult("Load spread into web + stiffeners", "EN 1993-1-8 §6.2.6.2 (by analogy), EN 1993-1-5 §3.2.3",
                "FRd = (tw · ℓspread · fyw + 2 · bc · ts · fys) / γM0,  ℓspread = hcol + 2(tp + tf + r)",
                $"ℓspread = {spread:0} mm, bc = {contactWidth:0} mm → ({beam.Tw:0.#} · {Math.Min(spread, g.Lp + 2 * (beam.Tf + beam.R)):0} · {fyBeamW:0} + 2 · {contactWidth:0} · {st.Ts:0} · {fyS:0}) / {na.GammaM0:0.00}",
                fWeb, spreadRd, "N");
            var stWeld = new FilletWeld(mem.BeamSteel, Math.Min(beam.Tw, st.Ts), na);
            double lw = 4 * (beam.Hw - 2 * st.Snipe);
            yield return Rename(stWeld.Simplified(fWeb / lw, g.StiffenerWeldThroat), "Stiffener to web welds");
        }
        else if (g.BeamEndDistance is double endDist)
        {
            double ss = Math.Min(g.Lp, col.H + 2 * g.Tp);
            double c = Math.Max(0, endDist - ss / 2);
            var web = WebTransverseForce.ResistanceNearEnd(beam, fyBeamW, fyBeamF, ss, c, fWeb, na);
            yield return web;
            yield return WebTransverseForce.Interaction(eta1, web.Utilization);
        }
        else
        {
            double ss = Math.Min(g.Lp, col.H + 2 * g.Tp);
            var web = WebTransverseForce.Resistance(beam, fyBeamW, fyBeamF, ss, fWeb, na);
            yield return web;
            yield return WebTransverseForce.Interaction(eta1, web.Utilization);
        }

        // Beam bending at the support is a member check, reported for information so it is not missed.
        double vplRd = beam.AvZ * fyBeamW / Math.Sqrt(3) / na.GammaM0;
        double vRatio = Math.Abs(f.VBeam) / vplRd;
        double rho = vRatio > 0.5 ? Math.Pow(2 * vRatio - 1, 2) : 0;
        double aw = beam.Hw * beam.Tw;
        double wRed = beam.WplY - rho * aw * aw / (4 * beam.Tw);
        yield return new CheckResult("Beam bending at the support (member check)", "EN 1993-1-1 §6.2.5, §6.2.8",
            "My,V,Rd = (Wpl,y − ρ · Aw² / (4tw)) · fy / γM0,  ρ = (2VEd/Vpl,Rd − 1)² if VEd > 0.5Vpl,Rd (no LTB)",
            $"VEd/Vpl,Rd = {vRatio:0.###}, ρ = {rho:0.###} → ({beam.WplY / 1e3:0.#}e3 − {rho:0.###} · {aw:0}² / (4 · {beam.Tw:0.#})) · {fyBeamF:0} / {na.GammaM0:0.00}",
            Math.Abs(f.MBeam), Math.Max(wRed, 0) * fyBeamF / na.GammaM0, "N·mm");
    }

    private static CheckResult Detail(string name, string clause, string rule, double required, double provided) =>
        new(name, clause, rule, $"required {required:0.#} mm, provided {provided:0.#} mm", required, provided, "mm");

    private static CheckResult Rename(CheckResult c, string prefix) => c with { Name = $"{prefix}: {c.Name}" };
}
