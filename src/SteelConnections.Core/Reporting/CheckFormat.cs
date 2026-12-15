namespace SteelConnections.Core.Reporting;

/// <summary>Checks work in N and N·mm; people read kN and kNm.</summary>
public static class CheckFormat
{
    public static (string Ed, string Rd, string Unit) Values(CheckResult c)
    {
        var (divisor, unit, format) = c.Unit switch
        {
            "N" => (1e3, "kN", "0.0"),
            "N·mm" => (1e6, "kNm", "0.0"),
            "-" => (1.0, "-", "0.00"),
            _ => (1.0, c.Unit, "0.#"),
        };
        return ((c.Ed / divisor).ToString(format), (c.Rd / divisor).ToString(format), unit);
    }
}
