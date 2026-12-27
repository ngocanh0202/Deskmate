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
    readonly Session _session;
    readonly SettingsService _settings;
    readonly IMicrophone _microphone;
    readonly AutoResetEvent _wake = new(true);
    readonly Thread _worker;
    volatile bool _stop, _linkChanged;
    /// <summary>The other machine's last answer. Null until it comes.</summary>
    volatile object? _answer;
    volatile AudioFrameSender? _sender;
    IPAddress? _address;
    string? _device;
    long _askedAt;

    public MicrophoneSender(Session session) : this(session, new WindowsMicrophone(session.Settings)) { }
    internal MicrophoneSender(Session session, IMicrophone microphone)
    {
        (_session, _settings, _microphone) = (session, session.Settings, microphone);
        session.Message += Got; session.LinkDown += Down; session.Changed += Wake;
        _settings.Changed += Wake;
        _worker = new(Work) { IsBackground = true, Name = "Microphone sender" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    /// <summary>After a refusal: how long until asking again, because a virtual cable may have been installed.</summary>
    internal TimeSpan AskAgain { get; init; } = TimeSpan.FromSeconds(5);
    public MicrophoneState State { get; private set; }
    /// <summary>How loud the microphone was since the last look, 0 to 100.</summary>
    public double Level => State == MicrophoneState.On ? _sender?.Level.Take() ?? 0 : 0;
    /// <summary>The microphone that is open, as Windows calls it.</summary>
    public string? DeviceName { get; private set; }
    public event Action? Changed;

    void Got(ControlMessage m) { if (m is MicrophoneReady r) { _answer = r.Ok; Wake(); } }
    void Down() { _linkChanged = true; Wake(); }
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
        if (_session.State != LinkState.Connected || _session.PeerAddress is not { } address) { End(); return MicrophoneState.NotConnected; }

        // Offering what is not there would only put silence in the place of the other machine's own microphone.
        if (_microphone.DefaultDevice() is not { } device) { End(); return MicrophoneState.NoMicrophone; }

        bool refused = _answer is false, late = Environment.TickCount64 - _askedAt > AskAgain.TotalMilliseconds;
        if (_sender is null || !address.Equals(_address) || _linkChanged || (_answer is not true && late))
        {
            End(tell: false); // a new offer replaces the one before
            _linkChanged = false;
            var key = RandomNumberGenerator.GetBytes(32);
            _sender = new(new(address, _session.Ports.Microphone), key);
            (_address, _askedAt) = (address, Environment.TickCount64);
            _session.Send(new MicrophoneStart(key));
            return refused ? MicrophoneState.Refused : MicrophoneState.Asking;
        }
        if (_answer is not true) { _microphone.Stop(); return refused ? MicrophoneState.Refused : State == MicrophoneState.Refused ? State : MicrophoneState.Asking; }

        if (!_microphone.Running || device != _device) { _device = device; DeviceName = _microphone.Name(device); _microphone.Start(device, _sender); Task.Run(() => Changed?.Invoke()); }
        return _microphone.Running ? MicrophoneState.On : MicrophoneState.NoMicrophone;
    }

    void End(bool tell = true)
    {
        _microphone.Stop();
        _answer = null;
        if (_sender is null) return;
        _sender.Dispose();
        _sender = null;
        if (tell) _session.Send(new MicrophoneStop());
    }

    public void Dispose()
    {
        _session.Message -= Got; _session.LinkDown -= Down; _session.Changed -= Wake;
        _settings.Changed -= Wake;
        _stop = true;
        _wake.Set();
        _worker.Join(3000);
    }
}
