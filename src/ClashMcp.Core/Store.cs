using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClashMcp.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static readonly JsonSerializerOptions Indented = new(Options) { WriteIndented = true };
}

/// <summary>Reads and writes the register file of a model.</summary>
public static class JsonStore
{
    public static ProjectData Load(string path)
    {
        if (!File.Exists(path)) return new ProjectData();
        ProjectData? data = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(path), Json.Options);
        if (data is null) throw new InvalidDataException($"The register file is empty or not valid: {path}");
        if (data.Version > 1) throw new InvalidDataException($"The register file was written by a newer version: {path}");
        return data;
    }

    /// <summary>Writes to a temporary file and swaps it in, so a crash cannot leave half a register.</summary>
    public static void Save(string path, ProjectData data)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(data, Json.Indented));
        File.Move(tmp, path, overwrite: true);
    }
}
