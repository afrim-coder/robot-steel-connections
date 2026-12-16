using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace SteelConnections.RobotApp;

/// <summary>
/// Pictures and descriptions of the templates, read from the Advance Steel on this computer while the window is open.
/// They are Autodesk's: nothing of them is copied into this program. Without Advance Steel there are none.
/// </summary>
internal static class AdvanceSteelPreviews
{
    private sealed record Found(string Dll, Dictionary<string, (string Picture, string Text)> Items);
    private static readonly Lazy<Found?> Install = new(Find);

    public static bool Available => Install.Value != null;

    /// <summary>Advance Steel's own text about a template, or "".</summary>
    public static string TextOf(string id) => Install.Value is { } f && f.Items.TryGetValue(id, out var i) ? i.Text : "";

    public static Image? PictureOf(string id)
    {
        try
        {
            if (Install.Value is not { } f || !f.Items.TryGetValue(id, out var i) || i.Picture == "") return null;
            var dll = Assembly.ReflectionOnlyLoadFrom(f.Dll);   // for its pictures only, none of its code runs
            string? name = dll.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".Resources." + i.Picture, StringComparison.OrdinalIgnoreCase));
            using var stream = name is null ? null : dll.GetManifestResourceStream(name);
            if (stream is null) return null;
            using var picture = Image.FromStream(stream);
            return new Bitmap(picture);
        }
        catch (Exception) { return null; }   // the window shows the text instead
    }

    private static Found? Find()
    {
        try
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk");
            string programs = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Autodesk");
            if (!Directory.Exists(data)) return null;
            foreach (string product in Directory.GetDirectories(data, "Advance Steel *").OrderByDescending(d => d))
            {
                string dll = Path.Combine(programs, "AutoCAD " + Path.GetFileName(product).Split(' ').Last(), "ADVS", "ASConnectionsPreviews.dll");
                string? list = Directory.GetDirectories(product).OrderBy(d => Path.GetFileName(d) == "INT" ? 0 : 1).Select(d => Path.Combine(d, "Steel", "Support", "Toolbars", "ConnectionVaultData.xml")).FirstOrDefault(File.Exists);
                if (!File.Exists(dll) || list is null) continue;
                var items = new Dictionary<string, (string, string)>();
                foreach (var item in XDocument.Load(list).Descendants("PaletteItem"))
                {
                    string id = ((string?)item.Element("Command") ?? "").Trim().Split(' ').Last();
                    if (id != "" && !items.ContainsKey(id))
                        items[id] = (((string?)item.Element("PreviewImages")?.Element("string") ?? "").Trim(), ((string?)item.Element("PreviewText") ?? "").Trim());
                }
                return new Found(dll, items);
            }
        }
        catch (Exception) { }   // another version or a damaged install: then there are no pictures
        return null;
    }
}
