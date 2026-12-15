using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Fem;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
}

public enum ElementKind { Solid8, Gap, Spring }

public sealed record FeElement(int Id, ElementKind Kind, int[] Nodes, string Set);

/// <summary>Cross-section where the model is cut from the structure.</summary>
public sealed record CutEnd(string Name, Vec3 Centre, IReadOnlyList<int> Nodes);

/// <summary>Mesh with 1-based nodes. Nodes at the same place are shared only within one body.</summary>
public sealed class FeMesh
{
    private readonly Dictionary<(int, long, long, long), int> _index = new();
    private readonly List<Vec3> _nodes = new() { default }; // 1-based
    private readonly List<FeElement> _elements = new();
    private IReadOnlyList<(FeElement Element, int[] Nodes)>? _surface;
    private const double Tol = 1e-3;

    public IReadOnlyList<Vec3> Nodes => _nodes;
    public int NodeCount => _nodes.Count - 1;
    public IReadOnlyList<FeElement> Elements => _elements;
    /// <summary>Material name per element set.</summary>
    public Dictionary<string, string> Materials { get; } = new();
    /// <summary>Per contact set: direction from the first to the second node, and the distance they can move before they touch.</summary>
    public Dictionary<string, (Vec3 Direction, double Clearance)> Gaps { get; } = new();
    public Dictionary<string, CutEnd> Ends { get; } = new();

    private static (int, long, long, long) Key(Vec3 p, int body) =>
        (body, (long)Math.Round(p.X / Tol), (long)Math.Round(p.Y / Tol), (long)Math.Round(p.Z / Tol));

    /// <summary>Returns the body's node at p (within tolerance) or creates one.</summary>
    public int Node(Vec3 p, int body)
    {
        var k = Key(p, body);
        if (_index.TryGetValue(k, out int id)) return id;
        _nodes.Add(p);
        return _index[k] = _nodes.Count - 1;
    }

    public int? FindNode(Vec3 p, int body) => _index.TryGetValue(Key(p, body), out int id) ? id : null;

    public FeElement Add(ElementKind kind, string set, params int[] nodes)
    {
        var e = new FeElement(_elements.Count + 1, kind, nodes, set);
        _elements.Add(e);
        return e;
    }

    public IEnumerable<FeElement> InSet(string set) => _elements.Where(e => e.Set == set);

    private static readonly int[][] Faces =
        { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 } };

    /// <summary>The six faces of a solid, corners counter-clockwise seen from outside.</summary>
    public static IEnumerable<int[]> FacesOf(FeElement e) => Faces.Select(f => f.Select(i => e.Nodes[i]).ToArray());

    /// <summary>Faces that belong to one element only: what you see from outside.</summary>
    public IReadOnlyList<(FeElement Element, int[] Nodes)> Surface => _surface ??= _elements.Where(e => e.Kind == ElementKind.Solid8)
        .SelectMany(e => FacesOf(e).Select(f => (Element: e, Nodes: f)))
        .GroupBy(f => { var s = f.Nodes.OrderBy(n => n).ToArray(); return (s[0], s[1], s[2], s[3]); })
        .Where(f => f.Count() == 1).Select(f => f.First()).ToList();
}
