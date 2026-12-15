using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RobotOM;

// Only classes marked ComVisible(true) below are exposed to Robot.
[assembly: ComVisible(false)]

namespace SteelConnections.RobotAddIn;

/// <summary>
/// Entry point Robot loads from the Add-ins menu. Register with:
///   regasm /codebase SteelConnections.RobotAddIn.dll   (64-bit regasm, as admin)
/// then Robot ▸ Add-ins ▸ Add-in Manager ▸ Add "SteelConnections.RobotAddIn".
/// Signatures checked against Interop.RobotOM from Robot 2027 (40.0.0.12707); loading in Robot not yet tested.
/// </summary>
[ComVisible(true)]
[Guid("4E7A3C21-9B5D-4F0E-A1C3-5D2B7E9F1A01")]
[ProgId("SteelConnections.RobotAddIn")]
// Gives the class a default interface in the type library, as in Autodesk's sample add-in.
[ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class ConnectionAddIn : IRobotAddIn
{
    private const int CmdDesignConnection = 1;
    private RobotApplication? _robot;

    public bool Connect(RobotApplication robot_app, int add_in_id, bool first_time)
    {
        _robot = robot_app;
        return true;
    }

    public bool Disconnect()
    {
        _robot = null;
        return true;
    }

    public int InstallCommands(RobotCmdList cmd_list)
    {
        cmd_list.New(CmdDesignConnection, "Steel connection design (EN 1993-1-8)...");
        return cmd_list.Count;
    }

    public void DoCommand(int cmd_id)
    {
        if (_robot is null) return;
        try
        {
            switch (cmd_id)
            {
                case CmdDesignConnection:
                    // Placeholder until step 2: show what the reader sees at the selected node.
                    var reader = new RobotModelReader(_robot);
                    MessageBox.Show(reader.DescribeSelectedNode(), "Steel connections");
                    break;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "Steel connections: error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Robot Object Model (API) version, not the program version: Robot 2027 is program 40, API 27.
    public double GetExpectedVersion() => 27.0;
}
