using System.Diagnostics;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using SharpGen.Runtime;

namespace Connector.Platform.Remote;

/// <summary>Hidden: it is locked or asks for an admin. Refused: it is there, but remote control is switched off. In every state but Showing and Hidden it keeps trying.</summary>
public enum RemoteState { Connecting, Showing, Hidden, Refused, VersionMismatch, Unreachable }

/// <summary>On the PC: shows a laptop's screen and sends it input, until disposed of. Comes back by itself when the connection breaks.</summary>
public sealed class RemoteViewer : IDisposable
{
    readonly PcSession _session;
    readonly Func<int, int, IPictureTarget> _newTarget;
    readonly CancellationTokenSource _stop = new();
    readonly Lock _gate = new();
    readonly Task _running;
    RemoteLink? _link;
    VideoDecoder? _decoder;
    bool _lost;

    /// <param name="newTarget">Makes the place for pictures of a size. This disposes of it.</param>
    public RemoteViewer(PcSession session, Func<int, int, IPictureTarget> newTarget)
    {
        (_session, _newTarget) = (session, newTarget);
        _running = Task.Run(Run);
    }

    internal TimeSpan Retry { get; init; } = TimeSpan.FromSeconds(3);

    public RemoteState State { get; private set; }
    /// <summary>On the same network.</summary>
    public bool IsDirect { get; private set; }
    /// <summary>Where the pictures are. Null until there was one, and it stays when the connection breaks.</summary>
    public IPictureTarget? Target { get; private set; }
    /// <summary>There, an admin's window is in front, which takes no input from Deskmate.</summary>
    public bool AdminWindowActive { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>The state or the target changed. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>Only lets go of keys and buttons unless its screen can be seen.</summary>
    /// <param name="m">Positions are in pixels of the picture.</param>
    public void Send(InputMessage m) { lock (_gate) if (State == RemoteState.Showing || m is ReleaseAll or KeyMsg { Down: false } or MouseButtonMsg { Down: false }) _link?.Send(m); }

    void Set(RemoteState s) { if (_stop.IsCancellationRequested || State == s) return; State = s; Changed?.Invoke(); }

    async Task Run()
    {
        var ct = _stop.Token;
        try
        {
            while (true)
            {
                try
                {
                    using var link = await _session.OpenRemoteAsync(ct).ConfigureAwait(false);
                    bool seen = await Live(link, ct).ConfigureAwait(false);
                    Set(seen ? RemoteState.Connecting : RemoteState.Refused);
                }
                catch (VersionMismatchException) { Set(RemoteState.VersionMismatch); }
                catch (IOException e) { Trace.TraceInformation("Remote control: " + e.Message); Set(RemoteState.Unreachable); }
                catch (Exception e) when (e is not OperationCanceledException) { Trace.TraceWarning("Remote control: " + e); Set(RemoteState.Unreachable); }
                await Task.Delay(Retry, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <returns>False if it closed without a word, which means that it is switched off there.</returns>
    async Task<bool> Live(RemoteLink link, CancellationToken ct)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool spoke = false;
        link.Received += m => { spoke = true; if (!ct.IsCancellationRequested) Receive(m); };
        link.Picture += p => Show(link, p);
        link.Closed += () => closed.TrySetResult();
        IsDirect = link.IsDirect;
        lock (_gate) _link = link;
        link.Start();
        try { await closed.Task.WaitAsync(ct).ConfigureAwait(false); }
        finally
        {
            lock (_gate) _link = null;
            link.Dispose();
            await link.Finished.ConfigureAwait(false); // nothing is decoded any more
            _decoder?.Dispose();
            _decoder = null;
        }
        return spoke;
    }

    void Receive(ControlMessage m)
    {
        if (m is RemoteScreen s)
        {
            _decoder?.Dispose();
            _decoder = null;
            if (Target is not { } t || (s.Width, s.Height) != (Width, Height) || IsGone(t)) NewTarget(s.Width, s.Height);
            _lost = false;
        }
        else if (m is AdminWindowActive a) { AdminWindowActive = a.Active; Changed?.Invoke(); }
        else if (m is ScreenReady { Ok: false }) Set(RemoteState.Hidden);
        else if (m is ScreenReady && State == RemoteState.Hidden) Set(_decoder is null ? RemoteState.Connecting : RemoteState.Showing); // the next picture says the rest
    }

    static bool IsGone(IPictureTarget t) => t.Gpu.Device.DeviceRemovedReason.Failure;

    void NewTarget(int width, int height)
    {
        var old = Target;
        (Width, Height) = (width, height);
        Target = _newTarget(width, height);
        Changed?.Invoke();
        old?.Dispose();
    }

    void Show(RemoteLink link, byte[] picture)
    {
        if (Target is not { } target || _stop.IsCancellationRequested) return;
        if (!_lost || VideoEncoder.IsKeyFrame(picture))
            try
            {
                _lost = false;
                _decoder ??= new(target.Gpu, Width, Height);
                if (_decoder.Decode(picture, target.Picture)) { target.Show(); if (State != RemoteState.Hidden) Set(RemoteState.Showing); }
            }
            catch (SharpGenException e)
            {
                Trace.TraceWarning("A picture could not be decoded: " + e.Message);
                _decoder?.Dispose();
                _decoder = null;
                _lost = true;
                if (IsGone(target)) NewTarget(Width, Height); // the graphics card was reset, or has a new driver
            }
        link.Send(new ScreenReady(!_lost));
    }

    public void Dispose()
    {
        Send(new ReleaseAll());
        _stop.Cancel();
        _running.Wait(5000);
        Target?.Dispose();
    }
}
