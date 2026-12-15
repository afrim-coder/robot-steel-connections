using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SteelConnections.Core.Saving;

namespace SteelConnections.RobotApp;

/// <summary>What the window needs from the model. Robot's own reader, or stored data in a test.</summary>
public interface IModelReader
{
    bool IsOpen { get; }
    string ModelFile { get; }
    IReadOnlyList<int> BarEnds();
    List<SavedBar> SavedBars(int node);
    NodeReport ReadSelectedNode(Func<int, SavedConnection?>? saved = null);
    NodeReport ReadNode(int node, Func<int, SavedConnection?>? saved = null);
}

/// <summary>The open Robot model together with the connections saved beside it. Reads Robot, writes only its own file.</summary>
public sealed class ConnectionModel
{
    private static string _lastFile = "";   // also after the window is closed, to follow a model that gets its first name

    private readonly IModelReader _reader;
    private readonly string _loadedFrom;
    public ConnectionModel(IModelReader reader, string loadedFrom = "") { _reader = reader; _loadedFrom = loadedFrom; }

    /// <summary>Why the saved connections cannot be used. Nothing is written then. Empty if all is well.</summary>
    public string Problem { get; private set; } = "";
    /// <summary>Said once, e.g. that the connections went along to a new file name.</summary>
    public string Notice { get; private set; } = "";

    public NodeReport ReadSelected() => Try(() => _reader.ReadSelectedNode(Saved), true);
    public NodeReport Read(int node, bool log = true) => Try(() => _reader.ReadNode(node, Saved), log);
    public IReadOnlyList<int> Nodes() => _reader.BarEnds();

    private NodeReport Try(Func<NodeReport> read, bool log)
    {
        NodeReport report;
        try { report = read(); }
        catch (Exception ex)
        {
            RunLog.Write(_loadedFrom, ex.ToString());
            return NodeReport.Problem("Reading the model failed: " + ex.Message + Environment.NewLine + "Details are in " + RunLog.FilePath);
        }
        if (log) RunLog.Write(_loadedFrom, report.ToText());
        return report;
    }

    /// <summary>The connections saved for the model that is open in Robot now.</summary>
    public IReadOnlyList<SavedConnection> AllSaved()
    {
        Problem = "";
        if (!_reader.IsOpen) return Array.Empty<SavedConnection>();
        try
        {
            string path = FileFor(_reader.ModelFile);
            Follow(path);
            return new ConnectionStore(path).Load();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Problem = ex.Message; return Array.Empty<SavedConnection>(); }
    }

    private SavedConnection? Saved(int node) => AllSaved().FirstOrDefault(s => s.Node == node);

    /// <summary>Saves the connections on screen of these nodes. All belong to the same model.</summary>
    public void Save(IReadOnlyCollection<(NodeReport Report, double Mesh)> nodes)
    {
        var now = DateTime.Now;
        string model = nodes.FirstOrDefault().Report?.ModelFile ?? "";   // another model may have been opened in Robot halfway
        var list = nodes.Where(n => n.Report.ModelFile == model).Select(n => (n.Report, Saved: n.Report.ToSave(n.Mesh, now))).Where(n => n.Saved != null).ToList();
        if (list.Count == 0) return;
        try
        {
            new ConnectionStore(FileFor(model)).Put(list.Select(n => n.Saved!).ToList());
            Problem = "";
            foreach (var (report, saved) in list) report.WasSaved(saved!);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Problem = ex.Message; RunLog.Append(ex.ToString()); }
    }

    /// <summary>Beside the model. A model without a file yet has a place of its own for as long as this Robot runs.</summary>
    internal static string FileFor(string modelFile)
    {
        if (IsFile(modelFile)) return ConnectionStore.BesideModel(modelFile);
        using var robot = Process.GetCurrentProcess();
        return Path.Combine(Path.GetDirectoryName(RunLog.FilePath)!, "unsaved", $"robot {robot.Id} {robot.StartTime:yyyyMMdd-HHmmss}" + ConnectionStore.Extension);
    }

    internal static bool IsFile(string modelFile)
    {
        try { return Path.IsPathRooted(modelFile) && File.Exists(modelFile); }
        catch (ArgumentException) { return false; }
    }

    /// <summary>
    /// After Save or Save As the model has a new file name. Its connections go along if every saved
    /// connection still finds the same bars; otherwise it is another model.
    /// </summary>
    private void Follow(string path)
    {
        string before = _lastFile;
        _lastFile = path;
        if (before == "" || before == path || !IsFile(_reader.ModelFile)) return;
        var (old, current) = (new ConnectionStore(before), new ConnectionStore(path));
        if (current.Exists || !old.Exists) return;
        var saved = old.Load();
        if (saved.Count == 0 || saved.Any(s => !_reader.SavedBars(s.Node).SequenceEqual(s.Bars))) return;
        current.Put(saved.ToList());
        Notice = $"The {saved.Count} saved connections were copied to the new file name of the model.";
    }
}
