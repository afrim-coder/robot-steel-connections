using System.Linq;
using SteelConnections.Core.Connections;
using Xunit;

namespace SteelConnections.Core.Tests;

public class TemplatesTests
{
    [Fact]
    public void Every_template_is_there_once_and_points_at_a_type_that_exists()
    {
        Assert.Equal(206, Templates.All.Count);
        Assert.Equal(206, Templates.All.Select(t => t.Id).Distinct().Count());
        Assert.Equal(11, Templates.All.Select(t => t.Category).Distinct().Count());
        Assert.All(Templates.All, t => Assert.False(string.IsNullOrWhiteSpace(t.Name)));
        var types = ConnectionTypes.All.Select(t => t.Name).ToHashSet();
        Assert.All(Templates.All.Where(t => t.Type != null), t => { Assert.Contains(t.Type!, types); Assert.NotEqual("", t.Limits); });
        Assert.Equal(10, Templates.All.Count(t => t.Type != null));
        Assert.Equal("not yet calculated", Templates.All.Single(t => t.Id == "SpliceJoint").Calculation);
    }
}
