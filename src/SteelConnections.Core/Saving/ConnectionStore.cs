using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SteelConnections.Core.Saving;

/// <summary>
/// The saved connections of one Robot model, in "model name.connections.json" beside the model.
/// The model itself is never touched. The file before the last change is kept as .bak.
/// </summary>
public sealed class ConnectionStore
{
    /// <summary>Raise when an older plugin could not read the file correctly any more. 2: a connection is a list of parts.</summary>
    public const int Schema = 2;
    public const string Extension = ".connections.json";

    [DataContract]
    private sealed class Content
    {
        [DataMember(Name = "schema", Order = 0)] public int Schema { get; set; }
        [DataMember(Name = "model", Order = 1)] public string Model { get; set; } = "";
        [DataMember(Name = "connections", Order = 2)] public List<SavedConnection> Connections { get; set; } = new();
    }

    public string FilePath { get; }
    public ConnectionStore(string filePath) => FilePath = filePath;

    public static string BesideModel(string modelFile) => Path.ChangeExtension(modelFile, null) + Extension;

    public bool Exists => File.Exists(FilePath);

    /// <summary>All saved connections, by node. Throws InvalidDataException if the file cannot be used.</summary>
    public IReadOnlyList<SavedConnection> Load()
    {
        if (!Exists) return Array.Empty<SavedConnection>();
        Content? c;
        try
        {
            using var file = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            c = (Content?)Json().ReadObject(file);
        }
        catch (Exception ex) when (ex is SerializationException or System.Xml.XmlException or FormatException)
        {
            throw new InvalidDataException($"The file with the saved connections is damaged: {FilePath}. The version before it is in the same folder, with .bak behind the name.", ex);
        }
        if (c is null || c.Schema < 1) throw new InvalidDataException($"This is not a file with saved connections: {FilePath}.");
        if (c.Schema > Schema) throw new InvalidDataException($"The connections were saved with a newer version of the plugin. Update the plugin to use them: {FilePath}.");
        return (c.Connections ?? new()).OrderBy(x => x.Node).ToList();
    }

    /// <summary>
    /// Adds these connections or replaces those at the same nodes. One without parts is removed. Reads the file again first, so that
    /// what a colleague saved at other nodes in the meantime stays.
    /// </summary>
    public void Put(IReadOnlyCollection<SavedConnection> connections)
    {
        var all = Load().Where(o => connections.All(n => n.Node != o.Node)).Concat(connections.Where(n => !n.IsEmpty)).OrderBy(x => x.Node).ToList();
        var name = Path.GetFileName(FilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + ".tmp", backup = FilePath + ".bak";
        using (var file = File.Create(temp))
        using (var writer = JsonReaderWriterFactory.CreateJsonWriter(file, new UTF8Encoding(false), false, true, "  "))
            Json().WriteObject(writer, new Content { Schema = Schema, Model = name.Substring(0, name.Length - Extension.Length), Connections = all });
        try
        {
            if (Exists) File.Replace(temp, FilePath, backup); else File.Move(temp, FilePath);
        }
        catch (Exception ex) when ((ex is IOException or PlatformNotSupportedException) && File.Exists(temp))
        {
            // Some network drives cannot swap files
            if (Exists) File.Copy(FilePath, backup, true);
            File.Copy(temp, FilePath, true);
            File.Delete(temp);
        }
    }

    private static DataContractJsonSerializer Json() => new(typeof(Content), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
}
