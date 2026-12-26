using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Connector.Core;
using Connector.Core.Screen;
using Connector.Platform.Sessions;

namespace Connector.Platform.Screen;

/// <summary>A monitor that exists only in software.</summary>
public interface IExtraMonitor
{
    bool Installed { get; }
    /// <summary>Makes it part of the desktop, beside the others.</summary>
    /// <returns>False if Windows does not do it.</returns>
    bool Attach(Side side, int width, int height);
    /// <summary>Windows then moves what is on it to the other monitors. Does nothing if it is not part of the desktop.</summary>
    void Detach();
    /// <exception cref="PictureLostException"/>
    IPictureSource Open(int width, int height);
}

public enum SecondScreenState
{
    Off,
    /// <summary>The driver is not here.</summary>
    NotInstalled,
    NotConnected, Asking,
    /// <summary>The other machine does not want to, or cannot, show it.</summary>
    Refused,
    /// <summary>Windows here does not do it. It is tried again and again.</summary>
    Failed,
    Showing,
}

/// <summary>On the PC: while the user wants that, the first machine beside it shows an extra monitor of this one.</summary>
public sealed class SecondScreen : IDisposable
{
    readonly PcSession _session;
    readonly SettingsService _settings;
    readonly IExtraMonitor _monitor;
    readonly AutoResetEvent _wake = new(true);
    readonly Thread _worker;
    volatile bool _stop, _linkChanged, _broken;
    /// <summary>The other machine's last answer. Null until it comes.</summary>
    volatile object? _answer;
    volatile ScreenStreamer? _streamer;
    byte[]? _key;
    (IPAddress, Side, int, int) _for;
    long _askedAt, _goneSince, _failedAt = long.MinValue / 2;

    public SecondScreen(PcSession session, IExtraMonitor monitor)
    {
        (_session, _settings, _monitor) = (session, session.Settings, monitor);
        session.Message += Got; session.LinkDown += Down; session.Changed += Look;
        _settings.Changed += Look;
        _worker = new(Work) { IsBackground = true, Name = "Second screen" };
        _worker.Start();
    }

    /// <summary>How long the monitor stays after the connection is lost, so that a short interruption does not move every window.</summary>
    internal TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(5);
    internal TimeSpan TryAgain { get; init; } = TimeSpan.FromSeconds(3);
    internal bool Hardware { get; init; } = true;

    public SecondScreenState State { get; private set; }
    /// <summary>The extra monitor is part of this machine's desktop now.</summary>
    public bool IsAttached { get; private set; }
    /// <summary>While showing: how old a picture is once it is seen, in milliseconds.</summary>
    public double DelayMs => _streamer?.DelayMs ?? 0;
    public int Bits => _streamer?.Bits ?? 0;
    public string Encoder => _streamer?.Encoder ?? "";
    /// <summary>The state changed, or whether the monitor is attached.</summary>
    public event Action? Changed;
    /// <summary>The monitor is about to be attached, so something should see to it that it does not outlive this process.</summary>
    public event Action? Attaching;

    void Got(ControlMessage m)
    {
        if (m is ScreenReady r) { _answer = r.Ok; Look(); }
        else if (m is ScreenStop) _settings.Update(s => s with { SecondScreen = false }); // the user there closed it
    }
    void Down() { _linkChanged = true; Look(); }
    /// <summary>Something may have changed, such as the driver being installed.</summary>
    public void Look() => _wake.Set();

    void Work()
    {
        while (!_stop)
        {
            SecondScreenState state;
            bool was = IsAttached;
            try { state = Step(); }
            catch (Exception e) { Trace.TraceError("Second screen: " + e); End(); state = Failed(); }
            if (state != State || was != IsAttached) { State = state; Changed?.Invoke(); }
            _wake.WaitOne(500);
        }
        End();
    }

    SecondScreenState Failed() { _failedAt = Environment.TickCount64; return SecondScreenState.Failed; }

    SecondScreenState Step()
    {
        long now = Environment.TickCount64;
        if (!_settings.Current.SecondScreen) { End(); return SecondScreenState.Off; }
        if (_streamer is null && !_monitor.Installed) { End(); return SecondScreenState.NotInstalled; }
        if (_session.State != LinkState.Connected || _session.PeerAddress is not { } address || _session.LaptopLayout is not { } layout)
        {
            if (_goneSince == 0) _goneSince = now;
            StopSending(tell: false);
            if (now - _goneSince > Grace.TotalMilliseconds) Detach();
            return SecondScreenState.NotConnected;
        }
        _goneSince = 0;
        if (now - _failedAt < TryAgain.TotalMilliseconds) return SecondScreenState.Failed;

        var theirs = layout.Monitors[0];
        var (width, height) = ScreenModes.Choose(theirs.Right - theirs.Left, theirs.Bottom - theirs.Top);
        var wanted = (address, _settings.Current.LaptopSide, width, height);
        bool moved = !wanted.Equals(_for); // != would tell equal addresses apart
        bool refused = _answer is false, late = _answer is not true && now - _askedAt > TryAgain.TotalMilliseconds;
        if (_key is null || _linkChanged || _broken || late || moved)
        {
            StopSending(tell: false); // a new start replaces the one before
            if (refused || moved) Detach();
            _linkChanged = _broken = false;
            (_key, _for, _askedAt) = (RandomNumberGenerator.GetBytes(32), wanted, now);
            _session.Send(new ScreenStart(_key, width, height));
            return refused ? SecondScreenState.Refused : SecondScreenState.Asking;
        }
        if (_answer is false) { StopStreamer(); Detach(); return SecondScreenState.Refused; }
        if (_answer is null) return State == SecondScreenState.Refused ? State : SecondScreenState.Asking;

        if (!IsAttached)
        {
            Attaching?.Invoke();
            IsAttached = true; // even if it fails halfway, it is taken away again
            if (!_monitor.Attach(wanted.LaptopSide, width, height)) { End(); return Failed(); }
        }
        if (_streamer is null)
        {
            var s = new ScreenStreamer(new(address, _session.Ports.Screen), _key, width, height, () => _monitor.Open(width, height), Hardware);
            s.Ended += () => { if (_streamer == s) { _broken = true; Task.Delay(500).ContinueWith(_ => Look()); } };
            _streamer = s;
        }
        return _streamer.IsShowing ? SecondScreenState.Showing : SecondScreenState.Asking;
    }

    void StopStreamer() { var s = _streamer; _streamer = null; s?.Dispose(); }

    void StopSending(bool tell)
    {
        StopStreamer();
        _answer = null;
        if (_key is null) return;
        _key = null;
        if (tell) _session.Send(new ScreenStop());
    }

    void Detach()
    {
        if (!IsAttached) return;
        _monitor.Detach();
        IsAttached = false;
    }

    void End() { StopSending(tell: true); Detach(); }

    public void Dispose()
    {
        _session.Message -= Got; _session.LinkDown -= Down; _session.Changed -= Look;
        _settings.Changed -= Look;
        _stop = true;
        _wake.Set();
        _worker.Join(8000);
    }
}
