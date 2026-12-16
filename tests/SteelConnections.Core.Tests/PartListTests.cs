using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Parts;
using Xunit;

namespace SteelConnections.Core.Tests;

/// <summary>The user builds a connection from parts. The program finds out which type that is.</summary>
public class PartListTests
{
    private static readonly NationalAnnex Nl = NationalAnnex.Netherlands;
    private static IEnumerable<JointInfo> Joints() => new[]
    {
        ConnectionTypeTests.Node6(), ConnectionTypeTests.Node14(), ConnectionTypeTests.Node16(), ConnectionTypeTests.Node18(), ConnectionTypeTests.Node20(), ConnectionTypeTests.Node21(), ConnectionTypeTests.Node22(), ConnectionTypeTests.Node30(),
        EndPlateConnectionTests.Joint(true, new EndPlateConnectionTests.Load(45, 80, 40, 70)), EndPlateConnectionTests.Joint(false, new EndPlateConnectionTests.Load(45, 80)),
    };
    private static List<ConnectionCase> Fits(JointInfo j) => ConnectionTypes.All.Select(t => t.TryCreate(j, out _)).OfType<ConnectionCase>().ToList();
    private static Recognition Find(List<ConnectionCase> cases, IReadOnlyList<ConnectionPart> parts) => PartList.Recognise(cases, parts, Nl)!;
    private static PartSlot Slot(List<ConnectionCase> cases, string key, string host = "") => cases.SelectMany(c => c.Slots).First(s => s.Key == key && (host == "" || s.Host == host));

    [Fact]
    public void Every_type_comes_back_from_its_parts_with_the_same_sizes()
    {
        var seen = new HashSet<string>();
        foreach (var cases in Joints().Select(Fits))
            foreach (var c in cases)
                foreach (var g in new[] { c.StartSizes(Nl), c.Design(Nl).Geometry })
                {
                    var r = Find(cases, PartList.Of(c, g));
                    Assert.Same(c, r.Case);
                    Assert.True(r.Complete && r.Unused.Count == 0, c.Name + " " + r.Needs);
                    Assert.Equal(c.Verify(g, Nl).Geometry, c.Verify(r.Geometry, Nl).Geometry);
                    seen.Add(c.Type.Name);
                }
        Assert.Equal(ConnectionTypes.All.Select(t => t.Name).Distinct().OrderBy(n => n), seen.OrderBy(n => n));
    }

    [Fact]
    public void Every_input_of_a_type_belongs_to_a_part()
    {
        foreach (var c in Joints().SelectMany(Fits))
        {
            var known = c.Slots.SelectMany(s => s.Inputs.Append(s.Toggle ?? "")).ToList();
            var fields = c.Fields(c.StartSizes(Nl)).Select(f => f.Key).Where(k => k != "").ToList();
            Assert.Empty(fields.Except(known));
            Assert.Empty(known.Where(k => k != "").Except(fields));
        }
    }

    [Fact]
    public void Every_required_part_is_asked_for_by_name()
    {
        foreach (var cases in Joints().Select(Fits))
            foreach (var c in cases)
            {
                var parts = PartList.Of(c, c.StartSizes(Nl));
                foreach (var s in c.Slots.Where(s => s.Required && !s.IsMembers))
                {
                    var r = PartList.In(c, parts.Where(p => !s.Fits(p)).ToList(), Nl);
                    Assert.False(r.Complete);
                    Assert.Equal(s, Assert.Single(r.Missing));
                    Assert.Equal($"{c.Type.Name} needs: {char.ToLower(s.Name[0])}{s.Name.Substring(1)}", r.Needs);
                }
            }
        var node20 = Fits(ConnectionTypeTests.Node20());
        var header = node20.First(c => c.Type.Name == "Header plate");
        var without = PartList.Of(header, header.StartSizes(Nl)).Where(p => p.Key is not ("bolts:header" or "weld:header")).ToList();
        Assert.Equal("Header plate needs: weld between the header plate and beam 21; bolts through the web of beam 18", Find(node20, without).Needs);
    }

    /// <summary>Whatever is there or not, there must be something to draw.</summary>
    [Fact]
    public void Every_set_of_parts_can_be_drawn()
    {
        foreach (var cases in Joints().Select(Fits))
            foreach (var c in cases)
            {
                var slots = c.Slots.Where(s => !s.IsMembers).ToList();
                for (int set = 0; set < 1 << slots.Count; set++)
                {
                    var parts = new List<ConnectionPart>();
                    for (int i = 0; i < slots.Count; i++) if ((set >> i & 1) == 1) parts = PartList.Add(cases, parts, slots[i], Nl);
                    var r = PartList.In(c, parts, Nl);
                    var d = c.Verify(r.Geometry, Nl);
                    foreach (var v in d.Views().Append(d.View3D()))
                        Assert.False(double.IsNaN(v.MinX + v.MaxX + v.MinY + v.MaxY) || double.IsInfinity(v.MinX + v.MaxX + v.MinY + v.MaxY), c.Name);
                }
            }
    }

    /// <summary>The drawings know which part each shape belongs to. Without parts only the members are left.</summary>
    [Fact]
    public void The_drawings_show_exactly_the_parts_that_are_there()
    {
        foreach (var cases in Joints().Select(Fits))
            foreach (var c in cases)
                foreach (var g in new[] { c.StartSizes(Nl), c.Design(Nl).Geometry })
                {
                    var parts = PartList.Of(c, g).Where(p => !p.IsMembers).Select(p => p.Key).ToList();
                    var d = FailedParts.DrawPlain(() => c.Verify(g, Nl));
                    var views = FailedParts.DrawPlain(() => d.Views().Append(d.View3D()).ToList());
                    var drawn = new HashSet<string>(views.SelectMany(v => v.Primitives).Select(p => p.Part).OfType<string>());
                    Assert.True(drawn.SetEquals(parts), c.Name + ": " + string.Join(", ", drawn.Except(parts)) + " / " + string.Join(", ", parts.Except(drawn)));
                    foreach (var v in views)
                        Assert.DoesNotContain(v.Without(drawn).Primitives, p => (p is Polygon { Fill: var a } ? a : p is Circle { Fill: var b } ? b : Tone.None) is Tone.Plate or Tone.Bolt or Tone.Weld or Tone.Stiffener or Tone.Grout);
                }
    }

    /// <summary>The preview of a template without a node needs an example of every type that templates use.</summary>
    [Fact]
    public void Every_calculated_template_has_an_example()
    {
        foreach (string type in Templates.All.Select(t => t.Type).OfType<string>().Distinct())
        {
            var c = SteelConnections.Core.Joints.SampleJoints.For(type);
            Assert.True(c != null, type);
            Assert.NotEmpty(FailedParts.DrawPlain(() => c!.Verify(c.StartSizes(Nl), Nl).Views()));
        }
    }

    [Fact]
    public void A_header_plate_is_built_step_by_step()
    {
        var cases = Fits(ConnectionTypeTests.Node20());
        var parts = new List<ConnectionPart>();
        Assert.False(Find(cases, parts).Complete);
        Assert.Contains(PartList.Options(cases, parts), o => o.Slot.Key == "bolts:header" && o.Why == "first add header plate on the end of beam 21");
        parts = PartList.Add(cases, parts, Slot(cases, "plate:header"), Nl);
        var r = Find(cases, parts);
        Assert.Equal("Header plate", r.Case.Type.Name);   // not the flange plates, that need more
        Assert.Contains(PartList.Options(cases, parts), o => o.Slot.Key == "plate:fin" && o.Why == "not together with header plate on the end of beam 21");
        Assert.Contains(PartList.Options(cases, parts), o => o.Slot.Key == "plate:flange" && o.Why == "");
        foreach (string key in new[] { "weld:header", "bolts:header" }) parts = PartList.Add(cases, parts, Slot(cases, key), Nl);
        r = Find(cases, parts);
        Assert.True(r.Complete);
        // The flanges of the two beams are in each other's way until there are notches
        Assert.Contains(r.Case.Verify(r.Geometry, Nl).Detailing, x => !x.Passes && x.Name.Contains("top notch"));
        foreach (string key in new[] { "cut:top", "cut:bottom" }) parts = PartList.Add(cases, parts, Slot(cases, key), Nl);
        r = Find(cases, parts);
        Assert.True(r.Case.Verify(r.Geometry, Nl).Detailing.All(x => x.Passes));
        Assert.Equal(r.Case.StartSizes(Nl), r.Geometry);
        // The notches share their length
        parts = PartList.Change(r.Case, parts, new Dictionary<string, object> { ["nl"] = 150.0 });
        Assert.All(parts.Where(p => p.Key.StartsWith("cut:")), p => Assert.Equal(150.0, p.Values["nl"]));
        // Two more parts make it a moment connection
        foreach (string key in new[] { "plate:flange", "bolts:flange" }) parts = PartList.Add(cases, parts, Slot(cases, key), Nl);
        r = Find(cases, parts);
        Assert.True(r.Complete && r.Case.Type.Name == "Moment: flange plates" && r.Unused.Count == 0);
        // Without the plate its bolts and weld go too
        parts = PartList.Remove(cases, parts, parts.First(p => p.Key == "plate:header"));
        Assert.DoesNotContain(parts, p => p.Key.EndsWith(":header"));
        Assert.StartsWith("Moment: flange plates needs: header plate", Find(cases, parts).Needs);
    }

    [Fact]
    public void Parts_that_are_not_used_are_named()
    {
        var cases = Fits(ConnectionTypeTests.Node20());
        var fin = cases.First(c => c.Type.Name == "Fin plate");
        var parts = PartList.Of(fin, fin.StartSizes(Nl));
        var extended = PartList.Change(fin, parts, new Dictionary<string, object> { ["extended"] = true });
        var r = Find(cases, extended);
        Assert.True(r.Complete);
        Assert.Equal(new[] { "cut:bottom", "cut:top" }, r.Unused.Select(p => p.Key).OrderBy(k => k));
        Assert.Empty(r.Fields(r.Unused[0]));
        var other = new ConnectionPart("plate:header", "beam 99", new Dictionary<string, object>());
        Assert.Same(other, Assert.Single(Find(cases, parts.Append(other).ToList()).Unused));
    }

    /// <summary>At a corner the bolts say which beam lies on the column.</summary>
    [Fact]
    public void The_parts_choose_the_arrangement_of_a_corner()
    {
        var cases = Fits(ConnectionTypeTests.Node18());
        foreach (string on in new[] { "beam 17", "beam 18" })
        {
            var parts = PartList.Add(cases, new List<ConnectionPart>(), Slot(cases, "plate:cap"), Nl);
            parts = PartList.Add(cases, parts, Slot(cases, "bolts:cap", on), Nl);
            Assert.Equal($"Corner: {on.Substring(5)} on column", Find(cases, parts).Case.Name);
        }
    }

    [Fact]
    public void Each_part_shows_its_own_inputs()
    {
        foreach (var cases in Joints().Select(Fits))
            foreach (var c in cases)
            {
                var parts = PartList.Of(c, c.StartSizes(Nl));
                var r = PartList.In(c, parts, Nl);
                foreach (var p in parts)
                {
                    var keys = r.Fields(p).Where(f => f.Key != "").Select(f => f.Key).ToList();
                    Assert.True(keys.SequenceEqual(keys.Intersect(c.Slots.First(s => s.Fits(p)).Inputs)) && keys.Count > 0, c.Name + " " + p.Key);
                }
            }
    }
}
