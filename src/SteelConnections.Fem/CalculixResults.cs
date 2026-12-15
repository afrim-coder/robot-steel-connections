using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SteelConnections.Fem;

/// <summary>Reads CalculiX ASCII .frd result blocks (last increment wins per block name).</summary>
public sealed class FrdResults
{
    public Dictionary<int, Vec3> Nodes { get; } = new();
    /// <summary>Block name (DISP, STRESS, TOSTRAIN, PE, ...) → node → components.</summary>
    public Dictionary<string, Dictionary<int, double[]>> Blocks { get; } = new();

    /// <summary>Displacements of every increment, by load factor (step time).</summary>
    public SortedDictionary<double, Dictionary<int, double[]>> Displacements { get; } = new();

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static FrdResults Parse(TextReader reader)
    {
        var r = new FrdResults();
        string? line;
        string? block = null;
        Dictionary<int, double[]>? current = null;
        bool inNodes = false;
        double time = 0;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.StartsWith("    2C")) { inNodes = true; continue; }
            if (line.StartsWith("  100C") && line.Length >= 24)
            {
                double.TryParse(line.Substring(12, 12), NumberStyles.Float, Inv, out time);
                continue;
            }
            if (line.StartsWith(" -4"))
            {
                block = line.Substring(3).Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0];
                current = new Dictionary<int, double[]>();
                continue;
            }
            if (line.StartsWith(" -3"))
            {
                if (block != null && current != null) r.Blocks[block] = current;
                if (block == "DISP" && current != null) r.Displacements[time] = current;
                block = null; current = null; inNodes = false;
                continue;
            }
            if (!line.StartsWith(" -1")) continue;
            if (!(inNodes && block == null) && current == null) continue; // element definitions etc.

            int id = int.Parse(line.Substring(3, 10).Trim(), Inv);
            var vals = new List<double>();
            for (int pos = 13; pos + 12 <= line.Length; pos += 12)
                vals.Add(double.Parse(line.Substring(pos, 12), NumberStyles.Float, Inv));
            if (inNodes && block == null) r.Nodes[id] = new Vec3(vals[0], vals[1], vals[2]);
            else if (current != null) current[id] = vals.ToArray();
        }
        return r;
    }

    public static double VonMises(double[] s)
    {
        double sx = s[0], sy = s[1], sz = s[2], txy = s[3], tyz = s[4], tzx = s[5];
        return Math.Sqrt(0.5 * ((sx - sy) * (sx - sy) + (sy - sz) * (sy - sz) + (sz - sx) * (sz - sx))
                         + 3 * (txy * txy + tyz * tyz + tzx * tzx));
    }
}

/// <summary>Reads the .dat tables written by *EL PRINT / *NODE PRINT (last time wins).</summary>
public sealed class DatResults
{
    /// <summary>Table title keyword (peeq, stresses, forces) and set → rows of numbers.</summary>
    public Dictionary<(string What, string Set), List<double[]>> Tables { get; } = new();

    /// <summary>The same tables for every increment, by load factor (step time).</summary>
    public SortedDictionary<double, Dictionary<(string What, string Set), List<double[]>>> ByTime { get; } = new();

    private static readonly Regex Header = new(@"^\s*(\w[\w ]*?)\s*\(.*\)\s*for set (\S+) and time\s+(\S+)", RegexOptions.IgnoreCase);

    public static DatResults Parse(TextReader reader)
    {
        var r = new DatResults();
        string? line;
        List<double[]>? current = null;
        while ((line = reader.ReadLine()) != null)
        {
            var h = Header.Match(line);
            if (h.Success)
            {
                var key = (h.Groups[1].Value.Trim().ToLowerInvariant(), h.Groups[2].Value.ToUpperInvariant());
                current = new List<double[]>();
                r.Tables[key] = current; // later times overwrite earlier ones
                if (double.TryParse(h.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double time))
                {
                    if (!r.ByTime.TryGetValue(time, out var tables)) r.ByTime[time] = tables = new();
                    tables[key] = current;
                }
                continue;
            }
            if (current == null || string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var nums = new double[parts.Length];
            bool ok = true;
            for (int i = 0; i < parts.Length; i++)
                ok &= double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out nums[i]);
            if (ok) current.Add(nums); else current = null;
        }
        return r;
    }

    public IReadOnlyList<double[]> Get(string what, string set) =>
        Tables.TryGetValue((what, set.ToUpperInvariant()), out var t) ? t : Array.Empty<double[]>();
}
