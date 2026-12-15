using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RobotOM;

// Only classes marked ComVisible(true) below are exposed to Robot.
[assembly: ComVisible(false)]

namespace SteelConnections.RobotAddIn;

/// <summary>
/// Entry point Robot loads from the Add-Ins menu. Installed with deploy/install-admin.cmd.
/// Contains no design code: commands go to SteelConnections.RobotApp through <see cref="AppLoader"/>.
/// The GUID, ProgId and command id are registered on users' PCs and must not change.
/// </summary>
[ComVisible(true)]
[Guid("4E7A3C21-9B5D-4F0E-A1C3-5D2B7E9F1A01")]
[ProgId("SteelConnections.RobotAddIn")]
// Gives the class a default interface in the type library, as in Autodesk's sample add-in.
[ClassInterface(ClassInterfaceType.AutoDispatch)]
public sealed class ConnectionAddIn : IRobotAddIn
{
    private const int CmdDesignConnection = 1;

    // One loader per Robot session, even if Robot creates the add-in more than once.
    private static readonly Lazy<AppLoader> Loader = new(() => new AppLoader(
        Path.GetDirectoryName(typeof(ConnectionAddIn).Assembly.Location)!,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteelConnections", "current")));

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
        try { Loader.Value.Run(_robot, cmd_id); }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "Steel connections: error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Robot Object Model (API) version, not the program version: Robot 2027 is program 40, API 27.
    public double GetExpectedVersion() => 27.0;
}
