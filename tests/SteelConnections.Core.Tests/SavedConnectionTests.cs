using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Saving;
using Xunit;

namespace SteelConnections.Core.Tests;

public sealed class SavedConnectionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sc-" + Guid.NewGuid().ToString("N"));
    private ConnectionStore Store => new(ConnectionStore.BesideModel(Path.Combine(_dir, "Block 20.v2.rtd")));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static JointInfo Joint(string name) => name switch
    {
        "continuous" => ConnectionTypeTests.Node22(), "beam end" => ConnectionTypeTests.Node14(), "column on top" => ConnectionTypeTests.Node6(),
        "stacked" => ConnectionTypeTests.Node16(), "skew" => ConnectionTypeTests.Node30(), "corner" => ConnectionTypeTests.Node18(),
        "beam into beam" => ConnectionTypeTests.Node20(), _ => ConnectionTypeTests.Node21(),
    };
    private static List<ConnectionCase> Fits(JointInfo j) => ConnectionTypes.All.Select(t => t.TryCreate(j, out _)).OfType<ConnectionCase>().ToList();
    private static SavedConnection Save(JointInfo j, ConnectionDesign d, bool edited = false) =>
        SavedConnection.From(j.Node, d, j.Members, edited, 12, new DateTime(2026, 12, 15, 19, 40, 5), "tester", "1.0");

    [Theory]
    [InlineData("continuous", 1)]
    [InlineData("beam end", 1)]
    [InlineData("column on top", 1)]
    [InlineData("stacked", 1)]
    [InlineData("skew", 1)]
    [InlineData("corner", 2)]
    [InlineData("beam into beam", 3)]
    [InlineData("base", 1)]
    public void Every_type_comes_back_with_the_same_sizes_and_results(string name, int types)
    {
        var joint = Joint(name);
        var fits = Fits(joint);
        Assert.Equal(types, fits.Count);
        foreach (var c in fits)
        {
            var d = c.Design(NationalAnnex.Netherlands);
            Store.Put(new[] { Save(joint, d) });
            var saved = Assert.Single(Store.Load());
            Assert.True(saved.SameAs(Save(joint, d)));
            Assert.Equal("", saved.Changes(joint.Members));

            var (found, geometry) = saved.Restore(Fits(joint), out string why)!.Value;
            Assert.Equal(("", c.Name), (why, found.Name));
            Assert.Equal(d.Geometry, geometry);
            var again = found.Verify(geometry, NationalAnnex.Netherlands);
            Assert.Equal(d.Governing.Select(x => (x.Name, x.Utilization)), again.Governing.Select(x => (x.Name, x.Utilization)));
        }
    }

    [Fact]
    public void Sizes_changed_by_the_user_come_back()
    {
        var joint = Joint("beam into beam");
        var c = Fits(joint).First(x => x.Name == "Header plate");
        var values = c.Fields(c.Design(NationalAnnex.Netherlands).Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);
        values["tp"] = 17.5; values["stiff"] = true; values["boltGrade"] = "10.9";
        var mine = c.Geometry(values);
        Store.Put(new[] { Save(joint, c.Verify(mine, NationalAnnex.Netherlands), edited: true) });
        var saved = Store.Load()[0];
        Assert.True(saved.Edited);
        Assert.Equal(new DateTime(2026, 12, 15, 19, 40, 5), saved.SavedAt);
        Assert.Equal(mine, saved.Restore(Fits(joint), out _)!.Value.Geometry);
    }

    [Fact]
    public void Saving_one_node_keeps_the_others_and_a_backup()
    {
        var (a, b) = (Joint("continuous"), Joint("base"));
        Store.Put(new[] { Save(a, Fits(a)[0].Design(NationalAnnex.Netherlands)) });
        Assert.False(File.Exists(Store.FilePath + ".bak"));
        Store.Put(new[] { Save(b, Fits(b)[0].Design(NationalAnnex.Netherlands)) });
        Store.Put(new[] { Save(b, Fits(b)[0].Design(NationalAnnex.Netherlands), edited: true) });
        Assert.Equal(new[] { (21, true), (22, false) }, Store.Load().Select(s => (s.Node, s.Edited)));
        Assert.Equal(new[] { (21, false), (22, false) }, new ConnectionStore(Store.FilePath + ".bak").Load().Select(s => (s.Node, s.Edited)));
        Assert.Equal(new[] { "Block 20.v2.connections.json", "Block 20.v2.connections.json.bak" }, Directory.GetFiles(_dir).Select(Path.GetFileName).OrderBy(x => x));
    }

    [Fact]
    public void A_damaged_or_newer_file_is_refused_and_not_overwritten()
    {
        var joint = Joint("continuous");
        var one = new[] { Save(joint, Fits(joint)[0].Design(NationalAnnex.Netherlands)) };
        Store.Put(one);
        string good = File.ReadAllText(Store.FilePath);
        foreach (string bad in new[] { good.Substring(0, good.Length / 2), good.Replace("\"schema\": 1", "\"schema\": 2"), "{}", "" })
        {
            File.WriteAllText(Store.FilePath, bad);
            Assert.Throws<InvalidDataException>(() => Store.Load());
            Assert.Throws<InvalidDataException>(() => Store.Put(one));
            Assert.Equal(bad, File.ReadAllText(Store.FilePath));
        }
    }

    [Fact]
    public void Changes_in_the_model_are_named()
    {
        var joint = Joint("continuous");
        var saved = Save(joint, Fits(joint)[0].Design(NationalAnnex.Netherlands));
        var heavier = joint.Members.Select(m => m.Bar == 20 ? m with { Section = m.Section with { Name = "HEA 240" } } : m);
        Assert.Equal("bar 20 was HEA 200, S 355 and is now HEA 240, S 355", saved.Changes(heavier));
        Assert.Equal("bar 11 is gone", saved.Changes(joint.Members.Where(m => m.Bar != 11)));

        // Cap plate under a beam that runs on: not the same connection once the beam ends there
        Assert.Null(saved.Restore(Fits(Joint("beam end")), out string why));
        Assert.Contains("beam end", why);
        Assert.Null(saved.Restore(Fits(Joint("base")), out why));
        Assert.Contains("does not fit", why);
    }
}
