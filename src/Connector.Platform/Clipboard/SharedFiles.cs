using Connector.Core;

namespace Connector.Platform.Clipboard;

/// <summary>Files that were copied here, for one reader on another machine. They are only ever opened to be read, and nothing outside them can be asked for.</summary>
public sealed class SharedFiles : IDisposable
{
    /// <summary>A file that is not read any more, because the user cancelled, is let go after this long.</summary>
    static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);
    static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    readonly IReadOnlyList<string> _paths;
    readonly Lock _gate = new();
    readonly Timer _idle;
    List<(FileEntry Entry, string Path)> _files = [];
    FileStream? _open;
    int _openIndex;

    /// <param name="paths">Full paths of the copied files and folders.</param>
    public SharedFiles(IReadOnlyList<string> paths)
    {
        _paths = paths;
        _idle = new(_ => { lock (_gate) Close(); });
    }

    /// <summary>Looks at what is there now. <see cref="Read"/> goes by the latest list.</summary>
    /// <exception cref="InvalidDataException">Too many, or a path that is too long. Folders linked in a circle end here too.</exception>
    /// <exception cref="IOException">Something is gone or cannot be read, so that the list would lack it.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public IReadOnlyList<FileEntry> List()
    {
        var files = new List<(FileEntry Entry, string Path)>();
        foreach (var p in _paths)
        {
            var path = Path.TrimEndingDirectorySeparator(p);
            Add(files, Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path), Path.GetFileName(path));
        }
        lock (_gate) { Close(); _files = files; }
        return [.. files.Select(f => f.Entry)];
    }

    static void Add(List<(FileEntry, string)> files, FileSystemInfo item, string path)
    {
        if (files.Count >= FileList.MaxEntries || !FileList.IsSafe(path)) throw new InvalidDataException("These files cannot be sent.");
        if (item is DirectoryInfo folder)
        {
            files.Add((new(path, 0, folder.LastWriteTimeUtc, true), folder.FullName));
            foreach (var x in folder.EnumerateFileSystemInfos("*", Everything)) Add(files, x, path + '\\' + x.Name);
            return;
        }
        // A link has no length of its own. One that leads nowhere is an error when it is read.
        var file = (FileInfo)item;
        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.ResolveLinkTarget(true) is FileInfo { Exists: true } target) file = target;
        files.Add((new(path, file.Length, file.LastWriteTimeUtc, false), item.FullName));
    }

    /// <returns>Less than <paramref name="count"/> only at the end of the file.</returns>
    /// <exception cref="IOException">It is not in the list, or not the file any more that was listed.</exception>
    /// <exception cref="UnauthorizedAccessException"/>
    public byte[] Read(int index, long offset, int count)
    {
        lock (_gate)
        {
            if (index >= _files.Count || _files[index] is not { Entry: { IsFolder: false } entry, Path: var path }) throw new IOException("There is no such file.");
            if (_open is null || _openIndex != index)
            {
                Close();
                _open = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
                _openIndex = index;
            }
            _idle.Change(Idle, Timeout.InfiniteTimeSpan);
            var part = new byte[(int)Math.Clamp(entry.Length - offset, 0, count)];
            _open.Position = Math.Min(offset, entry.Length);
            int got = _open.ReadAtLeast(part, part.Length, throwOnEndOfStream: false);
            if (got < part.Length || _open.Length != entry.Length || File.GetLastWriteTimeUtc(_open.SafeFileHandle) != entry.ModifiedUtc)
            {
                Close();
                throw new IOException("The file has changed.");
            }
            if (offset + part.Length >= entry.Length) Close();
            return part;
        }
    }

    void Close() { _open?.Dispose(); _open = null; }

    public void Dispose()
    {
        _idle.Dispose();
        lock (_gate) Close();
    }
}
