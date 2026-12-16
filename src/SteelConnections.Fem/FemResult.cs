using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Fem;

/// <summary>Forces in one bolt at the contact plane, N. Tension is positive. X and Y are the two directions square to the bolt; the model has their names.</summary>
public sealed record FemBolt(double X, double Y, double Axial, double ShearX, double ShearY)
{
    public double Shear => Math.Sqrt(ShearX * ShearX + ShearY * ShearY);
}

/// <summary>The largest values at one load step. Bolt forces in N.</summary>
/// <param name="Iterations">Rounds CalculiX needed to find balance.</param>
/// <param name="Cuts">How often CalculiX found no balance here and tried again with a smaller load step.</param>
public sealed record FemStep(int Number, double Load, int Iterations, int Cuts, double MaxDisplacement, double MaxStress, string MaxStressPart,
    double MaxPlasticStrain, string MaxStrainPart, double MaxBoltTension, double MaxBoltShear)
{
    public bool WithinLimit => MaxPlasticStrain <= FemLimits.PlasticStrainLimit;
}

/// <summary>Result of the last load step within the 5 % strain limit.</summary>
public sealed class FemResult
{
    public string CaseName { get; internal set; } = "";
    public BoltSize Bolt { get; internal set; } = null!;
    public BoltGrade BoltGrade { get; internal set; } = null!;
    public FemModel Model { get; internal set; } = null!;
    /// <summary>Part of the design load carried within the strain limit; 1 = all of it.</summary>
    public double LoadFactor { get; internal set; }
    public bool FullLoad => LoadFactor > 0.999;
    /// <summary>At full load (or at the last step) the strain went over the limit, or the model gave way.</summary>
    public string StopReason { get; internal set; } = "";
    /// <summary>Displacement per node, mm.</summary>
    public IReadOnlyDictionary<int, Vec3> Displacement { get; internal set; } = null!;
    /// <summary>Highest von Mises stress and equivalent plastic strain in each element.</summary>
    public IReadOnlyDictionary<int, double> Stress { get; internal set; } = null!;
    public IReadOnlyDictionary<int, double> PlasticStrain { get; internal set; } = null!;
    /// <summary>The same per part and node, averaged between the elements. Only for the colours: the largest values come from the elements.</summary>
    public IReadOnlyDictionary<(string Set, int Node), double> NodeStress { get; internal set; } = null!;
    public IReadOnlyDictionary<(string Set, int Node), double> NodePlasticStrain { get; internal set; } = null!;
    private FemSurface? _surface;
    internal FemSurface Surface => _surface ??= new FemSurface(this);
    public double MaxDisplacement { get; internal set; }
    public double MaxStress { get; internal set; }
    public double MaxPlasticStrain { get; internal set; }
    public string MaxStressPart { get; internal set; } = "";
    public string MaxStrainPart { get; internal set; } = "";
    public IReadOnlyList<FemBolt> Bolts { get; internal set; } = null!;
    /// <summary>Bolt forces at every load step up to the last one within the limit.</summary>
    public IReadOnlyList<(double Load, IReadOnlyList<FemBolt> Bolts)> BoltSteps { get; internal set; } = null!;

    /// <summary>Where the bolted parts press on each other, and how hard (N). Only for runs without friction.</summary>
    public IEnumerable<(Vec3 At, double Force)> Contact() => Model.Mesh.InSet("CONTACT")
        .Select(e => (Model.Mesh.Nodes[e.Nodes[0]], CalculixDeck.GapStiffness * FemModel.Along(Displacement[e.Nodes[0]] - Displacement[e.Nodes[1]], Model.BoltAxis))).Where(c => c.Item2 > 0);
    /// <summary>Every load step that CalculiX solved, also a last one over the strain limit.</summary>
    public IReadOnlyList<FemStep> Steps { get; internal set; } = null!;
    public FemMaterials Materials { get; internal set; } = null!;
    public FemLoads Loads { get; internal set; } = null!;
    public double ElementSize { get; internal set; }
    public int PlateLayers { get; internal set; }
    public double Friction { get; internal set; }
    /// <summary>What CalculiX wrote about itself and its warnings.</summary>
    public string SolverVersion { get; internal set; } = "";
    public IReadOnlyList<string> SolverWarnings { get; internal set; } = Array.Empty<string>();
    /// <summary>Upward reaction at the support and what it should be at the same load, N.</summary>
    public double Reaction { get; internal set; }
    public double ExpectedReaction { get; internal set; }
    public double EquilibriumError => ExpectedReaction == 0 ? 0 : Reaction / ExpectedReaction - 1;
    public double Seconds { get; internal set; }

    public CheckResult StrainCheck => new("FEM: plastic strain", "EN 1993-1-5 Annex C.8", "εp,max ≤ 5 %",
        $"{MaxPlasticStrain:P2} in the {MaxStrainPart} at {LoadFactor:P0} of the load", MaxPlasticStrain, FemLimits.PlasticStrainLimit, "-", CaseName);
    public CheckResult LoadCheck => new("FEM: load carried", "EN 1993-1-5 Annex C.8", "Load carried within 5 % strain ≥ design load",
        StopReason == "" ? "The full load is carried" : StopReason, 1, LoadFactor, "-", CaseName);
    public NationalAnnex Annex { get; internal set; } = null!;
    /// <summary>The worst bolt for tension, shear and both together. FEM forces already include prying.</summary>
    public IReadOnlyList<(string Name, FemBolt Bolt, CheckResult Check)> BoltChecks
    {
        get
        {
            var r = new BoltResistance(Bolt, BoltGrade, Annex);
            (string, FemBolt, CheckResult) Worst(string name, Func<FemBolt, CheckResult> check) =>
                Bolts.Select(b => (name, b, check(b))).OrderByDescending(c => c.Item3.Utilization).First();
            return new[]
            {
                Worst("tension", b => r.Tension(Math.Max(0, b.Axial))), Worst("shear", b => r.Shear(b.Shear)),
                Worst("shear + tension", b => r.CombinedShearTension(b.Shear, Math.Max(0, b.Axial))),
            };
        }
    }
    public bool Passes => FullLoad && StrainCheck.Passes && BoltChecks.All(c => c.Check.Passes);
}
