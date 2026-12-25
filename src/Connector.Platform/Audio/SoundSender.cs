using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Connector.Core;
using Connector.Platform.Sessions;
using Microsoft.Win32;

namespace Connector.Platform.Audio;

/// <summary>
/// Sends this machine's sound to the other one as the settings ask. Both machines have one, but only one sends at a time:
/// otherwise each would send back what it is playing for the other. One worker compares what is wanted with what is
/// running, on every change and twice a second, so lost devices and outside changes repair themselves.
/// </summary>
public sealed class SoundSender : IDisposable
{
    const ushort VkMute = 0xAD, VkDown = 0xAE, VkUp = 0xAF;
    const int VolumeStep = 2, TogetherMs = 3000;

    readonly Session _session;
    readonly IEndpointMute _speakers;
    readonly ILoopbackCapture _capture;
    readonly PcMuteGuard _guard;
    readonly AutoResetEvent _wake = new(true);
    readonly Thread _worker;
    volatile bool _stop, _silent, _linkChanged, _resting;
    long _restUntil;
    long _linkUpAt;
    volatile AudioFrameSender? _sender;
    IPAddress? _other;
    string? _device;

    public SoundSender(Session session) : this(session, new WindowsEndpointMute(), new LoopbackCapture()) { }
    internal SoundSender(Session session, IEndpointMute speakers, ILoopbackCapture capture)
    {
        (_session, _speakers, _capture) = (session, speakers, capture);
        _guard = new(speakers, session.Settings);
        _session.LinkUp += OnLinkUp;
        _session.LinkDown += OnLinkDown;
        _session.Changed += Wake;
        _session.Settings.Changed += Wake;
        SystemEvents.SessionEnding += OnWindowsEnding;
        SystemEvents.SessionEnded += OnWindowsEnded;
        _worker = new(Work) { IsBackground = true, Name = "Sound sender" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    /// <summary>This machine's speakers are about to be silenced for the first time. Raised on the worker.</summary>
    public event Action? Silencing;
    /// <summary>Sound on the other machine is muted with this one's mute key. Lasts until the app restarts.</summary>
    public bool Muted { get; private set; }
    public bool IsSending => _sender is not null;
    /// <summary>False while sending when nothing is being played on this machine's default speaker.</summary>
    public bool HearsSound => _sender?.HearsSound == true;
    public event Action? Changed;

    void Wake() => _wake.Set();
    // A new connection needs a new AudioStart, even if the old one dropped and came back between two checks.
    void OnLinkDown() { _linkChanged = true; Wake(); }

    void OnLinkUp() => Interlocked.Exchange(ref _linkUpAt, Environment.TickCount64);

    /// <summary>The other machine wants to play its sound here. The later choice wins, so this machine stops sending its own.
    /// When both start at once, because both were set while apart, the PC goes on and the laptop stops.</summary>
    /// <returns>False when its sound must not be played.</returns>
    public bool OtherStarts()
    {
        if (_session.Settings.Current.SoundTarget == SoundTarget.Here) return true;
        bool together = Environment.TickCount64 - Interlocked.Read(ref _linkUpAt) < TogetherMs;
        if (together && _session is PcSession && _session.PeerDevices is { Speakers.Count: > 0 } && _speakers.DefaultDeviceId() is not null) return false;
        _session.Settings.Update(s => s with { SoundTarget = SoundTarget.Here });
        return true;
    }

    void Work()
    {
        while (!_stop)
        {
            // Whatever goes wrong, this machine keeps its sound and the next round tries again.
            bool rest = Environment.TickCount64 < Interlocked.Read(ref _restUntil);
            if (rest || !Try(Step)) { Try(StopSending); Try(Speak); }
            _resting = rest;
            _wake.WaitOne(500);
        }
        Try(StopSending);
        Try(Speak);
    }

    static bool Try(Action a)
    {
        try { a(); return true; }
        catch (Exception e) { Trace.TraceError("Sound sender: " + e); return false; }
    }

    void Step()
    {
        var s = _session.Settings.Current;
        var other = _session.State == LinkState.Connected && _session.PeerDevices is { Speakers.Count: > 0 } ? _session.PeerAddress : null;
        var device = _speakers.DefaultDeviceId();
        if (s.SoundTarget == SoundTarget.Here || other is null || device is null) { StopSending(); Speak(); return; }

        if (_sender is null || !other.Equals(_other) || _linkChanged)
        {
            StopSending();
            _linkChanged = false;
            var key = RandomNumberGenerator.GetBytes(32);
            _sender = new(new(other, _session.Ports.Audio), key);
            _other = other;
            _session.Send(new AudioStart(key));
            Task.Run(() => Changed?.Invoke());
        }
        _sender.VolumePercent = s.OtherVolume;
        _sender.Muted = Muted;
        if (!_capture.Running || device != _device) { _device = device; _capture.Start(device, _sender); }

        // Only silence this machine once its sound is really on the way.
        if (s.SoundTarget != SoundTarget.Other || !_capture.Running) { Speak(); return; }
        if (_speakers.IsVirtual(device)) { _guard.Release(); _silent = true; return; }
        if (!_silent) Silencing?.Invoke();
        _silent = true;
        _guard.Engage();
    }

    void Speak() { _silent = false; _guard.Release(); }

    void StopSending()
    {
        if (_sender is null) return;
        _capture.Stop();
        _sender.Dispose();
        _sender = null;
        _session.Send(new AudioStop());
        Task.Run(() => Changed?.Invoke());
    }

    /// <summary>For the keyboard hook, so it returns at once.</summary>
    /// <returns>True when the key now controls the other machine's sound and Windows must not see it.</returns>
    public bool OnVolumeKey(ushort vk)
    {
        if (!_silent) return false;
        if (vk == VkMute) Muted = !Muted;
        else
        {
            if (vk == VkUp) Muted = false;
            int step = vk == VkDown ? -VolumeStep : VolumeStep;
            Task.Run(() => _session.Settings.Update(s => s with { OtherVolume = Math.Clamp(s.OtherVolume + step, 0, 100) }));
        }
        Wake();
        Task.Run(() => Changed?.Invoke());
        return true;
    }

    // Windows remembers the mute across a restart, when nothing may be running to undo it.
    // The user or another program can still cancel, and nobody tells us, so this only pauses.
    void OnWindowsEnding(object s, SessionEndingEventArgs e) => PauseFor(TimeSpan.FromMinutes(1));
    void OnWindowsEnded(object s, SessionEndedEventArgs e) => Shut();

    /// <summary>Gives this machine its sound back for a while. Returns once that is done.</summary>
    internal void PauseFor(TimeSpan time)
    {
        _resting = false;
        Interlocked.Exchange(ref _restUntil, Environment.TickCount64 + (long)time.TotalMilliseconds);
        Wake();
        SpinWait.SpinUntil(() => _resting || _stop, 3000);
    }

    void Shut()
    {
        _stop = true;
        _wake.Set();
        _worker.Join(3000);
    }

    public void Dispose()
    {
        _session.LinkUp -= OnLinkUp;
        _session.LinkDown -= OnLinkDown;
        _session.Changed -= Wake;
        _session.Settings.Changed -= Wake;
        SystemEvents.SessionEnding -= OnWindowsEnding;
        SystemEvents.SessionEnded -= OnWindowsEnded;
        Shut();
    }
}
