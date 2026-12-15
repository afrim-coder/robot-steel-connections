using System;
using System.Collections.Generic;
using System.Linq;

namespace SteelConnections.Fem;

/// <summary>
/// The outside of a calculated model, ready to draw from any side: corners with smooth values and shading, and
/// the real edges of the parts. The limits between elements are not edges. Made once per result.
/// </summary>
internal sealed class FemSurface
{
    /// <summary>Values at a corner belong to one part, so a thin plate does not colour the thick one beside it.
    /// Shading belongs to one side of that part, so its edges stay sharp.</summary>
    internal readonly record struct Corner(int Node, int Value, int Side);

    public IReadOnlyList<(FeElement Element, Corner[] Corners, bool Bolt)> Faces { get; }
    public IReadOnlyList<(int A, int B, int FaceA, int FaceB)> Edges { get; }
    public int SideCount { get; }
    private readonly Dictionary<FemMap, double[]> _values = new();
    private readonly List<(string Set, int Node)> _at = new();
    private readonly CapPlateFemResult _result;

    public FemSurface(CapPlateFemResult r)
    {
        _result = r;
        var mesh = r.Model.Mesh;
        var valueIndex = new Dictionary<(string, int), int>();
        var sideIndex = new Dictionary<(string, int, int), int>();
        var faces = new List<(FeElement, Corner[], bool)>();
        var edges = new Dictionary<(int, int), List<(int Face, string Set, int Side)>>();
        foreach (var (e, nodes) in mesh.Surface)
        {
            // All parts are boxes: the side is the axis direction of the face before it moved
            var n = (mesh.Nodes[nodes[2]] - mesh.Nodes[nodes[0]]).Cross(mesh.Nodes[nodes[3]] - mesh.Nodes[nodes[1]]);
            double ax = Math.Abs(n.X), ay = Math.Abs(n.Y), az = Math.Abs(n.Z);
            int side = ax >= ay && ax >= az ? (n.X > 0 ? 0 : 1) : ay >= az ? (n.Y > 0 ? 2 : 3) : n.Z > 0 ? 4 : 5;
            var corners = nodes.Select(node =>
            {
                if (!valueIndex.TryGetValue((e.Set, node), out int v)) { valueIndex[(e.Set, node)] = v = _at.Count; _at.Add((e.Set, node)); }
                if (!sideIndex.TryGetValue((e.Set, node, side), out int s)) sideIndex[(e.Set, node, side)] = s = sideIndex.Count;
                return new Corner(node, v, s);
            }).ToArray();
            for (int i = 0; i < 4; i++)
            {
                int a = nodes[i], b = nodes[(i + 1) % 4];
                var key = a < b ? (a, b) : (b, a);
                if (!edges.TryGetValue(key, out var list)) edges[key] = list = new();
                list.Add((faces.Count, e.Set, side));
            }
            faces.Add((e, corners, mesh.Materials[e.Set] == "BOLTSTEEL"));
        }
        Faces = faces;
        SideCount = sideIndex.Count;
        Edges = edges.Where(x => x.Value.Count == 1 || x.Value.Any(f => f.Set != x.Value[0].Set || f.Side != x.Value[0].Side))
            .Select(x => (x.Key.Item1, x.Key.Item2, x.Value[0].Face, x.Value[x.Value.Count - 1].Face)).ToList();
    }

    /// <summary>Value at every corner, by Corner.Value.</summary>
    public double[] Values(FemMap map)
    {
        if (_values.TryGetValue(map, out var known)) return known;
        var nodal = map == FemMap.Stress ? _result.NodeStress : map == FemMap.PlasticStrain ? _result.NodePlasticStrain : null;
        return _values[map] = _at.Select(at => nodal is null
            ? _result.Displacement.TryGetValue(at.Node, out var u) ? u.Length : 0
            : nodal.TryGetValue(at, out double v) ? v : 0).ToArray();
    }

    /// <summary>
    /// Smooth values at the nodes of each part. CalculiX gives a value near each of the eight corners of an element;
    /// a node gets the mean of the values next to it in the elements around it.
    /// </summary>
    /// <param name="rows">Element number, number of the point in the element (1 to 8), and the value.</param>
    internal static Dictionary<(string Set, int Node), double> AtNodes(FeMesh mesh, IEnumerable<(int Element, int Point, double Value)> rows)
    {
        int[] corner = { 0, 1, 3, 2, 4, 5, 7, 6 };   // CalculiX counts its points row by row, the corners go round
        var sums = new Dictionary<(string, int), (double Sum, int Count)>();
        foreach (var (element, point, value) in rows)
        {
            var e = mesh.Elements[element - 1];
            var key = (e.Set, e.Nodes[corner[point - 1]]);
            sums.TryGetValue(key, out var s);
            sums[key] = (s.Sum + value, s.Count + 1);
        }
        return sums.ToDictionary(s => s.Key, s => s.Value.Sum / s.Value.Count);
    }
}
