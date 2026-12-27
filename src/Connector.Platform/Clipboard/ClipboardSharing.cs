using System.Text;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Sessions;

namespace Connector.Platform.Clipboard;

public interface IClipboard : IDisposable
{
    /// <summary>Another program copied something. Raised on the clipboard's own thread.</summary>
    event Action? Changed;
    /// <summary>Null when it holds nothing that can be shared, or its owner asked for it to be left alone.</summary>
    ClipboardContent? Read();
    /// <summary>The full paths of files that were copied. Null when there are none that can be shared.</summary>
    string[]? ReadFiles();
    /// <summary>Does not raise <see cref="Changed"/>.</summary>
    void Write(ClipboardContent content);
    /// <summary>Offers files of another machine. Does not raise <see cref="Changed"/> with anything to read.</summary>
    /// <param name="open">Called when a program asks for them. May block and throw.</param>
    /// <param name="failed">Hears what that threw.</param>
    void WriteFiles(Func<RemoteFiles> open, Action<Exception> failed);
}

/// <summary>Keeps the clipboards of connected machines the same. The PC also passes content on between two machines beside it.</summary>
public sealed class ClipboardSharing : IDisposable
{
    readonly Session[] _sessions;
    readonly SettingsService _settings;
    readonly IClipboard _clipboard;
    readonly List<Action> _unsubscribe = [];
    readonly Lock _gate = new();
    ClipboardContent? _last;
    /// <summary>The files copied here last. They can be asked for until something else is copied.</summary>
    (long Id, string[] Paths)? _files;
    long _lastAt;

    public ClipboardSharing(Session session, IClipboard clipboard, Session? second = null)
    {
        (_settings, _clipboard) = (session.Settings, clipboard);
        _sessions = second is null ? [session] : [session, second];
        _clipboard.Changed += OnCopied;
        foreach (var s in _sessions)
        {
            var receiver = new ClipboardPacking.Receiver();
            void Got(ControlMessage m) { if (m is FilesOffer f) OnOffered(s, f.Id); else if (receiver.Add(m) is { } c) OnReceived(s, c); }
            s.Message += Got;
            _unsubscribe.Add(() => s.Message -= Got);
            s.FilesRequested += OnRequested;
            _unsubscribe.Add(() => s.FilesRequested -= OnRequested);
        }
    }

    /// <summary>Files copied on another machine could not be pasted here. A sentence for the user. Raised on any thread.</summary>
    public event Action<string>? FilesFailed;

    void OnCopied()
    {
        if (!_settings.Current.ShareClipboard || _sessions.All(s => s.State != LinkState.Connected)) return;
        if (_clipboard.Read() is { } c)
        {
            lock (_gate) _files = null;
            if (!JustCopied(c)) SendTo(_sessions, c);
        }
        else if (_clipboard.ReadFiles() is { } paths && !JustCopied(new(ClipboardKind.Text, Encoding.UTF8.GetBytes("files\0" + string.Join('\0', paths)))))
        {
            var id = Random.Shared.NextInt64();
            lock (_gate) _files = (id, paths);
            // As something large, so that it takes the place of a picture that is still on its way.
            foreach (var s in Listening(_sessions)) s.SendBulk([new FilesOffer(id)]);
        }
    }

    /// <summary>Only they themselves can get files from another machine, so an offer is not passed on.</summary>
    void OnOffered(Session from, long id)
    {
        if (!_settings.Current.ShareClipboard) return;
        _clipboard.WriteFiles(
            () => _settings.Current.ShareClipboard ? new(from.OpenFilesAsync(id, CancellationToken.None).GetAwaiter().GetResult()) : throw new IOException("Sharing is switched off."),
            e => FilesFailed?.Invoke($"Không dán được file từ {from.PeerName}" + (e is InvalidDataException
                ? ": có quá nhiều file, hoặc có tên hay đường dẫn mà Windows không nhận. Hãy nén chúng thành một file rồi sao chép file đó."
                : ". Hãy kiểm tra hai máy còn kết nối và file còn ở đó, rồi sao chép lại.")));
    }

    /// <summary>Another machine pastes what was copied here. It goes on with the same files when something else is copied meanwhile.</summary>
    void OnRequested(long id, FileLink link)
    {
        string[]? paths;
        lock (_gate) paths = _files is { } f && f.Id == id ? f.Paths : null;
        if (paths is null || !_settings.Current.ShareClipboard) { link.Dispose(); return; }
        void Allowed() { if (!_settings.Current.ShareClipboard) throw new IOException("Sharing is switched off."); }
        Task.Factory.StartNew(() =>
        {
            using var files = new SharedFiles(paths);
            link.Serve(() => { Allowed(); return FileList.Pack(files.List()); }, (i, at, n) => { Allowed(); return files.Read(i, at, n); });
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    void OnReceived(Session from, ClipboardContent c)
    {
        if (!_settings.Current.ShareClipboard) return;
        lock (_gate) _files = null;
        _clipboard.Write(c);
        SendTo(_sessions.Where(s => s != from), c);
    }

    /// <summary>Some programs copy the same thing several times in a row. Later it counts again: the other machine may hold something else by then.</summary>
    bool JustCopied(ClipboardContent c)
    {
        lock (_gate)
        {
            bool again = c.Same(_last) && Environment.TickCount64 - _lastAt < 1000;
            (_last, _lastAt) = (c, Environment.TickCount64);
            return again;
        }
    }

    static IEnumerable<Session> Listening(IEnumerable<Session> sessions) => sessions.Where(s => s.State == LinkState.Connected && s.PeerDevices is not { IsSpeakerOnly: true });

    static void SendTo(IEnumerable<Session> sessions, ClipboardContent c)
    {
        var to = Listening(sessions).ToArray();
        if (to.Length > 0 && ClipboardPacking.Pack(c) is { } messages) foreach (var s in to) s.SendBulk(messages);
    }

    public void Dispose()
    {
        _clipboard.Changed -= OnCopied;
        foreach (var u in _unsubscribe) u();
        _clipboard.Dispose();
    }
}
