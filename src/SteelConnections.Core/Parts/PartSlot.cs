using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Core.Parts;

/// <summary>
/// A part that a connection type knows: a plate, bolts, a weld, a stiffener, a cut or anchors, at one place on
/// the members. The same place in two types, such as the header plate of a header plate connection and of a
/// flange plate connection, has the same key and host.
/// </summary>
public sealed class PartSlot
{
    /// <summary>Kind and role, e.g. "plate:fin". The drawings use it too.</summary>
    public string Key { get; }
    /// <summary>The member it is on, e.g. "beam 18".</summary>
    public string Host { get; }
    /// <summary>Name for people, e.g. "Bolts through the web of beam 18".</summary>
    public string Name { get; }
    /// <summary>Keys of the type's inputs that belong to this part. What comes after the last dot is the part's own name for the value.</summary>
    public IReadOnlyList<string> Inputs { get; }

    public PartSlot(string key, string host, string name, params string[] inputs) { Key = key; Host = host; Name = name; Inputs = inputs; }

    /// <summary>The type cannot be calculated without it.</summary>
    public bool Required { get; init; } = true;
    /// <summary>It can only be added when one of these is there. They take it along when they are deleted.</summary>
    public IReadOnlyList<string> On { get; init; } = Array.Empty<string>();
    /// <summary>Input of the type that is true when the part is there.</summary>
    public string? Toggle { get; init; }
    /// <summary>Input of the type that switches the part off when it is true.</summary>
    public string? Off { get; init; }
    /// <summary>Values of the inputs when the part is not there.</summary>
    public IReadOnlyDictionary<string, object> Without { get; init; } = new Dictionary<string, object>();
    /// <summary>Values to start with when the usual sizes of the type have no such part.</summary>
    public IReadOnlyDictionary<string, object> Start { get; init; } = new Dictionary<string, object>();

    public const string Members = "members";
    /// <summary>Not a part, but what is assumed about the members, such as where a beam ends. It is always there.</summary>
    public bool IsMembers => Key == Members;
    public PartKind Kind => KindOf(Key);
    public bool Fits(ConnectionPart p) => p.Key == Key && (IsMembers || p.Host == Host);

    internal static string Own(string input) => input.Substring(input.LastIndexOf('.') + 1);
    internal static PartKind KindOf(string key) => key.Split(':')[0] switch
    {
        "plate" => PartKind.Plate, "bolts" => PartKind.Bolts, "anchors" => PartKind.Bolts, "weld" => PartKind.Weld, "stiffener" => PartKind.Stiffener, "cut" => PartKind.Cut, _ => PartKind.Members,
    };

    /// <summary>The part is in a design with these inputs.</summary>
    internal bool In(IReadOnlyDictionary<string, object> values) => !(Off != null && (bool)values[Off])
        && (Required || IsMembers || (Toggle != null ? (bool)values[Toggle] : (double)values[Inputs[0]] > 0));
}

public enum PartKind { Members, Plate, Bolts, Weld, Stiffener, Cut }

/// <summary>A part the user put in the connection, with its own sizes. Not changed after it is made.</summary>
public sealed class ConnectionPart
{
    public string Key { get; }
    public string Host { get; }
    public IReadOnlyDictionary<string, object> Values { get; }
    public ConnectionPart(string key, string host, IReadOnlyDictionary<string, object> values) { Key = key; Host = host; Values = values; }

    public bool IsMembers => Key == PartSlot.Members;
    public bool SamePlace(ConnectionPart o) => Key == o.Key && Host == o.Host;
    public ConnectionPart With(IEnumerable<KeyValuePair<string, object>> changes)
    {
        var all = Values.ToDictionary(v => v.Key, v => v.Value);
        foreach (var c in changes) all[c.Key] = c.Value;
        return new ConnectionPart(Key, Host, all);
    }
    public bool SameAs(ConnectionPart o) => SamePlace(o) && Values.Count == o.Values.Count && Values.All(v => o.Values.TryGetValue(v.Key, out var x) && Equals(v.Value, x));
    /// <summary>For a part that no type knows any more.</summary>
    public string Text => $"{Key.Replace(":", " ")} on {Host}";
}
