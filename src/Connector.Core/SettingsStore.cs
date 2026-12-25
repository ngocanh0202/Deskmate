using System.Text.Json;
using System.Text.Json.Serialization;

namespace Connector.Core;

public sealed class SettingsStore(string directory)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string FilePath { get; } = Path.Combine(directory, "settings.json");

    /// <summary>Never fails on bad content: a broken file is kept as settings.json.bad and defaults are used.</summary>
    public AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? throw new JsonException("Empty settings.");
            return s with { LaptopVolume = Math.Clamp(s.LaptopVolume, 0, 100) };
        }
        catch (JsonException)
        {
            File.Move(FilePath, FilePath + ".bad", overwrite: true);
            return new();
        }
    }

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(directory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(s, Json));
        File.Move(temp, FilePath, overwrite: true);
    }
}
