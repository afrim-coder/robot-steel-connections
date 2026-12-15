using System;
using System.Collections.Generic;
using System.Linq;
using RobotOM;
using SteelConnections.Core.Joints;
using SteelConnections.Core.Loads;

namespace SteelConnections.RobotApp;

/// <summary>Reads the bars meeting at a node and their end forces for every ULS combination.</summary>
public sealed class RobotModelReader
{
    private readonly RobotApplication _robot;
    public RobotModelReader(RobotApplication robot) => _robot = robot;

    private IRobotStructure Structure => _robot.Project.Structure;

    public sealed record ConnectedBar(int BarNumber, string Section, string Material, bool NodeIsStart);

    public IReadOnlyList<ConnectedBar> BarsAtNode(int node)
    {
        var list = new List<ConnectedBar>();
        var bars = Structure.Bars.GetAll();
        for (int i = 1; i <= bars.Count; i++)
        {
            var bar = (IRobotBar)bars.Get(i);
            if (bar.StartNode != node && bar.EndNode != node) continue;
            // HasLabel is a COM VARIANT_BOOL passed as int: any non-zero value (normally -1) means true.
            string section = bar.HasLabel(IRobotLabelType.I_LT_BAR_SECTION) != 0
                ? bar.GetLabelName(IRobotLabelType.I_LT_BAR_SECTION) : "";
            string material = bar.HasLabel(IRobotLabelType.I_LT_MATERIAL) != 0
                ? bar.GetLabelName(IRobotLabelType.I_LT_MATERIAL) : "";
            list.Add(new ConnectedBar(bar.Number, section, material, bar.StartNode == node));
        }
        return list;
    }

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
        double pos = bar.NodeIsStart ? 0.0 : 1.0;
        var forces = Structure.Results.Bars.Forces;
        foreach (var (num, name) in UlsCombinations())
        {
            var d = forces.Value(bar.BarNumber, num, pos);
            // Robot reports FX positive in compression; ForceSet.N is positive in tension.
            yield return new ForceSet($"{num}: {name}", -d.FX, d.FY, d.FZ, d.MX * 1e3, d.MY * 1e3, d.MZ * 1e3);
        }
    }

    /// <summary>Reads the node selected in Robot. Changes nothing in the model.</summary>
    public NodeReport ReadSelectedNode()
    {
        if (_robot.Project.IsActive == 0) return NodeReport.Problem("Open a project in Robot first.");
        var selection = Structure.Selections.Get(IRobotObjectType.I_OT_NODE);
        if (selection.Count != 1)
            return NodeReport.Problem(selection.Count == 0
                ? "Select one node in Robot, then click \"Read selected node\"."
                : $"{selection.Count} nodes are selected. Select only one.");
        int node = selection.Get(1);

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
                rows.Add(new NodeReport.Row(b.BarNumber, b.NodeIsStart ? "start" : "end", b.Section, b.Material, f));
            members.Add(Member(node, b, forces));
        }
        var joint = BeamOverColumn.TryCreate(members, out string reason);
        if (joint != null) warnings.AddRange(joint.Warnings);
        return new NodeReport(node, rows, warnings, joint, reason);
    }

    private JointMember Member(int node, ConnectedBar b, IReadOnlyList<ForceSet> forces)
    {
        var bar = (IRobotBar)Structure.Bars.Get(b.BarNumber);
        var here = (IRobotNode)Structure.Nodes.Get(node);
        var there = (IRobotNode)Structure.Nodes.Get(b.NodeIsStart ? bar.EndNode : bar.StartNode);
        double dx = there.X - here.X, dy = there.Y - here.Y, dz = there.Z - here.Z;
        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        return new JointMember(b.BarNumber, b.NodeIsStart, dx / len, dy / len, dz / len, Size(bar, b.Section), b.Material, forces);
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
        // Robot has many shape codes per family (IPE, HEA, HEB, ...), so match on the code's name.
        string shape = data.ShapeType.ToString().Replace("I_BSST_", "");
        var kind = shape.StartsWith("HE") || shape.StartsWith("IPE") ? SectionShape.ISection
            : shape == "BOX" || shape == "TCAR" || shape == "TREC" ? SectionShape.Box
            : SectionShape.Other;
        return new SectionSize(name, kind, h, b, tw, tf, r);
    }
}
