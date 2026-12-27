using System.Text;

namespace Connector.Core;

/// <summary>A copied file or folder.</summary>
/// <param name="Path">Relative to where it was copied from, with backslashes. A folder comes before what is in it.</param>
public sealed record FileEntry(string Path, long Length, DateTime ModifiedUtc, bool IsFolder);

/// <summary>The copied files as one block of bytes: a count, then for each a flag, a length, a time and a path.</summary>
public static class FileList
{
    /// <summary>Windows gives virtual files room for 259 characters.</summary>
    public const int MaxEntries = 100_000, MaxPath = 259, MaxPacked = 64 << 20;
    const int MinEntry = 1 + 8 + 8 + 2 + 1;

    static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);
    static readonly string[] Devices = ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", .. "123456789¹²³".SelectMany(d => (string[])["COM" + d, "LPT" + d])];

    /// <exception cref="InvalidDataException">Too many, a path that cannot be sent, or the same path twice.</exception>
    public static byte[] Pack(IReadOnlyList<FileEntry> files)
    {
        Check(files);
        var all = new MemoryStream();
        var w = new BinaryWriter(all);
        w.Write(files.Count);
        foreach (var f in files)
        {
            w.Write(f.IsFolder); w.Write(f.Length); w.Write(f.ModifiedUtc.Ticks);
            byte[] path;
            try { path = Utf8.GetBytes(f.Path); }
            catch (EncoderFallbackException) { throw new InvalidDataException("Bad path."); }
            w.Write((ushort)path.Length); w.Write(path);
            if (all.Length > MaxPacked) throw new InvalidDataException("Too many files.");
        }
        return all.ToArray();
    }

    /// <exception cref="InvalidDataException">Anything malformed. No other exception escapes.</exception>
    public static FileEntry[] Unpack(ReadOnlySpan<byte> packed)
    {
        var r = new BinaryReader(new MemoryStream(packed.ToArray()));
        try
        {
            int n = r.ReadInt32();
            if (n < 0 || n > MaxEntries || (long)n * MinEntry > packed.Length) throw new InvalidDataException("Bad file count.");
            var files = new FileEntry[n];
            for (int i = 0; i < n; i++)
            {
                bool folder = r.ReadByte() switch { 0 => false, 1 => true, _ => throw new InvalidDataException("Bad flag.") };
                long length = r.ReadInt64(), ticks = r.ReadInt64();
                if (length < 0 || ticks < 0 || ticks > DateTime.MaxValue.Ticks) throw new InvalidDataException("Bad file.");
                int bytes = r.ReadUInt16();
                var path = r.ReadBytes(bytes);
                if (path.Length < bytes) throw new InvalidDataException("The list is too short.");
                files[i] = new(Utf8.GetString(path), length, new(ticks, DateTimeKind.Utc), folder);
            }
            if (r.BaseStream.Position != packed.Length) throw new InvalidDataException("The list is too long.");
            Check(files);
            return files;
        }
        catch (Exception e) when (e is EndOfStreamException or DecoderFallbackException) { throw new InvalidDataException("Bad file list.", e); }
    }

    static void Check(IReadOnlyList<FileEntry> files)
    {
        if (files.Count > MaxEntries) throw new InvalidDataException("Too many files.");
        var seen = new HashSet<string>(files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var f in files) if (!IsSafe(f.Path) || !seen.Add(f.Path)) throw new InvalidDataException("Bad path.");
    }

    /// <summary>Whether it stays below the folder it is put in, whoever wrote it, and can be a name in Windows.</summary>
    public static bool IsSafe(string path) => path.Length is > 0 and <= MaxPath && path.Split('\\').All(IsName);

    static bool IsName(string name) => name.Length > 0 && name[^1] is not ('.' or ' ')
        && !name.Any(c => c < ' ' || "/:*?\"<>|".Contains(c))
        && !Devices.Contains(name.Split('.')[0].TrimEnd(' '), StringComparer.OrdinalIgnoreCase);
}
