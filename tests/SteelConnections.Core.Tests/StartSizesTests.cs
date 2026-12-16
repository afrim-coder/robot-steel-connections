using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Saving;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>The user starts from usual sizes, that fit but are not calculated.</summary>
public class StartSizesTests
{
    private static readonly NationalAnnex Nl = NationalAnnex.Netherlands;
    private static IEnumerable<ConnectionCase> Cases() => new[] { ConnectionTypeTests.Node6(), ConnectionTypeTests.Node14(), ConnectionTypeTests.Node16(), ConnectionTypeTests.Node18(), ConnectionTypeTests.Node20(), ConnectionTypeTests.Node21(), ConnectionTypeTests.Node22(), ConnectionTypeTests.Node30(), EndPlateConnectionTests.Joint(true, new EndPlateConnectionTests.Load(45, 80, 40, 70)) }
        .SelectMany(j => ConnectionTypes.All.Select(t => t.TryCreate(j, out _)).OfType<ConnectionCase>());

    [Fact]
    public void Every_type_starts_with_sizes_that_fit()
    {
        var cases = Cases().ToList();
        Assert.Equal(ConnectionTypes.All.Select(t => t.Name).Distinct().OrderBy(n => n), cases.Select(c => c.Type.Name).Distinct().OrderBy(n => n));
        foreach (var c in cases)
        {
            var d = c.Verify(c.StartSizes(Nl), Nl);
            Assert.True(d.Detailing.All(x => x.Passes), c.Name + ": " + string.Join("; ", d.Detailing.Where(x => !x.Passes).Select(x => x.Name)));
            Assert.Equal(d.Geometry, c.Geometry(c.Fields(d.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!)));   // the ribbon shows them unchanged
        }
    }

    /// <summary>Before the calculation the drawing must not give away what is too weak.</summary>
    [Fact]
    public void Drawings_show_strength_in_red_only_after_the_calculation()
    {
        bool Red(ConnectionDesign d, bool fitOnly) => FailedParts.Draw(fitOnly, () => d.Views().Append(d.View3D()).ToList())
            .SelectMany(v => v.Primitives).Any(p => p is Polygon { Fill: Tone.Fail } or Polygon { Stroke: Stroke.Fail } or Circle { Fill: Tone.Fail } or Circle { Stroke: Stroke.Fail } or Label { Fail: true, Text: not "not designed" });   // that one is always true
        int weak = 0;
        foreach (var c in Cases())
        {
            var d = c.Verify(c.StartSizes(Nl), Nl);
            Assert.False(Red(d, true), c.Name);
            if (Red(d, false)) weak++;
        }
        Assert.True(weak > 2);   // the start really is too weak at some of these joints
    }

    [Fact]
    public void The_result_is_saved_and_belongs_to_the_sizes()
    {
        var joint = ConnectionTypeTests.Node22();
        var c = ConnectionTypes.All.Select(t => t.TryCreate(joint, out _)).OfType<ConnectionCase>().First();
        SavedConnection Save(ConnectionDesign d) => SavedConnection.From(joint.Node, PartList.In(c, PartList.Of(c, d.Geometry), Nl), PartList.Of(c, d.Geometry), joint.Members, true, 12, new DateTime(2026, 12, 16), "t", "1");
        var (a, b) = (Save(c.Verify(c.StartSizes(Nl), Nl)), Save(c.Design(Nl)));
        Assert.Null(a.Result);
        (a.Result, a.Used, a.Check, a.CalculatedText) = ("FAILS", 1.2, "x", "2026-12-16T10:00:00");
        var same = Save(c.Verify(c.StartSizes(Nl), Nl));
        Assert.True(same.SameSizes(a) && !same.SameAs(a) && !b.SameSizes(a));
        same.TakeResult(a);
        Assert.True(same.SameAs(a));
    }
}
