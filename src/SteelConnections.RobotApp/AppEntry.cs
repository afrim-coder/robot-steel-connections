using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using RobotOM;

namespace SteelConnections.RobotApp;

/// <summary>Called by the shim (by name, through reflection) for every menu command.</summary>
public static class AppEntry
{
    private const int CmdDesignConnection = 1;

    public static void Run(object robot, int commandId, string loadedFrom)
    {
        if (commandId != CmdDesignConnection) return;
        var app = (RobotApplication)robot;

        // Reuse one window. Compare by name: after an update the old window is a different .NET type.
        foreach (var old in Application.OpenForms.Cast<Form>().Where(f => f.Name == NodeForcesForm.FormName).ToList())
            old.Close();

        var form = new NodeForcesForm(() => ReadAndLog(app, loadedFrom));
        form.Show(new RobotWindowHandle());
    }

    private static NodeReport ReadAndLog(RobotApplication app, string loadedFrom)
    {
        NodeReport report;
        try { report = new RobotModelReader(app).ReadSelectedNode(); }
        catch (Exception ex)
        {
            RunLog.Write(loadedFrom, ex.ToString());
            return NodeReport.Problem("Reading the model failed: " + ex.Message + Environment.NewLine + "Details are in " + RunLog.FilePath);
        }
        RunLog.Write(loadedFrom, report.ToText());
        return report;
    }

    /// <summary>Keeps the window in front of Robot's main window.</summary>
    private sealed class RobotWindowHandle : IWin32Window
    {
        public IntPtr Handle { get; } = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
    }
}

/// <summary>Text log of the last run, for support: %LOCALAPPDATA%\SteelConnections\last-run.log.</summary>
internal static class RunLog
{
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteelConnections", "last-run.log");

    public static void Append(string text)
    {
        try { File.AppendAllText(FilePath, Environment.NewLine + $"{DateTime.Now:HH:mm:ss} {text}" + Environment.NewLine); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Write(string loadedFrom, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}Loaded from: {loadedFrom}{Environment.NewLine}{Environment.NewLine}{text}");
        }
        catch (IOException) { /* the log must never stop the command */ }
        catch (UnauthorizedAccessException) { }
    }
}
