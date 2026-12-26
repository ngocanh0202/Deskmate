using System.Diagnostics;
using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Os;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;

namespace Connector.Platform.Remote;

/// <summary>On the laptop: shows the paired PC this machine's main monitor and plays its input here, while the user allows that. One PC, one window at a time.</summary>
public sealed partial class RemoteHost : IDisposable
{
    readonly LaptopSession _session;
    readonly InputInjector _injector;
    readonly Func<(IPictureSource Source, int Width, int Height)> _open;
    readonly Func<bool> _isSecure;
    readonly bool _hardware;
    readonly Lock _gate = new();
    Visit? _visit;
    string _link = "";
    bool _disposed;

    public RemoteHost(LaptopSession session, InputInjector injector) : this(session, injector, DesktopCapture.Main, SessionWatcher.IsSecureDesktop, hardware: true) { }
    internal RemoteHost(LaptopSession session, InputInjector injector, Func<(IPictureSource, int, int)> open, Func<bool> isSecure, bool hardware)
    {
        (_session, _injector, _open, _isSecure, _hardware) = (session, injector, open, isSecure, hardware);
        session.RemoteConnected += Enter;
        session.Settings.Changed += Update;
        Update();
    }

    /// <summary>For connections from another network. Empty when there is none.</summary>
    public string Link { get => _link; set { _link = value; Update(); } }
    /// <summary>What the tunnel's plan is worth, in bits a second.</summary>
    public int TunnelBits { get; set; } = 8_000_000;
    /// <summary>Somebody at the PC sees this screen now.</summary>
    public bool IsControlled { get { lock (_gate) return _visit is not null; } }
    bool _adminWindow;
    /// <summary>An admin's window is in front here, and Windows keeps this program's input from it.</summary>
    public bool AdminWindowActive
    {
        get => _adminWindow;
        set { _adminWindow = value; Visit? v; lock (_gate) v = _visit; v?.Link.Send(new AdminWindowActive(value)); }
    }

    /// <summary><see cref="IsControlled"/> changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>The user of this machine ends it. It stays off until they switch it on again.</summary>
    public void Stop() => _session.Settings.Update(s => s with { AllowRemote = false });

    void Update()
    {
        Visit? over;
        lock (_gate)
        {
            if (_disposed) return;
            var s = _session.Settings.Current; // read in here, so that an older one cannot win
            bool allowed = s.AllowRemote && s.Peer is not null;
            _session.Remote = new(allowed, allowed ? _link : "");
            over = _visit is { } v && (!allowed || v.Link.PeerCertSha256Hex != s.Peer!.CertSha256Hex) ? v : null;
        }
        over?.Dispose();
    }

    void Enter(RemoteLink link)
    {
        Visit visit;
        Visit? before;
        lock (_gate)
        {
            // The switch may have been turned since the connection was let in.
            if (_disposed || _session.Settings.Current is not { AllowRemote: true } s || s.Peer?.CertSha256Hex != link.PeerCertSha256Hex) { link.Dispose(); return; }
            before = _visit;
            _visit = visit = new(this, link);
        }
        before?.Dispose(); // the same PC again: its old connection broke without a word
        Changed?.Invoke();
        visit.Start();
    }

    void Left(Visit v)
    {
        lock (_gate) { if (_visit != v) return; _visit = null; }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Visit? v;
        lock (_gate) { _disposed = true; v = _visit; _session.CloseRemote(); }
        _session.RemoteConnected -= Enter;
        _session.Settings.Changed -= Update;
        v?.Dispose();
    }

    /// <summary>One connection, from its start to its end.</summary>
    sealed partial class Visit : IDisposable
    {
        static readonly TimeSpan Again = TimeSpan.FromMilliseconds(500), Look = TimeSpan.FromMilliseconds(400);
        const int FarWidth = 1920, FarHeight = 1080;

        readonly RemoteHost _host;
        readonly PictureSender _pictures;
        readonly Thread _thread;
        readonly Timer _look;
        readonly Lock _input = new();
        readonly ManualResetEventSlim _over = new();
        (int Width, int Height) _real = (1, 1), _sent = (1, 1);
        bool _secure, _missed, _ended;
        volatile int _failures;
        bool _told = true;

        public Visit(RemoteHost host, RemoteLink link)
        {
            (_host, Link) = (host, link);
            _pictures = new(link.IsDirect ? Pace.Near with { AnswerLimit = TimeSpan.FromSeconds(20) } : Pace.Tunnel(host.TunnelBits), host._hardware);
            _look = new(_ => LookForSecure());
            _thread = new(Run) { IsBackground = true, Name = "Remote screen", Priority = ThreadPriority.AboveNormal };
            link.Received += Receive;
            link.Closed += End;
        }

        public RemoteLink Link { get; }

        public void Start()
        {
            Link.Send(new AdminWindowActive(_host._adminWindow));
            Link.Start();
            _host._injector.Nudge(); // the screen may be dark
            _thread.Start();
            try { _look.Change(TimeSpan.Zero, Look); } catch (ObjectDisposedException) { }
        }

        void Run()
        {
            _ = SetThreadExecutionState(0x80000003); // or the screen would go dark, and with it the pictures; ends with this thread
            while (!_pictures.IsStopped)
                try
                {
                    var (source, width, height) = _host._open();
                    var (w, h) = Link.IsDirect ? ScaledSource.Fit(width, height, Core.Screen.ScreenModes.MaxWidth, Core.Screen.ScreenModes.MaxHeight) : ScaledSource.Fit(width, height, FarWidth, FarHeight);
                    using var used = (w, h) == (width, height) ? source : new ScaledSource(source, width, height, w, h);
                    lock (_input) (_real, _sent) = ((width, height), (w, h));
                    _failures = 0;
                    Tell();
                    Link.Send(new RemoteScreen(w, h));
                    Link.Flush();
                    _pictures.Run(used, w, h, Link.SendPicture);
                }
                catch (IOException) { break; } // the connection is gone
                catch (Exception e)
                {
                    if (e is not PictureLostException) Trace.TraceWarning("Remote screen: " + e);
                    _failures++;
                    Tell();
                    _over.Wait(Again); // locked, another size, another graphics card: look again
                }
            Link.Dispose();
        }

        /// <summary>Windows shows no program its lock screen or the question for an admin, and takes no input for them either.</summary>
        void LookForSecure()
        {
            bool secure = _host._isSecure();
            lock (_input)
            {
                if (!secure && (_secure || _missed) && !_ended) { _missed = false; _host._injector.ReleaseAll(); } // what came up meanwhile could not be let go
                _secure = secure;
            }
            Tell();
        }

        /// <summary>Whether there is something to see. One failure is no news: another size, for example, takes a moment.</summary>
        void Tell()
        {
            lock (_look)
            {
                bool visible = !_secure && _failures < 3;
                if (visible != _told) Link.Send(new ScreenReady(_told = visible));
            }
        }

        void Receive(ControlMessage m)
        {
            if (m is ScreenReady r) _pictures.Answered(r.Ok);
            else if (m is InputMessage i)
                lock (_input)
                {
                    if (_ended) return;
                    if (i is not MouseMoveTo && (_secure || _host._isSecure())) { _missed = true; return; }
                    if (i is MouseMoveTo p) i = new MouseMoveTo(Scale(p.X, _sent.Width, _real.Width), Scale(p.Y, _sent.Height, _real.Height));
                    _host._injector.Apply(i);
                }
        }

        static int Scale(int v, int from, int to) => (int)((Math.Clamp(v, 0, from - 1) * 2L + 1) * to / (from * 2L)); // from the middle of a pixel

        void End()
        {
            lock (_input)
            {
                if (_ended) return;
                _ended = true;
                _host._injector.ReleaseAll();
            }
            _look.Dispose();
            _pictures.Stop();
            _over.Set();
            _host.Left(this);
        }

        public void Dispose()
        {
            Link.Dispose();
            End(); // also if it was closed before anyone listened
            if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(5000);
        }

        [LibraryImport("kernel32.dll")] private static partial uint SetThreadExecutionState(uint state);
    }
}
