using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Materials;

namespace SteelConnections.Fem;

/// <summary>One steel part of a model, for the report and the colours. Bolts are not in this list.</summary>
/// <param name="Set">Element set in the mesh.</param>
/// <param name="Name">What to call it in a table, e.g. "Cap plate".</param>
/// <param name="T">Thickness that fy belongs to, mm.</param>
public sealed record FemPart(string Set, string Name, string Size, SteelGrade Steel, double T, int Colour = 0xC4D4E6);

/// <summary>A connection divided into elements, and the words to describe it. Each connection type makes its own.</summary>
public abstract record FemModel(FeMesh Mesh, IReadOnlyList<(string Set, double X, double Y)> Bolts)
{
    /// <summary>Axis of the bolts: 0 = x, 2 = z. The parts that they hold touch each other where this coordinate is 0.</summary>
    public abstract int BoltAxis { get; }
    /// <summary>Cut ends that are held in all directions.</summary>
    public abstract string Held { get; }
    /// <summary>Half the size of the model, mm: to choose how much to enlarge the displacement.</summary>
    public abstract double HalfSize { get; }

    public abstract IReadOnlyList<FemPart> Parts { get; }
    /// <summary>Name of the part in a sentence.</summary>
    public string PartName(string set) => Parts.FirstOrDefault(p => p.Set == set)?.Name is { } n ? (n.StartsWith("T ") ? n : char.ToLowerInvariant(n[0]) + n.Substring(1)) : set;

    public abstract string BoltName(FemBolt b);
    /// <summary>The two directions of the bolt shear, e.g. "along the beam".</summary>
    public abstract (string X, string Y) ShearNames { get; }
    /// <summary>What the support reaction is compared with.</summary>
    public abstract (string Name, string Model, string Robot) Balance { get; }
    /// <summary>How the model is made, for the report: name and text.</summary>
    public abstract IEnumerable<(string Name, string Text)> About(FemResult r);
    /// <summary>One line above the table of loads: where they come from and the axes.</summary>
    public abstract string LoadText(FemResult r);
    public abstract IEnumerable<(string Name, NodalLoad? Load)> LoadRows(FemLoads loads);
    /// <summary>What to know before using the numbers.</summary>
    public abstract IReadOnlyList<string> Notes { get; }
    /// <summary>How the parts slide before they touch, for the report on how it was solved. Empty: they do not.</summary>
    public abstract string SlipNote { get; }

    internal static double Along(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    /// <summary>Outer sizes of a part.</summary>
    protected static string Box(FeMesh mesh, string set)
    {
        var p = mesh.InSet(set).SelectMany(e => e.Nodes).Distinct().Select(n => mesh.Nodes[n]).ToList();
        return p.Count == 0 ? "" : $"{p.Max(q => q.X) - p.Min(q => q.X):0.#} × {p.Max(q => q.Y) - p.Min(q => q.Y):0.#} × {p.Max(q => q.Z) - p.Min(q => q.Z):0.#}";
    }
}

/// <summary>Loads on an FEM model, and what its support must carry.</summary>
/// <param name="Support">Force and moment of the support on the model.</param>
public record FemLoads(FemLoadCase Case, NodalLoad Support);
