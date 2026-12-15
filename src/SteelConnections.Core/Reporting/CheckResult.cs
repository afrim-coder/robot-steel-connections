namespace SteelConnections.Core.Reporting;

/// <summary>
/// One design check, carrying everything the PDF report needs to show the working:
/// the clause, the formula, the substituted values, the action, the resistance and the result.
/// </summary>
public sealed record CheckResult(
    string Name,
    string Clause,
    string Formula,
    string Substitution,
    double Ed,
    double Rd,
    string Unit,
    string? GoverningCombination = null)
{
    public double Utilization => Rd <= 0 ? double.PositiveInfinity : System.Math.Abs(Ed) / Rd;
    public bool Passes => Utilization <= 1.0 + 1e-9;

    public CheckResult WithCombination(string combination) => this with { GoverningCombination = combination };
}
