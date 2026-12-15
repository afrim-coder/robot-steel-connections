using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Fem;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
}

public enum ElementKind { Shell4, Beam2, Gap }

public sealed record FeElement(int Id, ElementKind Kind, int[] Nodes, string Set);

/// <summary>
/// Shell thickness / material per element set. Shells use S4 (full integration, good for plasticity).
/// </summary>
public sealed record ShellSection(string ElementSet, double Thickness, string Material);

public sealed record RigidBody(string Name, int RefNode, int RotNode, IReadOnlyList<int> Nodes);

/// <summary>Simple indexed mesh with node merging on a tolerance grid.</summary>
public sealed class FeMesh
{
    private readonly Dictionary<(long, long, long), int> _index = new();
    private readonly List<Vec3> _nodes = new() { default }; // 1-based
    private readonly List<FeElement> _elements = new();
    private const double Tol = 1e-3;

    public IReadOnlyList<Vec3> Nodes => _nodes;
    public int NodeCount => _nodes.Count - 1;
    public IReadOnlyList<FeElement> Elements => _elements;
    public List<ShellSection> ShellSections { get; } = new();
    public List<RigidBody> RigidBodies { get; } = new();
    public Dictionary<string, List<int>> NodeSets { get; } = new();

    private static (long, long, long) Key(Vec3 p) =>
        ((long)Math.Round(p.X / Tol), (long)Math.Round(p.Y / Tol), (long)Math.Round(p.Z / Tol));

    /// <summary>Returns the existing node at p (within tolerance) or creates one.</summary>
    public int Node(Vec3 p)
    {
        var k = Key(p);
        if (_index.TryGetValue(k, out int id)) return id;
        _nodes.Add(p);
        id = _nodes.Count - 1;
        _index[k] = id;
        return id;
    }

    /// <summary>Always creates a new node, even if one exists at p (for reference nodes).</summary>
    public int FreeNode(Vec3 p) { _nodes.Add(p); return _nodes.Count - 1; }

    public int? FindNode(Vec3 p) => _index.TryGetValue(Key(p), out int id) ? id : null;

    public FeElement Add(ElementKind kind, string set, params int[] nodes)
    {
        var e = new FeElement(_elements.Count + 1, kind, nodes, set);
        _elements.Add(e);
        return e;
    }

    public void AddToNodeSet(string name, IEnumerable<int> ids)
    {
        if (!NodeSets.TryGetValue(name, out var list)) NodeSets[name] = list = new List<int>();
        foreach (var id in ids) if (!list.Contains(id)) list.Add(id);
    }

    public IEnumerable<FeElement> InSet(string set) => _elements.Where(e => e.Set == set);

    /// <summary>
    /// Meshes a flat rectangular region with 4-node shells on the tensor grid (u along a, v along b).
    /// p(u, v) maps grid coordinates to 3D. Returns the node ids [iu, iv].
    /// </summary>
    public int[,] Plate(string set, IReadOnlyList<double> us, IReadOnlyList<double> vs, Func<double, double, Vec3> p)
    {
        var ids = new int[us.Count, vs.Count];
        for (int i = 0; i < us.Count; i++)
            for (int j = 0; j < vs.Count; j++)
                ids[i, j] = Node(p(us[i], vs[j]));
        for (int i = 0; i < us.Count - 1; i++)
            for (int j = 0; j < vs.Count - 1; j++)
                Add(ElementKind.Shell4, set, ids[i, j], ids[i + 1, j], ids[i + 1, j + 1], ids[i, j + 1]);
        return ids;
    }

    /// <summary>
    /// Grid of coordinates between lo and hi that includes every "key" value in range and has spacing ≤ h.
    /// </summary>
    public static List<double> Grid(double lo, double hi, double h, IEnumerable<double> keys)
    {
        var k = keys.Where(x => x > lo + 1e-6 && x < hi - 1e-6).Append(lo).Append(hi)
                    .Select(x => Math.Round(x, 3)).Distinct().OrderBy(x => x).ToList();
        var result = new List<double> { k[0] };
        for (int i = 1; i < k.Count; i++)
        {
            double a = k[i - 1], b = k[i];
            int n = Math.Max(1, (int)Math.Ceiling((b - a) / h - 1e-9));
            for (int s = 1; s <= n; s++) result.Add(Math.Round(a + (b - a) * s / n, 3));
        }
        return result;
    }
}
