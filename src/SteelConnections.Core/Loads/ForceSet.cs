namespace SteelConnections.Core.Loads;

/// <summary>
/// Internal forces at the connected end of a member for one load case or combination,
/// in the member's local axes (Robot convention: x along the bar, y/z section axes).
/// Units: N and N·mm, so they plug straight into the checks.
/// </summary>
public sealed record ForceSet(
    string CaseName,
    double N,   // axial, tension positive
    double Vy,
    double Vz,
    double Mx,  // torsion
    double My,  // strong-axis bending
    double Mz)  // weak-axis bending
{
    /// <summary>Converts from Robot's result units (kN, kN·m) to N, N·mm.</summary>
    public static ForceSet FromKiloNewtons(string caseName, double nKN, double vyKN, double vzKN,
        double mxKNm, double myKNm, double mzKNm) =>
        new(caseName, nKN * 1e3, vyKN * 1e3, vzKN * 1e3, mxKNm * 1e6, myKNm * 1e6, mzKNm * 1e6);
}
