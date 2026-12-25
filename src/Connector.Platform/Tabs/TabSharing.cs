using System.Collections.Concurrent;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Sessions;

namespace Connector.Platform.Tabs;

/// <param name="Browser">Program name without extension, such as "msedge".</param>
/// <param name="Window">The window it was in, and which tab of that window it was, or -1 when that is not known.</param>
public sealed record BrowserTab(string Browser, string Url, string Name, nint Window, int Index);

/// <summary>All of these may take a while. They are called from one thread.</summary>
public interface IBrowserTabs
{
    /// <summary>Does the slow part of the first <see cref="At"/>.</summary>
    void Prepare();
    /// <summary>The browser tab at this point that shows a web page, or null.</summary>
    /// <param name="front">The window that was in front when the button went down.</param>
    /// <param name="wanted">Stop looking when this is no longer true.</param>
    BrowserTab? At(PointI p, nint front, Func<bool> wanted);
    /// <summary>Opens the page in the same browser, or the usual one where that is not installed.</summary>
    bool Open(string browser, Uri url);
    /// <summary>Leaves everything as it is when it is not clear which tab it was.</summary>
    void Close(BrowserTab tab);
    PointI Cursor { get; }
    nint Front { get; }
}

/// <summary>Moves browser tabs between machines: a tab dragged past the edge opens there, and closes here once it has.</summary>
public sealed class TabSharing : IDisposable
{
    readonly Session[] _sessions;
    readonly SettingsService _settings;
    readonly IBrowserTabs _tabs;
    readonly PcInput? _input;
    readonly BlockingCollection<Action> _work = [];
    readonly List<Action> _unsubscribe = [];
    readonly Lock _gate = new();
    /// <summary>Longer ones do not fit in a message.</summary>
    const int MaxUrl = 5000;
    int _press;
    BrowserTab? _held;
    (Session To, BrowserTab Tab)? _sent;

    /// <param name="input">On the PC: its shared mouse.</param>
    public TabSharing(Session session, IBrowserTabs tabs, PcInput? input = null, Session? second = null)
    {
        (_settings, _tabs, _input) = (session.Settings, tabs, input);
        _sessions = second is null ? [session] : [session, second];
        foreach (var s in _sessions)
        {
            void Got(ControlMessage m) => Receive(s, m);
            s.Message += Got;
            _unsubscribe.Add(() => s.Message -= Got);
        }
        if (input is not null)
        {
            input.Hook.LeftDown = (x, y) => Pressed(() => new(x, y), p => input.TabHeld(null, () => IsLatest(p)));
            input.Hook.TabCarried = second => SendHeld(_sessions[second ? 1 : 0]);
        }
        Do(_tabs.Prepare);
        new Thread(Work) { IsBackground = true, Name = "Browser tabs" }.Start();
    }

    void Work()
    {
        foreach (var a in _work.GetConsumingEnumerable())
            try { a(); }
            catch (Exception e) { System.Diagnostics.Trace.TraceError("Browser tabs: " + e); } // that tab stays where it is
    }

    void Do(Action a) { try { _work.Add(a); } catch (InvalidOperationException) { } } // stopped

    bool IsLatest(int press) { lock (_gate) return press == _press; }

    /// <summary>Finds out in the background whether that press was on a tab. A drag takes much longer.</summary>
    void Pressed(Func<PointI> where, Action<int> onTab)
    {
        int press;
        lock (_gate) { press = ++_press; _held = null; }
        if (!_settings.Current.ShareTabs || _sessions.All(s => s.State != LinkState.Connected)) return;
        var (p, front) = (where(), _tabs.Front);
        Do(() =>
        {
            if (!IsLatest(press) || _tabs.At(p, front, () => IsLatest(press)) is not { } tab || tab.Url.Length > MaxUrl) return;
            lock (_gate) { if (press != _press) return; _held = tab; }
            onTab(press);
        });
    }

    void SendHeld(Session to)
    {
        BrowserTab tab;
        lock (_gate)
        {
            if (_held is null) return;
            (tab, _held) = (_held, null);
            _sent = (to, tab);
        }
        to.Send(new TabOpen(tab.Browser, tab.Url));
    }

    void Receive(Session from, ControlMessage m)
    {
        switch (m)
        {
            case TabGrabbed: _input?.TabHeld(from.Second, () => true); break;
            // The PC's mouse on this machine.
            case MouseButtonMsg { Button: MouseButton.Left, Down: true } when _settings.Current.AllowControl:
                Pressed(() => _tabs.Cursor, _ => from.Send(new TabGrabbed())); break;
            case MouseButtonMsg { Button: MouseButton.Left, Down: false }: lock (_gate) { _press++; _held = null; } break;
            case TabCarry: SendHeld(from); break;
            case TabOpen o: Do(() => from.Send(new TabOpened(Open(o)))); break;
            case TabOpened o:
                BrowserTab tab;
                lock (_gate)
                {
                    if (_sent is not { } sent || sent.To != from) return;
                    (tab, _sent) = (sent.Tab, null);
                }
                if (o.Ok) Do(() => _tabs.Close(tab));
                break;
        }
    }

    bool Open(TabOpen o) => _settings.Current.ShareTabs
        && Uri.TryCreate(o.Url, UriKind.Absolute, out var url) && IsWebPage(url) && _tabs.Open(o.Browser, url);

    internal static bool IsWebPage(Uri url) => url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps;

    public void Dispose()
    {
        if (_input is not null) (_input.Hook.LeftDown, _input.Hook.TabCarried) = (null, null);
        foreach (var u in _unsubscribe) u();
        _work.CompleteAdding();
    }
}
