using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Parts;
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
        SavedConnection.From(j.Node, PartList.In(d.Case, PartList.Of(d.Case, d.Geometry), NationalAnnex.Netherlands), PartList.Of(d.Case, d.Geometry), j.Members, edited, 12, new DateTime(2026, 12, 15, 19, 40, 5), "tester", "1.0");

    [Theory]
    [InlineData("continuous", 1)]
    [InlineData("beam end", 1)]
    [InlineData("column on top", 1)]
    [InlineData("stacked", 1)]
    [InlineData("skew", 1)]
    [InlineData("corner", 2)]
    [InlineData("beam into beam", 5)]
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

            var (found, parts) = saved.Restore(Fits(joint), NationalAnnex.Netherlands, out string why)!.Value;
            var geometry = PartList.In(found, parts, NationalAnnex.Netherlands).Geometry;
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
        Assert.Equal(mine, PartList.In(c, saved.Restore(Fits(joint), NationalAnnex.Netherlands, out _)!.Value.Parts, NationalAnnex.Netherlands).Geometry);
    }

    /// <summary>Files of before the parts have all inputs of the type in one list. They open as the same connection.</summary>
    [Theory]
    [InlineData("continuous")]
    [InlineData("stacked")]
    [InlineData("corner")]
    [InlineData("beam into beam")]
    [InlineData("base")]
    public void A_file_of_the_first_schema_opens_as_parts(string name)
    {
        var (joint, na) = (Joint(name), NationalAnnex.Netherlands);
        foreach (var c in Fits(joint))
        {
            var d = c.Design(na);
            var old = Save(joint, d, edited: true);
            (old.Parts, old.Values) = (null, PartList.Inputs(c, d.Geometry));
            Store.Put(new[] { old });
            File.WriteAllText(Store.FilePath, File.ReadAllText(Store.FilePath).Replace("\"schema\": 2", "\"schema\": 1"));
            var saved = Assert.Single(Store.Load());
            Assert.Null(saved.Parts);
            var (found, parts) = saved.Restore(Fits(joint), na, out _)!.Value;
            Assert.Equal(d.Geometry, PartList.In(found, parts, na).Geometry);
            saved.Convert(parts);
            Assert.True(saved.SameAs(Save(joint, d, edited: true)));   // so reading alone does not write
        }
    }

    [Fact]
    public void A_connection_that_is_not_complete_is_saved_and_an_empty_one_is_removed()
    {
        var (joint, na) = (Joint("beam into beam"), NationalAnnex.Netherlands);
        var fits = Fits(joint);
        var parts = PartList.Add(fits, new List<ConnectionPart>(), fits.First(c => c.Name == "Header plate").Slots[0], na);
        SavedConnection Make(List<ConnectionPart> p) => SavedConnection.From(20, PartList.Recognise(fits, p, na)!, p, joint.Members, true, 12, new DateTime(2026, 12, 16), "t", "1");
        Store.Put(new[] { Make(parts) });
        var saved = Assert.Single(Store.Load());
        Assert.StartsWith("Header plate needs: weld", saved.Sizes);
        Assert.True(Assert.Single(saved.Restore(Fits(joint), na, out _)!.Value.Parts).SameAs(parts[0]));
        Store.Put(new[] { Make(new()) });
        Assert.Empty(Store.Load());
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
        foreach (string bad in new[] { good.Substring(0, good.Length / 2), good.Replace("\"schema\": 2", "\"schema\": 3"), "{}", "" })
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
        Assert.Null(saved.Restore(Fits(Joint("beam end")), NationalAnnex.Netherlands, out string why));
        Assert.Contains("beam end", why);
        Assert.Null(saved.Restore(Fits(Joint("base")), NationalAnnex.Netherlands, out why));
        Assert.Contains("does not fit", why);
    }
}
