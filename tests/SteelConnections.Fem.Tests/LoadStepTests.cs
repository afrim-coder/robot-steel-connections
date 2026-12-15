using System.IO;
using System.Linq;
using SteelConnections.Fem;
using Xunit;

namespace SteelConnections.Fem.Tests;

public class LoadStepTests
{
    [Fact]
    public void Loads_go_up_to_100_percent_in_steps_of_at_most_5()
    {
        var loads = CalculixDeck.LoadSteps;
        Assert.Equal(1.0, loads.Last(), 6);
        Assert.All(loads.Skip(1).Zip(loads, (b, a) => b - a), d => Assert.InRange(d, 0.0199, 0.0501));
    }

    [Fact]
    public void A_failed_try_and_the_smaller_steps_count_for_the_load_they_lead_to()
    {
        // From a real run at node 22: no balance from 84 % to 86 %, so CalculiX went by way of 85 %.
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(file, new[]
            {
                " SUMMARY OF JOB INFORMATION", "  STEP      INC     ATT  ITRS     TOT TIME     STEP TIME      INC TIME",
                "     1         18     1     5  0.840000E+00  0.840000E+00  0.200000E-01",
                "     1         19     1U   10  0.840000E+00  0.840000E+00  0.200000E-01",
                "     1         19     2     5  0.850000E+00  0.850000E+00  0.100000E-01",
                "     1         20     1     6  0.860000E+00  0.860000E+00  0.100000E-01",
            });
            var tries = CalculixRunner.Tries(file);
            Assert.Equal((5, 0), CalculixRunner.Between(tries, 0.82, 0.84));
            Assert.Equal((11, 1), CalculixRunner.Between(tries, 0.84, 0.86));
        }
        finally { File.Delete(file); }
    }
}
