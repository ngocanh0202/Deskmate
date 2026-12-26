using System.Diagnostics;
using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Screen;

/// <summary>On the laptop: shows the PC's extra monitor when the PC asks for that.</summary>
public sealed class ScreenReceiver : IDisposable
{
    readonly LaptopSession _session;
    readonly Func<int, int, IPictureTarget> _newTarget;
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _worker;
    volatile bool _stop;
    volatile ScreenStart? _wanted;
    ScreenStart? _shown;
    long _endedAt;

    public ScreenReceiver(LaptopSession session, Func<int, int, IPictureTarget> newTarget)
    {
        (_session, _newTarget) = (session, newTarget);
        session.Message += Got; session.LinkDown += Down;
        session.Settings.Changed += Wake;
        _worker = new(Work) { IsBackground = true, Name = "Screen receiver" };
        _worker.Start();
    }

    /// <summary>How long the last picture stays when no more come, though the connection is there.</summary>
    internal TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>What is to be seen now, in the whole screen. Null for nothing.</summary>
    public ScreenViewer? Viewer { get; private set; }
    /// <summary>There is another <see cref="Viewer"/>, or none.</summary>
    public event Action? Changed;

    /// <summary>The user here does not want to see it any more. The PC turns it off.</summary>
    public void Leave()
    {
        _wanted = null;
        _session.Send(new ScreenStop());
        Wake();
    }

    void Got(ControlMessage m)
    {
        if (m is ScreenStart s) _wanted = s;
        else if (m is ScreenStop) _wanted = null;
        else return;
        Wake();
    }
    void Down() { _wanted = null; Wake(); }
    void Wake() => _wake.Set();

    void Work()
    {
        while (!_stop)
        {
            _wake.WaitOne(500);
            var before = Viewer;
            try { Step(); }
            catch (Exception e) when (e is SocketException or SharpGen.Runtime.SharpGenException or InvalidOperationException)
            {
                Trace.TraceWarning("Shown screen: " + e);
                Close();
                _session.Send(new ScreenReady(false));
            }
            if (Viewer != before) Changed?.Invoke();
        }
        if (Viewer is null) return;
        Close();
        Changed?.Invoke();
    }

    void Step()
    {
        if (_stop) return;
        var wanted = _wanted;
        bool allowed = _session.Settings.Current.AllowControl;
        if (Interlocked.Read(ref _endedAt) is > 0 and var t && Environment.TickCount64 - t > Grace.TotalMilliseconds && wanted == _shown) Close();
        if (wanted is null) { Close(); _shown = null; return; }
        if (!allowed && Viewer is not null) { Close(); _session.Send(new ScreenReady(false)); return; }
        if (wanted == _shown) return;

        Close(); // the port is needed again
        _shown = wanted;
        if (!allowed || _session.PeerAddress is not { } from) { _session.Send(new ScreenReady(false)); return; }
        var target = _newTarget(wanted.Width, wanted.Height);
        ScreenViewer v;
        try { v = new(_session.Ports.Screen, wanted.Key, from, wanted.Width, wanted.Height, target); }
        catch { target.Dispose(); throw; }
        v.Ended += () => Interlocked.Exchange(ref _endedAt, Environment.TickCount64);
        Viewer = v;
        _session.Send(new ScreenReady(true));
    }

    void Close()
    {
        Viewer?.Dispose();
        Viewer = null;
        Interlocked.Exchange(ref _endedAt, 0);
    }

    public void Dispose()
    {
        _session.Message -= Got; _session.LinkDown -= Down;
        _session.Settings.Changed -= Wake;
        _stop = true;
        Wake();
        _worker.Join(8000);
    }
}
