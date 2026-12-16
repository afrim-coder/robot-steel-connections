using System;
using System.Collections.Generic;
using System.Linq;
using SteelConnections.Core.Bolts;
using SteelConnections.Core.Codes;
using SteelConnections.Core.Drawing;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Materials;
using SteelConnections.Core.Parts;
using SteelConnections.Core.Reporting;

namespace SteelConnections.Core.Connections;

/// <summary>A kind of connection the program can design.</summary>
public interface IConnectionType
{
    /// <summary>Name for people, e.g. "Cap plate".</summary>
    string Name { get; }
    /// <summary>The connection at this joint, or null with the reason why this type does not fit.</summary>
    ConnectionCase? TryCreate(JointInfo joint, out string reason);
}

/// <summary>All types, in order of preference. The first that fits a joint is proposed.</summary>
public static class ConnectionTypes
{
    public static IReadOnlyList<IConnectionType> All { get; } = new IConnectionType[]
    {
        new CapPlate.CapPlateType(),
        new Corner.CornerType(0), new Corner.CornerType(1),
        new BasePlate.BasePlateType(),
        new FinPlate.FinPlateType(),
        new HeaderPlate.HeaderPlateType(),
        new FlangePlate.FlangePlateType(),
        new EndPlate.EndPlateType(),
        new Cleat.AngleCleatType(),
        new PlatformT.PlatformTType(),
    };
}

/// <summary>Plate, bolt and weld sizes of a connection. Make it a record, so two can be compared.</summary>
public interface IConnectionGeometry
{
    string Describe();
}

/// <summary>One input in the ribbon.</summary>
/// <param name="Key">Name under which the value comes back. Empty: only a text, no input.</param>
/// <param name="Value">A double, a bool, or a string that is one of Options.</param>
/// <param name="EnabledBy">Key of a bool field that switches this one on. With "!" in front it switches this one off.</param>
public sealed record InputField(string Group, string Key, string Label, object? Value, double Min = 0, double Max = 0, double Step = 1,
    IReadOnlyList<string>? Options = null, string? EnabledBy = null);

/// <summary>Design forces as text, for the report. The first column is the combination.</summary>
public sealed record ForceTable(string Note, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>One joint in the model seen as one connection type, with its members and forces.</summary>
public abstract class ConnectionCase
{
    public abstract IConnectionType Type { get; }
    /// <summary>Name in the list of connections and in the report.</summary>
    public virtual string Name => Type.Name;
    /// <summary>One line saying what is connected, e.g. "Cap plate under a continuous beam".</summary>
    public abstract string Title { get; }
    /// <summary>Members and the largest force, for the window.</summary>
    public abstract string Describe();
    /// <summary>Bar numbers by role, for the report.</summary>
    public abstract string Bars { get; }
    public abstract IReadOnlyList<string> CaseNames { get; }
    /// <summary>What looks wrong in the model at this joint.</summary>
    public virtual IReadOnlyList<string> Warnings => Array.Empty<string>();
    public abstract ForceTable Forces { get; }

    /// <summary>The lightest sizes that pass for the forces in the model.</summary>
    public abstract ConnectionDesign Design(NationalAnnex na);
    /// <summary>The same, for what the user chose in these sizes, such as a hinge or a moment connection.</summary>
    public virtual ConnectionDesign Design(NationalAnnex na, IConnectionGeometry like) => Design(na);
    /// <summary>
    /// Usual sizes to start modelling from. They follow the spacing rules only: the forces are not looked at,
    /// so they may well be too weak.
    /// </summary>
    public abstract IConnectionGeometry StartSizes(NationalAnnex na);
    public abstract ConnectionDesign Verify(IConnectionGeometry geometry, NationalAnnex na);

    /// <summary>Ribbon inputs for a geometry, and the geometry for the values of all those inputs.</summary>
    public abstract IReadOnlyList<InputField> Fields(IConnectionGeometry geometry);
    public abstract IConnectionGeometry Geometry(IReadOnlyDictionary<string, object> values);

    /// <summary>The parts this connection can have, each with its inputs.</summary>
    public IReadOnlyList<PartSlot> Slots => _slots ??= MakeSlots();
    private IReadOnlyList<PartSlot>? _slots;
    protected abstract IReadOnlyList<PartSlot> MakeSlots();

    /// <summary>The inputs of the usual sizes. Kept, because every step of the user needs them.</summary>
    internal IReadOnlyDictionary<string, object> Usual(NationalAnnex na)
    {
        if (_usual.Annex != na) _usual = (na, PartList.Inputs(this, StartSizes(na)));
        return _usual.Inputs!;
    }
    private (NationalAnnex? Annex, IReadOnlyDictionary<string, object>? Inputs) _usual;

    /// <summary>Changes inputs so that members without parts look as they are in the model. There says which parts are there.</summary>
    internal virtual void Bare(IDictionary<string, object> values, Func<string, bool> there) { }

    /// <summary>Parts that an earlier version saved, as this version knows them.</summary>
    internal virtual List<ConnectionPart> Upgrade(List<ConnectionPart> parts) => parts;

    protected static string K(double n) => (n / 1e3).ToString("0.0");
    protected static string M(double nmm) => (nmm / 1e6).ToString("0.0");
}

/// <summary>A checked connection: geometry, checks and drawings.</summary>
public abstract class ConnectionDesign
{
    public abstract ConnectionCase Case { get; }
    public abstract IConnectionGeometry Geometry { get; }
    public abstract NationalAnnex Annex { get; }

    /// <summary>Spacing and clearance rules.</summary>
    public abstract IReadOnlyList<CheckResult> Detailing { get; }
    /// <summary>Strength checks, each with its governing combination.</summary>
    public abstract IReadOnlyList<CheckResult> Governing { get; }
    /// <summary>True for a check of a member itself. It is reported, but does not fail the connection.</summary>
    public virtual bool IsMemberCheck(CheckResult c) => false;

    public bool Passes => Detailing.Concat(Governing.Where(c => !IsMemberCheck(c))).All(c => c.Passes);
    public CheckResult? Critical => Governing.Where(c => !IsMemberCheck(c)).OrderByDescending(c => c.Utilization).FirstOrDefault();

    /// <summary>A part that this joint needs but that is not designed. Empty if there is none. The design then never counts as passed.</summary>
    public virtual string Missing => "";
    /// <summary>A member itself is overloaded: what and by how much. Empty if not.</summary>
    public virtual string MemberWarning => "";
    public virtual IReadOnlyList<string> Warnings => Array.Empty<string>();
    /// <summary>The warnings that do not depend on results, shown before the calculation too.</summary>
    public virtual IReadOnlyList<string> EarlyWarnings => Warnings;
    /// <summary>Short list of what is not checked, shown with every result.</summary>
    public abstract string NotChecked { get; }
    /// <summary>Limits of this type's calculation, for the report. Limits of the whole program are added there.</summary>
    public abstract IReadOnlyList<string> Limitations { get; }
    /// <summary>Codes used, for the report.</summary>
    public abstract string Codes { get; }
    /// <summary>Members and parts for the report: name and dimensions.</summary>
    public abstract IReadOnlyList<(string Name, string Text)> Inputs { get; }

    /// <summary>More results in a few lines, such as the stiffness. Empty if there are none.</summary>
    public virtual string Info => "";
    /// <summary>Tables for the report, printed before the checks in detail.</summary>
    public virtual IReadOnlyList<(string Title, ForceTable Table)> Tables => Array.Empty<(string, ForceTable)>();

    /// <summary>Flat views, at most four.</summary>
    public abstract IReadOnlyList<View> Views();
    public abstract View View3D(double yaw = 35, double pitch = 18);
}

/// <summary>Makes the ribbon fields that several types use.</summary>
internal static class FieldOf
{
    private static readonly SteelGrade[] Grades = { SteelGrade.S235, SteelGrade.S275, SteelGrade.S355, SteelGrade.S420, SteelGrade.S460 };

    public static InputField Number(string group, string key, string label, double value, double min, double max, double step = 1, string? enabledBy = null) =>
        new(group, key, label, value, min, max, step, EnabledBy: enabledBy);
    public static InputField Check(string group, string key, string label, bool value) => new(group, key, label, value);
    public static InputField Text(string group, string text) => new(group, "", text, null);
    public static InputField Choice(string group, string key, string label, string value, IEnumerable<string> options) =>
        new(group, key, label, value, Options: options.ToList());
    public static InputField Bolt(string group, string key, string label, BoltSize value) => Choice(group, key, label, value.Name, BoltSize.All.Select(b => b.Name));
    public static InputField BoltClass(string group, string key, string label, BoltGrade value) => Choice(group, key, label, value.Name, new[] { "4.6", "5.6", "8.8", "10.9" });
    public static InputField Steel(string group, string key, string label, SteelGrade value) => Choice(group, key, label, value.Name, Grades.Select(g => g.Name));
    public static SteelGrade Steel(object value) => Grades.First(g => g.Name == (string)value);
}
