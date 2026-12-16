using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Connections;

namespace SteelConnections.Core.Parts;

/// <summary>A line in the Add menus.</summary>
/// <param name="Why">Why it cannot be added now. Empty if it can.</param>
/// <param name="There">It is in the connection already.</param>
public sealed record AddOption(PartSlot Slot, string Why, bool There);

/// <summary>
/// What the parts on the members add up to: the connection type that uses them best, what that type still
/// needs, and what it does not use. Sizes that are missing are the usual ones, only to have something to draw.
/// </summary>
public sealed class Recognition
{
    internal Recognition(ConnectionCase c, IReadOnlyList<PartSlot> missing, IReadOnlyList<ConnectionPart> unused, IReadOnlyDictionary<string, object> values, IReadOnlyList<ConnectionPart> parts)
    { Case = c; Missing = missing; Unused = unused; Values = values; _parts = parts; }

    private readonly IReadOnlyList<ConnectionPart> _parts;
    public ConnectionCase Case { get; }
    public IReadOnlyList<PartSlot> Missing { get; }
    public IReadOnlyList<ConnectionPart> Unused { get; }
    /// <summary>All inputs of the type.</summary>
    public IReadOnlyDictionary<string, object> Values { get; }
    public bool Complete => Missing.Count == 0;
    public IConnectionGeometry Geometry => Case.Geometry(Values);

    /// <summary>Keys of the parts that are not there, so must not be drawn.</summary>
    public ISet<string> NotThere => new HashSet<string>(Case.Slots.Where(s => !s.IsMembers && !Uses(s)).Select(s => s.Key));
    private bool Uses(PartSlot s) => _parts.Any(s.Fits) && !(s.Off != null && (bool)Values[s.Off]);

    /// <summary>E.g. "Header plate needs: bolts through the web of beam 18; weld between the plate and beam 21". Empty if complete.</summary>
    public string Needs => Complete ? "" : $"{Case.Type.Name} needs: {string.Join("; ", Missing.Select(s => char.ToLower(s.Name[0]) + s.Name.Substring(1)))}";

    /// <summary>The inputs of one part, for the ribbon. They keep the keys of the type.</summary>
    public IReadOnlyList<InputField> Fields(ConnectionPart part)
    {
        var slot = Case.Slots.FirstOrDefault(s => s.Fits(part));
        if (slot is null || (slot.Off != null && (bool)Values[slot.Off])) return Array.Empty<InputField>();
        var list = new List<InputField>();
        bool mine = false;
        foreach (var f in Case.Fields(Geometry))   // a text belongs to the input before it
        {
            if (f.Key != "") mine = slot.Inputs.Contains(f.Key) && !Disabled(f, slot);
            if (mine) list.Add(f with { Group = slot.Name + ", mm", EnabledBy = f.EnabledBy != null && slot.Inputs.Contains(f.EnabledBy.TrimStart('!')) ? f.EnabledBy : null });
        }
        return list;
    }
    /// <summary>Switched off by an input of another part.</summary>
    private bool Disabled(InputField f, PartSlot slot) =>
        f.EnabledBy is { } by && by.TrimStart('!') is var key && key != slot.Toggle && !slot.Inputs.Contains(key) && (bool)Values[key] == by.StartsWith("!", StringComparison.Ordinal);

    public string NameOf(ConnectionPart part) => Case.Slots.FirstOrDefault(s => s.Fits(part))?.Name ?? part.Text;
}

/// <summary>Goes from a list of parts to a connection type with its sizes, and back.</summary>
public static class PartList
{
    /// <summary>The parts of a design of one of our types.</summary>
    public static List<ConnectionPart> Of(ConnectionCase c, IConnectionGeometry geometry)
    {
        var values = Inputs(c, geometry);
        return c.Slots.Where(s => s.Inputs.Count > 0 && s.In(values)).Select(s => Make(s, values)).ToList();
    }

    private static ConnectionPart Make(PartSlot s, IReadOnlyDictionary<string, object> values) =>
        new(s.Key, s.IsMembers ? "" : s.Host, s.Inputs.ToDictionary(PartSlot.Own, k => values[k]));

    public static Dictionary<string, object> Inputs(ConnectionCase c, IConnectionGeometry geometry) =>
        c.Fields(geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!);

    /// <summary>The type that uses the most of these parts and, of those, misses the least. Null if no type fits the joint.</summary>
    public static Recognition? Recognise(IReadOnlyList<ConnectionCase> cases, IReadOnlyList<ConnectionPart> parts, NationalAnnex na) =>
        cases.OrderBy(c => parts.Count(p => !p.IsMembers && !c.Slots.Any(s => s.Fits(p))))
            .ThenBy(c => c.Slots.Count(s => IsMissing(s, parts))).Select(c => In(c, parts, na)).FirstOrDefault();

    private static bool IsMissing(PartSlot s, IReadOnlyList<ConnectionPart> parts) => s.Required && !s.IsMembers && !parts.Any(s.Fits);

    /// <summary>These parts seen as this type.</summary>
    public static Recognition In(ConnectionCase c, IReadOnlyList<ConnectionPart> parts, NationalAnnex na)
    {
        var values = c.Usual(na).ToDictionary(v => v.Key, v => v.Value);
        var there = parts.Select(p => (Part: p, Slot: c.Slots.FirstOrDefault(s => s.Fits(p)))).Where(x => x.Slot != null).ToList();
        foreach (var s in c.Slots.Where(s => !s.IsMembers && there.All(x => x.Slot != s)))
        {
            if (s.Toggle != null) values[s.Toggle] = false;
            foreach (var v in s.Without) values[v.Key] = v.Value;
        }
        for (int i = there.Count - 1; i >= 0; i--)   // an input that two parts share comes from the first
        {
            var (part, slot) = (there[i].Part, there[i].Slot!);
            if (slot.Toggle != null) values[slot.Toggle] = true;
            foreach (string key in slot.Inputs) if (part.Values.TryGetValue(PartSlot.Own(key), out var v)) values[key] = v;
        }
        c.Bare(values, key => there.Any(x => x.Part.Key == key));
        var unused = parts.Where(p => !p.IsMembers && there.All(x => x.Part != p || (x.Slot!.Off != null && (bool)values[x.Slot.Off]))).ToList();
        return new Recognition(c, c.Slots.Where(s => IsMissing(s, parts)).ToList(), unused, values, parts);
    }

    /// <summary>All parts that some type could have here, and whether each can be added to these parts.</summary>
    public static IReadOnlyList<AddOption> Options(IReadOnlyList<ConnectionCase> cases, IReadOnlyList<ConnectionPart> parts)
    {
        var list = new List<AddOption>();
        foreach (var slot in cases.SelectMany(c => c.Slots).Where(s => !s.IsMembers))
        {
            if (list.Any(o => (o.Slot.Key, o.Slot.Host) == (slot.Key, slot.Host))) continue;
            bool Has(ConnectionCase c, PartSlot s) => c.Slots.Any(x => (x.Key, x.Host) == (s.Key, s.Host));
            var with = cases.Where(c => Has(c, slot)).ToList();
            var blocks = parts.Where(p => !p.IsMembers).Where(p => !with.Any(c => c.Slots.Any(s => s.Fits(p)))).ToList();
            string why = "";
            if (!with.Any(c => parts.All(p => p.IsMembers || c.Slots.Any(s => s.Fits(p)))))
                why = "not together with " + (blocks.Count > 0 ? Lower(NameOf(cases, blocks[0])) : "the other parts");
            else if (slot.On.Count > 0 && !parts.Any(p => slot.On.Contains(p.Key)))
                why = "first add " + string.Join(" or ", with.SelectMany(c => c.Slots).Where(s => slot.On.Contains(s.Key)).Select(s => Lower(s.Name)).Distinct());
            list.Add(new AddOption(slot, why, parts.Any(slot.Fits)));
        }
        return list;
    }
    private static string Lower(string name) => char.ToLower(name[0]) + name.Substring(1);
    public static string NameOf(IReadOnlyList<ConnectionCase> cases, ConnectionPart part) => cases.SelectMany(c => c.Slots).FirstOrDefault(s => s.Fits(part))?.Name ?? part.Text;

    /// <summary>Adds a part with usual sizes.</summary>
    public static List<ConnectionPart> Add(IReadOnlyList<ConnectionCase> cases, IReadOnlyList<ConnectionPart> parts, PartSlot slot, NationalAnnex na)
    {
        // The type that this part belongs to gives the sizes
        var place = new ConnectionPart(slot.Key, slot.Host, new Dictionary<string, object>());
        var c = Recognise(cases, parts.Append(place).ToList(), na)!.Case;
        var mine = c.Slots.First(s => s.Fits(place));
        var usual = c.Usual(na).ToDictionary(v => v.Key, v => v.Value);
        if (!mine.In(usual)) foreach (var v in mine.Start) usual[v.Key] = v.Value;
        foreach (var p in parts)   // the notch length, for one, is the same for the notch at the top and at the bottom
            if (c.Slots.FirstOrDefault(s => s.Fits(p)) is { } other)
                foreach (string shared in other.Inputs.Intersect(mine.Inputs)) if (p.Values.TryGetValue(PartSlot.Own(shared), out var v)) usual[shared] = v;
        return parts.Append(Make(mine, usual)).ToList();
    }

    /// <summary>Removes a part and what is on it.</summary>
    public static List<ConnectionPart> Remove(IReadOnlyList<ConnectionCase> cases, IReadOnlyList<ConnectionPart> parts, ConnectionPart part)
    {
        var left = parts.Where(p => !p.SamePlace(part)).ToList();
        var slots = cases.SelectMany(c => c.Slots).ToList();
        return left.Where(p => slots.FirstOrDefault(s => s.Fits(p)) is not { } s || s.On.Count == 0 || !s.On.Contains(part.Key) || left.Any(x => s.On.Contains(x.Key))).ToList();
    }

    /// <summary>Takes over values by the keys of the type. An input that two parts share changes in both.</summary>
    public static List<ConnectionPart> Change(ConnectionCase c, IReadOnlyList<ConnectionPart> parts, IReadOnlyDictionary<string, object> values)
    {
        var all = parts.ToList();
        if (c.Slots.FirstOrDefault(s => s.IsMembers) is { } m && m.Inputs.Any(values.ContainsKey) && !all.Any(m.Fits)) all.Insert(0, new ConnectionPart(m.Key, "", new Dictionary<string, object>()));
        return all.Select(p => c.Slots.FirstOrDefault(s => s.Fits(p)) is not { } s ? p
            : p.With(s.Inputs.Where(values.ContainsKey).Select(k => new KeyValuePair<string, object>(PartSlot.Own(k), values[k])))).ToList();
    }
}
