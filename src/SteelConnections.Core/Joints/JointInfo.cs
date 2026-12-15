using System.Collections.Generic;

namespace SteelConnections.Core.Joints;

/// <summary>Everything read from the model at one node.</summary>
/// <param name="Support">Name of the support label at the node, or null.</param>
public sealed record JointInfo(int Node, IReadOnlyList<JointMember> Members, string? Support = null);

public static class MemberText
{
    /// <summary>Section name with its dimensions.</summary>
    public static string Of(SectionSize s) => s.Shape == SectionShape.Box
        ? $"{s.Name} ({s.H:0.#} × {s.B:0.#} mm, t {s.Tw:0.#} mm)"
        : $"{s.Name} (h {s.H:0.#}, b {s.B:0.#}, tw {s.Tw:0.#}, tf {s.Tf:0.#}, r {s.R:0.#} mm)";
}
