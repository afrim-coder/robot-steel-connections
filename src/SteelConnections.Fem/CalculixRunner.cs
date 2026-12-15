using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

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

    public sealed record RunOutput(bool Success, string WorkDir, string Job, string Log)
    {
        public string FrdPath => Path.Combine(WorkDir, Job + ".frd");
        public string DatPath => Path.Combine(WorkDir, Job + ".dat");
    }

    public RunOutput Run(string deck, string workDir, string job = "capplate")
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
        if (!p.WaitForExit((int)Timeout.TotalMilliseconds))
        {
            try { p.Kill(); } catch { /* already gone */ }
            return new RunOutput(false, workDir, job, "CalculiX timed out.\n" + stdout.Result);
        }
        string log = stdout.Result + stderr.Result;
        File.WriteAllText(Path.Combine(workDir, job + ".log"), log);
        bool ok = p.ExitCode == 0 && File.Exists(Path.Combine(workDir, job + ".frd"))
                  && !log.Split('\n').Any(l => l.Contains("*ERROR"));
        return new RunOutput(ok, workDir, job, log);
    }
}
