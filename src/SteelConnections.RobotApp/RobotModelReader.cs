using System;
using System.Collections.Generic;
using System.Linq;
using RobotOM;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;
using SteelConnections.Core.Saving;
using SteelConnections.Fem;

namespace SteelConnections.RobotApp;

/// <summary>Reads the bars meeting at a node and their end forces for every ULS combination.</summary>
public sealed class RobotModelReader : IModelReader
{
    private readonly RobotApplication _robot;
    public RobotModelReader(RobotApplication robot) => _robot = robot;

    private IRobotStructure Structure => _robot.Project.Structure;

    /// <param name="NodeIsStart">The part of the bar at this node goes from here towards the bar's end.</param>
    /// <param name="At">Place of the node along the bar, 0 to 1.</param>
    public sealed record ConnectedBar(int BarNumber, string Section, string Material, bool NodeIsStart, double At)
    {
        public bool Passes => At > 0 && At < 1;
    }

    /// <summary>Bars that end at the node, and both parts of every bar that runs past it.</summary>
    public IReadOnlyList<ConnectedBar> BarsAtNode(int node)
    {
        var here = Place(node);
        var list = new List<ConnectedBar>();
        var bars = Structure.Bars.GetAll();
        for (int i = 1; i <= bars.Count; i++)
        {
            var bar = (IRobotBar)bars.Get(i);
            double? at = bar.StartNode == node ? 0 : bar.EndNode == node ? 1 : PlaceOnBar(here, Place(bar.StartNode), Place(bar.EndNode));
            if (at is null) continue;
            // HasLabel is a COM VARIANT_BOOL passed as int: any non-zero value (normally -1) means true.
            string section = bar.HasLabel(IRobotLabelType.I_LT_BAR_SECTION) != 0
                ? bar.GetLabelName(IRobotLabelType.I_LT_BAR_SECTION) : "";
            string material = bar.HasLabel(IRobotLabelType.I_LT_MATERIAL) != 0
                ? bar.GetLabelName(IRobotLabelType.I_LT_MATERIAL) : "";
            if (at < 1) list.Add(new ConnectedBar(bar.Number, section, material, true, at.Value));
            if (at > 0) list.Add(new ConnectedBar(bar.Number, section, material, false, at.Value));
        }
        return list;
    }

    private Vec3 Place(int node)
    {
        var n = (IRobotNode)Structure.Nodes.Get(node);
        return new Vec3(n.X, n.Y, n.Z);
    }

    /// <summary>Where point p lies between a and b (0 to 1), or null if it is more than 1 mm off the line. Metres.</summary>
    private static double? PlaceOnBar(Vec3 p, Vec3 a, Vec3 b)
    {
        Vec3 along = b - a, to = p - a;
        double length = along.Length, d = to.Dot(along) / length;
        return d > 1e-3 && d < length - 1e-3 && to.Cross(along).Length / length < 1e-3 ? d / length : null;
    }

    /// <summary>Just beside the node on this part: forces jump where another bar is connected.</summary>
    private static double Beside(double at, bool nodeIsStart) => at > 0 && at < 1 ? at + (nodeIsStart ? 1e-5 : -1e-5) : at;

    /// <summary>
    /// Combinations to check. Manual combinations (I_CT_COMBINATION) for now.
    /// TODO: code combinations (I_CT_CODE_COMBINATION) are read per component; add in step 1b.
    /// </summary>
    public IReadOnlyList<(int Number, string Name)> UlsCombinations()
    {
        var result = new List<(int, string)>();
        var cases = Structure.Cases.GetAll();
        for (int i = 1; i <= cases.Count; i++)
        {
            var c = (IRobotCase)cases.Get(i);
            if (c.Type == IRobotCaseType.I_CT_COMBINATION)
            {
                var combo = (IRobotCaseCombination)c;
                if (combo.CombinationType == IRobotCombinationType.I_CBT_ULS)
                    result.Add((c.Number, c.Name));
            }
        }
        return result;
    }

    /// <summary>End forces of a bar at the connected end. Robot API returns N and N·m.</summary>
    public IEnumerable<ForceSet> EndForces(ConnectedBar bar)
    {
        double pos = Beside(bar.At, bar.NodeIsStart);
        var forces = Structure.Results.Bars.Forces;
        foreach (var (num, name) in UlsCombinations())
        {
            var d = forces.Value(bar.BarNumber, num, pos);
            // Robot reports FX positive in compression; ForceSet.N is positive in tension.
            yield return new ForceSet($"{num}: {name}", -d.FX, d.FY, d.FZ, d.MX * 1e3, d.MY * 1e3, d.MZ * 1e3);
        }
    }

    public bool IsOpen => _robot.Project.IsActive != 0;
    /// <summary>Full path of the model. Not a real file if the model was never saved.</summary>
    public string ModelFile => _robot.Project.FileName ?? "";

    /// <summary>Every node where a bar starts or ends.</summary>
    public IReadOnlyList<int> BarEnds()
    {
        var bars = Structure.Bars.GetAll();
        return Enumerable.Range(1, bars.Count).Select(i => (IRobotBar)bars.Get(i)).SelectMany(b => new[] { b.StartNode, b.EndNode }).Distinct().OrderBy(n => n).ToList();
    }

    /// <summary>The bars at a node in the form in which they are saved. Empty if the node is gone.</summary>
    public List<SavedBar> SavedBars(int node) => Structure.Nodes.Exist(node) == 0 ? new()
        : BarsAtNode(node).Select(b => new SavedBar(b.BarNumber, b.Section, b.Material)).Distinct().OrderBy(b => b.Bar).ToList();

    /// <summary>Reads the node selected in Robot. Changes nothing in the model.</summary>
    /// <param name="saved">Gives the connection saved at a node, or null.</param>
    public NodeReport ReadSelectedNode(Func<int, SavedConnection?>? saved = null)
    {
        if (_robot.Project.IsActive == 0) return NodeReport.Problem("Open a project in Robot first.");
        var selection = Structure.Selections.Get(IRobotObjectType.I_OT_NODE);
        if (selection.Count != 1)
            return NodeReport.Problem(selection.Count == 0
                ? "Select one node in Robot, then click \"Read node\"."
                : $"{selection.Count} nodes are selected. Select only one.");
        return ReadNode(selection.Get(1), saved);
    }

    /// <summary>Reads one node, whatever is selected. Changes nothing in the model.</summary>
    public NodeReport ReadNode(int node, Func<int, SavedConnection?>? saved = null)
    {
        if (Structure.Nodes.Exist(node) == 0) return new NodeReport(node, new NodeReport.Row[0], new[] { "This node is not in the model any more." });
        var warnings = new List<string>();
        var status = Structure.Results.Status;
        if (status == IRobotResultStatusType.I_RST_NONE)
            return new NodeReport(node, new NodeReport.Row[0], new[] { "The model has no results. Run the calculation first." });
        if (status == IRobotResultStatusType.I_RST_OUT_OF_DATE)
            warnings.Add("The results are out of date. Recalculate before using these forces.");
        if (UlsCombinations().Count == 0)
            warnings.Add("No ULS combinations found. Create EN 1990 combinations first.");

        var rows = new List<NodeReport.Row>();
        var members = new List<JointMember>();
        foreach (var b in BarsAtNode(node))
        {
            var forces = EndForces(b).ToList();
            foreach (var f in forces)
                rows.Add(new NodeReport.Row(b.BarNumber, b.Passes ? b.NodeIsStart ? "passes, after" : "passes, before" : b.NodeIsStart ? "start" : "end", b.Section, b.Material, f));
            members.Add(Member(node, b, forces));
        }
        var support = (IRobotNode)Structure.Nodes.Get(node);
        string? supportName = support.HasLabel(IRobotLabelType.I_LT_SUPPORT) != 0 ? support.GetLabelName(IRobotLabelType.I_LT_SUPPORT) : null;
        return new NodeReport(node, rows, warnings, new JointInfo(node, members, supportName), saved?.Invoke(node))
        {
            ReadCuts = FemLoads,
            BarLengths = j => (Math.Min(Length(j.BeamA), j.BeamB is null ? double.MaxValue : Length(j.BeamB)), Length(j.Column)),
            ProjectName = _robot.Project.Name, ModelFile = _robot.Project.FileName, RobotVersion = _robot.ProgramVersion,
        };
    }

    /// <summary>Length of this part of the bar, mm.</summary>
    private double Length(JointMember m) => ((IRobotBar)Structure.Bars.Get(m.Bar)).Length * 1e3 * (m.NodeIsStart ? 1 - m.At : m.At);

    /// <summary>Loads on the FEM model: bar forces at the node and at the cuts. Distances in mm.</summary>
    private CapPlateFemLoads FemLoads(BeamOverColumn joint, string caseName, double beam, double column)
    {
        int number = UlsCombinations().First(c => $"{c.Number}: {c.Name}" == caseName).Number;
        return CapPlateFemLoads.From(caseName, Cut(joint.BeamA, number, beam), joint.BeamB is null ? null : Cut(joint.BeamB, number, beam), Cut(joint.Column, number, column));
    }

    private BarCut Cut(JointMember m, int caseNumber, double distance)
    {
        var bar = (IRobotBar)Structure.Bars.Get(m.Bar);
        double part = distance / (bar.Length * 1e3);
        double[] At(double pos)
        {
            var d = Structure.Results.Bars.Forces.Value(m.Bar, caseNumber, pos);
            return new[] { d.FX, d.FY, d.FZ, d.MX * 1e3, d.MY * 1e3, d.MZ * 1e3 };
        }
        bar.GetLocalMtx(out double m00, out double m01, out double m02, out double m10, out double m11, out double m12,
            out double m20, out double m21, out double m22);
        int toEnd = m.NodeIsStart ? 1 : -1;
        bool Near(double a, double b, double c) => Math.Abs(a - toEnd * m.Dx) + Math.Abs(b - toEnd * m.Dy) + Math.Abs(c - toEnd * m.Dz) < 0.01;
        var (x, y, z) = Near(m00, m01, m02) ? (new Vec3(m00, m01, m02), new Vec3(m10, m11, m12), new Vec3(m20, m21, m22))
            : Near(m00, m10, m20) ? (new Vec3(m00, m10, m20), new Vec3(m01, m11, m21), new Vec3(m02, m12, m22))
            : throw new InvalidOperationException($"The local axes of bar {m.Bar} could not be read.");
        return new BarCut(m.NodeIsStart, x, y, z, At(Beside(m.At, m.NodeIsStart)), At(m.NodeIsStart ? m.At + part : m.At - part));
    }

    private JointMember Member(int node, ConnectedBar b, IReadOnlyList<ForceSet> forces)
    {
        var bar = (IRobotBar)Structure.Bars.Get(b.BarNumber);
        var here = (IRobotNode)Structure.Nodes.Get(node);
        var there = (IRobotNode)Structure.Nodes.Get(b.NodeIsStart ? bar.EndNode : bar.StartNode);
        double dx = there.X - here.X, dy = there.Y - here.Y, dz = there.Z - here.Z;
        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        dx /= len; dy /= len; dz /= len;
        int toEnd = b.NodeIsStart ? 1 : -1;
        var (zx, zy) = LocalZ(bar, dx * toEnd, dy * toEnd, dz * toEnd);
        return new JointMember(b.BarNumber, b.NodeIsStart, dx, dy, dz, Size(bar, b.Section), b.Material, forces, zx, zy, b.At, Released(bar, b), bar.Length * 1e3, Spring(bar, b));
    }

    /// <summary>The bar end at the node is released for bending about its local y axis.</summary>
    private static bool Released(IRobotBar bar, ConnectedBar b)
    {
        if (b.Passes || bar.HasLabel(IRobotLabelType.I_LT_BAR_RELEASE) == 0) return false;
        return bar.GetLabel(IRobotLabelType.I_LT_BAR_RELEASE).Data is IRobotBarReleaseData data
            && (b.NodeIsStart ? data.StartNode : data.EndNode).RY == IRobotBarEndReleaseValue.I_BERV_STD;
    }

    /// <summary>Stiffness of an elastic bar end for bending about its local y axis, N·mm/rad. Null: not elastic. NaN: in a way that is not read.</summary>
    private static double? Spring(IRobotBar bar, ConnectedBar b)
    {
        if (b.Passes || bar.HasLabel(IRobotLabelType.I_LT_BAR_RELEASE) == 0) return null;
        if (bar.GetLabel(IRobotLabelType.I_LT_BAR_RELEASE).Data is not IRobotBarReleaseData data) return null;
        var end = b.NodeIsStart ? data.StartNode : data.EndNode;
        return end.RY switch
        {
            IRobotBarEndReleaseValue.I_BERV_NONE or IRobotBarEndReleaseValue.I_BERV_FIXED or IRobotBarEndReleaseValue.I_BERV_STD => null,
            IRobotBarEndReleaseValue.I_BERV_ELASTIC => end.HY * 1e3,   // Robot: N·m/rad
            _ => double.NaN,
        };
    }

    /// <summary>
    /// Horizontal part of the bar's local z axis. Local x must match the bar direction (start to end),
    /// which tells whether Robot's matrix holds the axes in its rows or its columns.
    /// Returns (0, 0) if neither fits; the design then refuses the joint instead of guessing.
    /// </summary>
    private static (double, double) LocalZ(IRobotBar bar, double x, double y, double z)
    {
        bar.GetLocalMtx(out double m00, out double m01, out double m02, out double m10, out double m11, out double m12,
            out double m20, out double m21, out double m22);
        bool Near(double a, double b, double c) => Math.Abs(a - x) + Math.Abs(b - y) + Math.Abs(c - z) < 0.01;
        if (Near(m00, m01, m02)) return (m20, m21);
        if (Near(m00, m10, m20)) return (m02, m12);
        return (0, 0);
    }

    /// <summary>Section dimensions in mm. Robot stores them in metres.</summary>
    private static SectionSize Size(IRobotBar bar, string name)
    {
        var none = new SectionSize(name, SectionShape.Other, 0, 0, 0, 0, 0);
        if (bar.HasLabel(IRobotLabelType.I_LT_BAR_SECTION) == 0) return none;
        if (bar.GetLabel(IRobotLabelType.I_LT_BAR_SECTION).Data is not IRobotBarSectionData data) return none;
        double Mm(IRobotBarSectionDataValue v) => Math.Round(data.GetValue(v) * 1e3, 3);
        double h = Mm(IRobotBarSectionDataValue.I_BSDV_D), b = Mm(IRobotBarSectionDataValue.I_BSDV_BF),
            tw = Mm(IRobotBarSectionDataValue.I_BSDV_TW), tf = Mm(IRobotBarSectionDataValue.I_BSDV_TF),
            r = Mm(IRobotBarSectionDataValue.I_BSDV_RA);
        // Compare values, not names: Robot gives some shapes two names (BOX and USER_BOX are both 91).
        var kind = data.ShapeType switch
        {
            IRobotBarSectionShapeType.I_BSST_HEA or IRobotBarSectionShapeType.I_BSST_HEAA or IRobotBarSectionShapeType.I_BSST_HEB
                or IRobotBarSectionShapeType.I_BSST_HEC or IRobotBarSectionShapeType.I_BSST_HEM or IRobotBarSectionShapeType.I_BSST_HER
                or IRobotBarSectionShapeType.I_BSST_IPE or IRobotBarSectionShapeType.I_BSST_IPEA or IRobotBarSectionShapeType.I_BSST_IPEO
                or IRobotBarSectionShapeType.I_BSST_IPER or IRobotBarSectionShapeType.I_BSST_IPEV => SectionShape.ISection,
            IRobotBarSectionShapeType.I_BSST_BOX or IRobotBarSectionShapeType.I_BSST_TCAR or IRobotBarSectionShapeType.I_BSST_TREC => SectionShape.Box,
            _ => SectionShape.Other,
        };
        if (h <= 0 || b <= 0 || tw <= 0 || tf <= 0) kind = SectionShape.Other;
        return new SectionSize(name, kind, h, b, tw, tf, r);
    }
}
