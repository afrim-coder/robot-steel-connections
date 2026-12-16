using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace SteelConnections.Fem;

/// <summary>Runs ccx (CalculiX) on a deck in its own working folder.</summary>
public sealed class CalculixRunner
{
    public string CcxPath { get; }
    public int Threads { get; }
    public TimeSpan Timeout { get; }

    public CalculixRunner(string ccxPath, int threads = 4, TimeSpan? timeout = null)
    {
        CcxPath = ccxPath; Threads = threads; Timeout = timeout ?? TimeSpan.FromMinutes(10);
    }

    /// <summary>
    /// Where the plugin looks for CalculiX: the path in the STEELCONNECTIONS_CCX environment variable,
    /// otherwise ccx.exe in %LOCALAPPDATA%\SteelConnections\calculix.
    /// </summary>
    public static string DefaultPath => Environment.GetEnvironmentVariable("STEELCONNECTIONS_CCX") is { Length: > 0 } custom ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteelConnections", "calculix", "ccx.exe");

    public sealed record RunOutput(bool Success, string WorkDir, string Job, string Log, bool Stopped = false, bool TimedOut = false)
    {
        public string FrdPath => Path.Combine(WorkDir, Job + ".frd");
        public string DatPath => Path.Combine(WorkDir, Job + ".dat");
    }

    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(10);

    /// <param name="onStep">Called with the load factor after every finished step. Return false to stop.</param>
    public RunOutput Run(string deck, string workDir, string job = "capplate",
        Func<double, bool>? onStep = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(workDir);
        File.WriteAllText(Path.Combine(workDir, job + ".inp"), deck);
        var psi = new ProcessStartInfo(CcxPath, $"-i {job}")
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.EnvironmentVariables["OMP_NUM_THREADS"] = Threads.ToString();
        psi.EnvironmentVariables["CCX_NPROC_EQUATION_SOLVER"] = Threads.ToString();

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start CalculiX.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        var clock = Stopwatch.StartNew();
        TimeSpan used = TimeSpan.Zero, seen = TimeSpan.Zero;
        double last = -1;
        while (!p.WaitForExit(300))
        {
            // Time that the PC was asleep does not count
            var step = clock.Elapsed - seen;
            (used, seen) = (used + (step > LongestPause ? LongestPause : step), seen + step);
            double reached = LoadReached(Path.Combine(workDir, job + ".sta"));
            bool goOn = reached == last || onStep is null || onStep(reached);
            last = reached;
            if (!goOn)
            {
                try { p.Kill(); p.WaitForExit(); } catch (InvalidOperationException) { /* already gone */ }
                return new RunOutput(true, workDir, job, stdout.Result, Stopped: true);
            }
            if (!cancel.IsCancellationRequested && used < Timeout) continue;
            try { p.Kill(); p.WaitForExit(); } catch (InvalidOperationException) { /* already gone */ }
            cancel.ThrowIfCancellationRequested();
            return new RunOutput(false, workDir, job, "CalculiX timed out.\n" + stdout.Result, TimedOut: true);
        }
        p.WaitForExit();
        string log = stdout.Result + stderr.Result;
        File.WriteAllText(Path.Combine(workDir, job + ".log"), log);
        bool ok = p.ExitCode == 0 && File.Exists(Path.Combine(workDir, job + ".frd"))
                  && !log.Split('\n').Any(l => l.Contains("*ERROR"));
        return new RunOutput(ok, workDir, job, log);
    }

    /// <summary>Every try in the status file: increment, rounds, load factor reached, and whether it found balance.</summary>
    internal static IReadOnlyList<(int Increment, int Iterations, double Time, bool Solved)> Tries(string staFile)
    {
        var tries = new List<(int, int, double, bool)>();
        if (!File.Exists(staFile)) return tries;
        foreach (string line in File.ReadAllLines(staFile))
        {
            var p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 7 && int.TryParse(p[1], out int increment) && int.TryParse(p[3], out int rounds)
                && double.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double time))
                tries.Add((increment, rounds, time, !p[2].EndsWith("U")));
        }
        return tries;
    }

    /// <summary>Rounds and failed tries between two listed loads. CalculiX may take smaller steps on the way: they count for the load they lead to.</summary>
    internal static (int Rounds, int Failed) Between(IEnumerable<(int Increment, int Iterations, double Time, bool Solved)> tries, double before, double at)
    {
        // A failed try is written with the load it started from.
        var solved = tries.Where(t => t.Solved && t.Time > before + 1e-4 && t.Time < at + 1e-4);
        var failed = tries.Where(t => !t.Solved && t.Time > before - 1e-4 && t.Time < at - 1e-4);
        return (solved.Sum(t => t.Iterations), failed.Count());
    }

    /// <summary>Load factor of the last finished increment, from the status file CalculiX keeps while running.</summary>
    private static double LoadReached(string staFile)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(staFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            double reached = 0;
            while (reader.ReadLine() is { } line)
            {
                var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 7 && double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) reached = time;
            }
            return reached;
        }
        catch (IOException) { return 0; }
    }
}
