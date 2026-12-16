using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using SteelConnections.Core.Connections;
using SteelConnections.Core.Joints;

namespace SteelConnections.Core.Saving;

/// <summary>A bar at the node, as it was when the connection was saved.</summary>
[DataContract]
public sealed record SavedBar(
    [property: DataMember(Name = "bar", Order = 0)] int Bar,
    [property: DataMember(Name = "section", Order = 1)] string Section,
    [property: DataMember(Name = "material", Order = 2)] string Material);

/// <summary>
/// One connection as it is kept beside the Robot model: the type and the sizes, calculated or not, and how
/// the last calculation ended. The checks themselves are repeated with the forces in Robot.
/// </summary>
[DataContract]
public sealed class SavedConnection
{
    [DataMember(Name = "node", Order = 0)] public int Node { get; set; }
    /// <summary>Name in the list of connections. It also says which beam lies on the column at a corner.</summary>
    [DataMember(Name = "connection", Order = 1)] public string Connection { get; set; } = "";
    /// <summary>What was connected, e.g. "Cap plate under a beam end". Other sizes are needed when this changes.</summary>
    [DataMember(Name = "title", Order = 2)] public string Title { get; set; } = "";
    /// <summary>True if the user changed the sizes, false if they are the program's proposal.</summary>
    [DataMember(Name = "edited", Order = 3)] public bool Edited { get; set; }
    /// <summary>Values of the ribbon inputs by key: a number, true or false, or a text.</summary>
    [DataMember(Name = "values", Order = 4)] public Dictionary<string, object> Values { get; set; } = new();
    [DataMember(Name = "bars", Order = 5)] public List<SavedBar> Bars { get; set; } = new();
    /// <summary>Element size chosen for the FEM, mm.</summary>
    [DataMember(Name = "femMesh", Order = 6)] public double FemMesh { get; set; }
    [DataMember(Name = "saved", Order = 7)] public string SavedText { get; set; } = "";
    [DataMember(Name = "savedBy", Order = 8)] public string SavedBy { get; set; } = "";
    [DataMember(Name = "plugin", Order = 9)] public string Plugin { get; set; } = "";
    /// <summary>The sizes in words, for the list of connections.</summary>
    [DataMember(Name = "sizes", Order = 10)] public string? Sizes { get; set; }
    /// <summary>How the last calculation of these sizes ended, e.g. "OK" or "FAILS". Null if they were not calculated.</summary>
    [DataMember(Name = "result", Order = 11)] public string? Result { get; set; }
    /// <summary>Highest utilization in that calculation.</summary>
    [DataMember(Name = "used", Order = 12)] public double Used { get; set; }
    /// <summary>The most used check, or what is wrong.</summary>
    [DataMember(Name = "check", Order = 13)] public string? Check { get; set; }
    [DataMember(Name = "calculated", Order = 14)] public string? CalculatedText { get; set; }

    public DateTime? SavedAt => DateTime.TryParse(SavedText, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : null;

    public static SavedConnection From(int node, ConnectionDesign design, IEnumerable<JointMember> members, bool edited, double femMesh, DateTime now, string user, string plugin) => new()
    {
        Node = node, Connection = design.Case.Name, Title = design.Case.Title, Edited = edited, FemMesh = femMesh,
        Values = design.Case.Fields(design.Geometry).Where(f => f.Key != "").ToDictionary(f => f.Key, f => f.Value!),
        Sizes = design.Geometry.Describe(), Bars = BarsOf(members), SavedText = now.ToString("yyyy-MM-ddTHH:mm:ss"), SavedBy = user, Plugin = plugin,
    };

    /// <summary>The bars of a joint, each once.</summary>
    public static List<SavedBar> BarsOf(IEnumerable<JointMember> members) =>
        members.Select(m => new SavedBar(m.Bar, m.Section.Name, m.Material)).Distinct().OrderBy(b => b.Bar).ToList();

    /// <summary>Keeps the result of the last calculation. Only for the same sizes.</summary>
    public void TakeResult(SavedConnection o) => (Result, Used, Check, CalculatedText) = (o.Result, o.Used, o.Check, o.CalculatedText);

    /// <summary>The same connection with the same result, whenever and by whomever it was saved.</summary>
    public bool SameAs(SavedConnection? o) => o != null && (Edited, FemMesh, Result, CalculatedText) == (o.Edited, o.FemMesh, o.Result, o.CalculatedText) && SameSizes(o);

    /// <summary>The same connection of the same bars with the same sizes.</summary>
    public bool SameSizes(SavedConnection? o) => o != null && (Node, Connection, Title) == (o.Node, o.Connection, o.Title)
        && Bars.SequenceEqual(o.Bars) && Values.Count == o.Values.Count && Values.All(v => o.Values.TryGetValue(v.Key, out var other) && Equals(Plain(v.Value), Plain(other)));

    /// <summary>Finds this connection among those that fit the joint now. Null, with the reason, if it does not fit any more.</summary>
    public (ConnectionCase Case, IConnectionGeometry Geometry)? Restore(IEnumerable<ConnectionCase> fits, out string reason)
    {
        var found = fits.FirstOrDefault(c => c.Name == Connection);
        if (found is null) { reason = "this type does not fit the joint any more"; return null; }
        if (found.Title != Title) { reason = $"the joint was \"{Title}\" and is now \"{found.Title}\""; return null; }
        try
        {
            reason = "";
            return (found, found.Geometry(Values.ToDictionary(v => v.Key, v => Plain(v.Value))));
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidCastException or InvalidOperationException or FormatException or ArgumentException or NullReferenceException)
        {
            reason = "the saved sizes cannot be read: " + ex.Message;
            return null;
        }
    }

    /// <summary>What is different at the node since the connection was saved. Empty if nothing is.</summary>
    public string Changes(IEnumerable<JointMember> members)
    {
        var now = BarsOf(members);
        static string Text(SavedBar b) => $"{b.Section}, {b.Material}";
        var text = new List<string>();
        foreach (var old in Bars)
        {
            var same = now.FirstOrDefault(b => b.Bar == old.Bar);
            if (same is null) text.Add($"bar {old.Bar} is gone");
            else if (same != old) text.Add($"bar {old.Bar} was {Text(old)} and is now {Text(same)}");
        }
        text.AddRange(now.Where(b => Bars.All(o => o.Bar != b.Bar)).Select(b => $"bar {b.Bar} is new"));
        return string.Join("; ", text);
    }

    /// <summary>JSON has one kind of number. The inputs want a double.</summary>
    private static object Plain(object v) => v is bool or string ? v : Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture);
}
