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
            var s = JsonSerializer.Deserialize<AppSettings>(Patiently(30, () => File.ReadAllText(FilePath)), Json) ?? throw new JsonException("Empty settings.");
            return s with { LaptopVolume = Math.Clamp(s.LaptopVolume, 0, 100), PendingMutes = s.PendingMutes ?? [] };
        }
        catch (JsonException)
        {
            File.Move(FilePath, FilePath + ".bad", overwrite: true);
            return new();
        }
    }

    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(directory);
        var temp = FilePath + ".tmp";
        Patiently(6, () =>
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(s, Json));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        });
    }

    /// <summary>Antivirus and backup programs hold files for a moment.</summary>
    static T Patiently<T>(int limit, Func<T> use)
    {
        for (int tries = 1; ; tries++)
        {
            try { return use(); }
            catch (Exception e) when (tries < limit && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(30); }
        }
    }
}
