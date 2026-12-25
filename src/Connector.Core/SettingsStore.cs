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
            return s with { OtherVolume = Math.Clamp(s.OtherVolume, 0, 100), PendingMutes = s.PendingMutes ?? [], PendingMicrophones = s.PendingMicrophones ?? [] };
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
            using (var file = File.Create(temp))
            {
                JsonSerializer.Serialize(file, s, Json);
                file.Flush(flushToDisk: true); // otherwise a power cut can leave the new name on an empty file
            }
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
