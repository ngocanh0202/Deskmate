using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

public enum MicrophoneState
{
    Off, NotConnected, Asking,
    /// <summary>The other machine has nowhere to put it.</summary>
    Refused,
    /// <summary>This machine has no microphone, or Windows does not let programs use it.</summary>
    NoMicrophone,
    On,
}

/// <summary>Sends this machine's microphone to the machine it is connected to while the user wants that. The microphone is only opened once the other machine is ready.</summary>
public sealed class MicrophoneSender : IDisposable
{
    readonly Session[] _sessions;
    readonly SettingsService _settings;
    readonly IMicrophone _microphone;
    readonly List<Action> _unsubscribe = [];
    readonly AutoResetEvent _wake = new(true);
    readonly Thread _worker;
    volatile bool _stop, _linkChanged;
    volatile Session? _to;
    /// <summary>The other machine's last answer. Null until it comes.</summary>
    volatile object? _answer;
    AudioFrameSender? _sender;
    IPAddress? _address;
    string? _device;
    long _askedAt;

    public MicrophoneSender(Session session, Session? second = null) : this(session, new WindowsMicrophone(), second) { }
    internal MicrophoneSender(Session session, IMicrophone microphone, Session? second = null)
    {
        (_settings, _microphone) = (session.Settings, microphone);
        _sessions = second is null ? [session] : [session, second];
        foreach (var s in _sessions)
        {
            void Got(ControlMessage m) { if (m is MicrophoneReady r && s == _to) { _answer = r.Ok; Wake(); } }
            void Down() { if (s == _to) _linkChanged = true; Wake(); }
            s.Message += Got; s.LinkDown += Down; s.Changed += Wake;
            _unsubscribe.Add(() => { s.Message -= Got; s.LinkDown -= Down; s.Changed -= Wake; });
        }
        _settings.Changed += Wake;
        _worker = new(Work) { IsBackground = true, Name = "Microphone sender" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    /// <summary>After a refusal: how long until asking again, because a virtual cable may have been installed.</summary>
    internal TimeSpan AskAgain { get; init; } = TimeSpan.FromSeconds(5);
    public MicrophoneState State { get; private set; }
    public event Action? Changed;

    void Wake() => _wake.Set();

    void Work()
    {
        while (!_stop)
        {
            MicrophoneState state;
            try { state = Step(); }
            catch (Exception e) { Trace.TraceError("Microphone sender: " + e); End(); state = MicrophoneState.NoMicrophone; }
            if (state != State) { State = state; Task.Run(() => Changed?.Invoke()); }
            _wake.WaitOne(1000);
        }
        End();
    }

    MicrophoneState Step()
    {
        if (!_settings.Current.ShareMicrophone) { End(); return MicrophoneState.Off; }
        var target = _sessions.FirstOrDefault(s => s.State == LinkState.Connected && s.PeerAddress is not null);
        if (target?.PeerAddress is not { } address) { End(); return MicrophoneState.NotConnected; }

        bool refused = _answer is false, late = Environment.TickCount64 - _askedAt > AskAgain.TotalMilliseconds;
        if (_sender is null || target != _to || !address.Equals(_address) || _linkChanged || (_answer is not true && late))
        {
            End(tell: target != _to); // a new offer replaces the one before
            _linkChanged = false;
            var key = RandomNumberGenerator.GetBytes(32);
            _sender = new(new(address, target.Ports.Microphone), key);
            (_to, _address, _askedAt) = (target, address, Environment.TickCount64);
            target.Send(new MicrophoneStart(key));
            return refused ? MicrophoneState.Refused : MicrophoneState.Asking;
        }
        if (_answer is not true) { _microphone.Stop(); return refused ? MicrophoneState.Refused : State == MicrophoneState.Refused ? State : MicrophoneState.Asking; }

        var device = _microphone.DefaultDevice();
        if (device is null) { _microphone.Stop(); return MicrophoneState.NoMicrophone; }
        if (!_microphone.Running || device != _device) { _device = device; _microphone.Start(device, _sender); }
        return _microphone.Running ? MicrophoneState.On : MicrophoneState.NoMicrophone;
    }

    void End(bool tell = true)
    {
        _microphone.Stop();
        _answer = null;
        if (_sender is null) return;
        _sender.Dispose();
        _sender = null;
        if (tell) _to?.Send(new MicrophoneStop());
        _to = null;
    }

    public void Dispose()
    {
        foreach (var u in _unsubscribe) u();
        _settings.Changed -= Wake;
        _stop = true;
        _wake.Set();
        _worker.Join(3000);
    }
}
