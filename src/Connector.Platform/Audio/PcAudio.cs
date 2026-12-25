using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Connector.Core;
using Connector.Platform.Sessions;
using Microsoft.Win32;

namespace Connector.Platform.Audio;

/// <summary>
/// Sends the PC's sound to the laptop as the settings ask. One worker compares what is wanted with what is
/// running, on every change and twice a second, so lost devices and outside changes repair themselves.
/// </summary>
public sealed class PcAudio : IDisposable
{
    const ushort VkMute = 0xAD, VkDown = 0xAE, VkUp = 0xAF;
    const int VolumeStep = 2;

    readonly PcSession _session;
    readonly IEndpointMute _speakers;
    readonly ILoopbackCapture _capture;
    readonly PcMuteGuard _guard;
    readonly AutoResetEvent _wake = new(true);
    readonly Thread _worker;
    volatile bool _stop, _pcSilent, _linkChanged, _resting;
    long _restUntil;
    AudioFrameSender? _sender;
    IPAddress? _laptop;
    string? _device;

    public PcAudio(PcSession session) : this(session, new WindowsEndpointMute(), new LoopbackCapture()) { }
    internal PcAudio(PcSession session, IEndpointMute speakers, ILoopbackCapture capture)
    {
        (_session, _speakers, _capture) = (session, speakers, capture);
        _guard = new(speakers, session.Settings);
        _session.LinkDown += OnLinkDown;
        _session.Changed += Wake;
        _session.Settings.Changed += Wake;
        SystemEvents.SessionEnding += OnWindowsEnding;
        SystemEvents.SessionEnded += OnWindowsEnded;
        _worker = new(Work) { IsBackground = true, Name = "PC audio" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    /// <summary>The PC's speakers are about to be silenced for the first time. Raised on the worker.</summary>
    public event Action? Silencing;
    /// <summary>Sound on the laptop is muted with the PC's mute key. Lasts until the app restarts.</summary>
    public bool Muted { get; private set; }
    public event Action? Changed;

    void Wake() => _wake.Set();
    // A new connection needs a new AudioStart, even if the old one dropped and came back between two checks.
    void OnLinkDown() { _linkChanged = true; Wake(); }

    void Work()
    {
        while (!_stop)
        {
            // Whatever goes wrong, the PC keeps its sound and the next round tries again.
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
        catch (Exception e) { Trace.TraceError("PC audio: " + e); return false; }
    }

    void Step()
    {
        var s = _session.Settings.Current;
        var laptop = _session.State == LinkState.Connected && _session.PeerDevices is { Speakers.Count: > 0 } ? _session.PeerAddress : null;
        var device = _speakers.DefaultDeviceId();
        if (s.AudioTarget == AudioTarget.Pc || laptop is null || device is null) { StopSending(); Speak(); return; }

        if (_sender is null || !laptop.Equals(_laptop) || _linkChanged)
        {
            StopSending();
            _linkChanged = false;
            var key = RandomNumberGenerator.GetBytes(32);
            _sender = new(new(laptop, _session.Ports.Audio), key);
            _laptop = laptop;
            _session.Send(new AudioStart(key));
        }
        _sender.VolumePercent = s.LaptopVolume;
        _sender.Muted = Muted;
        if (!_capture.Running || device != _device) { _device = device; _capture.Start(device, _sender); }

        // Only silence the PC once its sound is really on the way to the laptop.
        if (s.AudioTarget != AudioTarget.Laptop || !_capture.Running) { Speak(); return; }
        if (!_pcSilent) Silencing?.Invoke();
        _pcSilent = true;
        _guard.Engage();
    }

    void Speak() { _pcSilent = false; _guard.Release(); }

    void StopSending()
    {
        if (_sender is null) return;
        _capture.Stop();
        _sender.Dispose();
        _sender = null;
        _session.Send(new AudioStop());
    }

    /// <summary>For the keyboard hook, so it returns at once.</summary>
    /// <returns>True when the key now controls the laptop's sound and Windows must not see it.</returns>
    public bool OnVolumeKey(ushort vk)
    {
        if (!_pcSilent) return false;
        if (vk == VkMute) Muted = !Muted;
        else
        {
            if (vk == VkUp) Muted = false;
            int step = vk == VkDown ? -VolumeStep : VolumeStep;
            Task.Run(() => _session.Settings.Update(s => s with { LaptopVolume = Math.Clamp(s.LaptopVolume + step, 0, 100) }));
        }
        Wake();
        Task.Run(() => Changed?.Invoke());
        return true;
    }

    // Windows remembers the mute across a restart, when nothing may be running to undo it.
    // The user or another program can still cancel, and nobody tells us, so this only pauses.
    void OnWindowsEnding(object s, SessionEndingEventArgs e) => PauseFor(TimeSpan.FromMinutes(1));
    void OnWindowsEnded(object s, SessionEndedEventArgs e) => Shut();

    /// <summary>Gives the PC its sound back for a while. Returns once that is done.</summary>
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
        _session.LinkDown -= OnLinkDown;
        _session.Changed -= Wake;
        _session.Settings.Changed -= Wake;
        SystemEvents.SessionEnding -= OnWindowsEnding;
        SystemEvents.SessionEnded -= OnWindowsEnded;
        Shut();
    }
}
