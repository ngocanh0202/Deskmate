using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Clipboard;

public interface IClipboard : IDisposable
{
    /// <summary>Another program copied something. Raised on the clipboard's own thread.</summary>
    event Action? Changed;
    /// <summary>Null when it holds nothing that can be shared, or its owner asked for it to be left alone.</summary>
    ClipboardContent? Read();
    /// <summary>Does not raise <see cref="Changed"/>.</summary>
    void Write(ClipboardContent content);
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
    long _lastAt;

    public ClipboardSharing(Session session, IClipboard clipboard, Session? second = null)
    {
        (_settings, _clipboard) = (session.Settings, clipboard);
        _sessions = second is null ? [session] : [session, second];
        _clipboard.Changed += OnCopied;
        foreach (var s in _sessions)
        {
            var receiver = new ClipboardPacking.Receiver();
            void Got(ControlMessage m) { if (receiver.Add(m) is { } c) OnReceived(s, c); }
            s.Message += Got;
            _unsubscribe.Add(() => s.Message -= Got);
        }
    }

    void OnCopied()
    {
        if (!_settings.Current.ShareClipboard || _sessions.All(s => s.State != LinkState.Connected)) return;
        if (_clipboard.Read() is { } c && !JustCopied(c)) SendTo(_sessions, c);
    }

    void OnReceived(Session from, ClipboardContent c)
    {
        if (!_settings.Current.ShareClipboard) return;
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

    static void SendTo(IEnumerable<Session> sessions, ClipboardContent c)
    {
        var to = sessions.Where(s => s.State == LinkState.Connected && s.PeerDevices is not { IsSpeakerOnly: true }).ToArray();
        if (to.Length > 0 && ClipboardPacking.Pack(c) is { } messages) foreach (var s in to) s.SendBulk(messages);
    }

    public void Dispose()
    {
        _clipboard.Changed -= OnCopied;
        foreach (var u in _unsubscribe) u();
        _clipboard.Dispose();
    }
}
