using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace SteelConnections.RobotAddIn;

/// <summary>
/// Loads SteelConnections.RobotApp and calls it. The files are read into memory, so they are never
/// locked, and are loaded again when they change. An update therefore works without restarting Robot.
///
/// Files come from the "app" folder next to this DLL. Only if an administrator has put the file
/// "allow-user-updates.txt" next to this DLL is the user's own folder
/// %LOCALAPPDATA%\SteelConnections\current used instead, when it contains the app.
/// </summary>
public sealed class AppLoader
{
    public const string OptInFile = "allow-user-updates.txt";
    private const string AppDll = "SteelConnections.RobotApp.dll";
    private const string EntryType = "SteelConnections.RobotApp.AppEntry";

    private sealed class Generation
    {
        public string Stamp = "";
        public readonly Dictionary<string, Assembly> ByName = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly string _installDir;
    private readonly string _userDir;
    private readonly List<Generation> _generations = new();

    public AppLoader(string installDir, string userDir)
    {
        _installDir = installDir;
        _userDir = userDir;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
    }

    /// <summary>Folder the app is loaded from right now.</summary>
    public string AppFolder()
    {
        bool userAllowed = File.Exists(Path.Combine(_installDir, OptInFile));
        if (userAllowed && File.Exists(Path.Combine(_userDir, AppDll))) return _userDir;
        return Path.Combine(_installDir, "app");
    }

    public void Run(object robot, int commandId)
    {
        string folder = AppFolder();
        Assembly app = Load(folder).ByName[Path.GetFileNameWithoutExtension(AppDll)];
        MethodInfo run = app.GetType(EntryType, throwOnError: true)!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingMethodException(EntryType, "Run");
        try { run.Invoke(null, new object[] { robot, commandId, folder }); }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    private Generation Load(string folder)
    {
        if (!File.Exists(Path.Combine(folder, AppDll)))
            throw new FileNotFoundException($"The add-in is not installed completely: {AppDll} is missing in {folder}.");

        var files = Directory.GetFiles(folder, "*.dll").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        string stamp = string.Join("|", files.Select(f => $"{f};{new FileInfo(f).Length};{File.GetLastWriteTimeUtc(f).Ticks}"));
        var latest = _generations.LastOrDefault();
        if (latest?.Stamp == stamp) return latest;

        var gen = new Generation { Stamp = stamp };
        foreach (string f in files)
        {
            string pdb = Path.ChangeExtension(f, ".pdb");
            Assembly a = File.Exists(pdb)
                ? Assembly.Load(File.ReadAllBytes(f), File.ReadAllBytes(pdb))
                : Assembly.Load(File.ReadAllBytes(f));
            string name = a.GetName().Name;
            // .NET would keep using the earlier copy of a referenced library with the same full name.
            // Never run new code against an old library: ask for a restart instead.
            if (!string.Equals(Path.GetFileName(f), AppDll, StringComparison.OrdinalIgnoreCase)
                && _generations.Any(g => g.ByName.TryGetValue(name, out var old) && old.FullName == a.FullName
                                         && old.ManifestModule.ModuleVersionId != a.ManifestModule.ModuleVersionId))
                throw new InvalidOperationException($"{Path.GetFileName(f)} was updated. Save your model and restart Robot to use the new version.");
            gen.ByName[name] = a;
        }
        _generations.Add(gen);   // only once everything has loaded
        return gen;
    }

    // Assemblies loaded from memory have no folder, so .NET asks here for the ones they reference.
    // Answer only for our own assemblies, from the same generation as the one asking.
    private Assembly? Resolve(object sender, ResolveEventArgs e)
    {
        if (e.RequestingAssembly is null) return null;
        var gen = _generations.FirstOrDefault(g => g.ByName.ContainsValue(e.RequestingAssembly));
        return gen != null && gen.ByName.TryGetValue(new AssemblyName(e.Name).Name, out var a) ? a : null;
    }
}
