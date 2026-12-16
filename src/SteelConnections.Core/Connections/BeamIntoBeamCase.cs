using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Sections;

namespace SteelConnections.Core.Connections;

/// <summary>What all connections of a beam that ends against a beam have in common.</summary>
public abstract class BeamIntoBeamCase : ConnectionCase
{
    protected BeamIntoBeamCase(IConnectionType type, BeamIntoBeam joint)
    {
        Type = type; Joint = joint;
        static ISection Section(SectionSize s) => new(s.Name, s.H, s.B, s.Tw, s.Tf, s.R);
        Primary = Section(joint.Primary.Section); PrimarySteel = SteelGrade.Parse(joint.Primary.Material);
        Secondary = Section(joint.Secondary.Section); SecondarySteel = SteelGrade.Parse(joint.Secondary.Material);
    }

    public override IConnectionType Type { get; }
    public BeamIntoBeam Joint { get; }
    /// <summary>The beam that runs on.</summary>
    protected ISection Primary { get; }
    protected SteelGrade PrimarySteel { get; }
    /// <summary>The beam that ends here.</summary>
    protected ISection Secondary { get; }
    protected SteelGrade SecondarySteel { get; }

    /// <summary>The beam that runs on, and the one that ends here, by number.</summary>
    protected string On => $"beam {Joint.Primary.Bar}";
    protected string End => $"beam {Joint.Secondary.Bar}";

    /// <summary>The notches in the beam that ends here. They have one length.</summary>
    protected IEnumerable<PartSlot> Cuts(string own, string? off)
    {
        static double Up5(double x) => Math.Max(10, Math.Ceiling(x / 5) * 5);
        double depth = Up5(Primary.Tf + Primary.R), length = Up5((Primary.B - Primary.Tw) / 2 + 10);
        PartSlot Cut(string where, string key) => new("cut:" + where, End, $"Notch at the {where} of {End}", own + key, own + "nl")
        {
            Required = false, Off = off, Without = new Dictionary<string, object> { [own + key] = 0.0, [own + "nl"] = 0.0 }, Start = new Dictionary<string, object> { [own + key] = depth, [own + "nl"] = length },
        };
        return new[] { Cut("top", "nt"), Cut("bottom", "nb") };
    }

    /// <summary>Which forces the connection is designed for.</summary>
    protected abstract string ForceNote { get; }

    /// <summary>The connection works as a hinge.</summary>
    protected virtual bool Pinned => true;

    /// <summary>The sizes decide if it is a hinge, so the design warns about the bar end in Robot.</summary>
    protected virtual bool FixityFollowsSizes => false;
    protected virtual string NotDesignedFor => "V sideways and M are not designed for.";

    /// <summary>The bar end in Robot and the connection must both be hinged or both be rigid.</summary>
    protected string? Fixity(bool pinned)
    {
        if (pinned)
            return Joint.Secondary.Released ? null
                : $"Robot models the end of beam {Joint.Secondary.Bar} as rigid. The forces include a moment of {M(Joint.Forces.Max(f => Math.Abs(f.My)))} kNm that this pinned connection does not carry. Release the bar end in Robot and calculate again"
                    + (Joint.OnColumn ? "." : ", or choose a moment connection.");
        var released = new[] { Joint.Secondary, Joint.Opposite }.Where(m => m is { Released: true }).Select(m => m!.Bar).ToList();
        return released.Count == 0 ? null
            : $"The end of beam {string.Join(" and ", released)} is released in Robot, so the moment from Robot is zero and this moment connection is not designed for one. Make the bar end rigid in Robot and calculate again, or choose a pinned connection.";
    }

    public override string Describe()
    {
        var most = Joint.Forces.OrderByDescending(f => Math.Abs(f.V)).First();
        return $"Beam {Joint.Secondary.Bar}, {MemberText.Of(Joint.Secondary.Section)}, ends against beam {Joint.Primary.Bar}, {MemberText.Of(Joint.Primary.Section)}."
            + Environment.NewLine + $"Largest shear: {K(Math.Abs(most.V))} kN ({most.CaseName}).";
    }
    public override string Bars => $"beam that ends here {Joint.Secondary.Bar}; beam that runs on {Joint.Primary.Bar}";
    public override IReadOnlyList<string> CaseNames => Joint.Forces.Select(f => f.CaseName).ToList();
    public override ForceTable Forces => new($"End forces of the beam that ends here. N positive in tension. {ForceNote} {NotDesignedFor}",
        new[] { "Combination", "V (kN)", "N (kN)", "V sideways (kN)", "M (kNm)" },
        Joint.Forces.Select(f => (IReadOnlyList<string>)new[] { f.CaseName, K(f.V), K(f.N), K(f.Vy), M(f.My) }).ToList());

    public override IReadOnlyList<string> Warnings
    {
        get
        {
            var list = Joint.Warnings.ToList();
            if (!FixityFollowsSizes && Fixity(Pinned) is { } fixity) list.Insert(0, fixity);
            if (Math.Abs(Joint.Primary.Dz) < 0.5 && Math.Abs(Primary.H - Secondary.H) > 0.5)
                list.Add("The beams have different depths. The design starts with their tops at one level; in Robot their centre lines are at one level. Set Level drop if needed.");
            return list;
        }
    }

    internal static string Beam(ISection s, SteelGrade steel) => $"{s.Name}, {steel}: h = {s.H:0.#}, b = {s.B:0.#}, tw = {s.Tw:0.#}, tf = {s.Tf:0.#}, r = {s.R:0.#} mm";
    internal static string Twist(int primary, double nmm) =>
        $"Not checked: beam {primary} is twisted by {Math.Abs(nmm) / 1e6:0.0} kNm, because the load comes from one side. A floor or another beam must hold it, or it must be strong enough itself.";
    internal static string Level(double drop) => drop > 0
        ? $"The top of the beam that ends here is taken {drop:0.#} mm below the top of the other beam. Check this against the drawings."
        : "The tops of both beams are taken at one level. Check this against the drawings.";
}
