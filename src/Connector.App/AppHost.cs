using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Clipboard;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Os;
using Connector.Platform.Remote;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using Connector.Platform.Tabs;

namespace Connector.App;

/// <summary>Owns everything that outlives a page, and the session for the current role.</summary>
public sealed class AppHost
{
    readonly X509Certificate2 _cert;
    readonly string _directory;
    readonly AdminWindowWatcher _admin = new();

    public AppHost(string directory)
    {
        _directory = directory;
        _cert = MachineCertificate.LoadOrCreate(directory);
        Settings = new(new SettingsStore(directory));
        Prompt = new(Settings);
        Updates = new(Settings, directory);
        VirtualSpeaker = new(Settings, directory);
        SecondCable = new(Settings, directory, CableDriver.VacLite);
        if (DisplayDriver.IsInstalled) new VirtualDisplay().Detach(); // left over from a copy that ended badly
        _admin.Changed += OnAdminWindow;
        ApplyAutoStart();
        Settings.Changed += ApplyAutoStart;
    }

    public SettingsService Settings { get; }
    public ElevationPrompt Prompt { get; }
    public ViewModels.UpdateViewModel Updates { get; }
    /// <summary>An admin window is in the way and the user has not been asked yet.</summary>
    public event Action? ElevationWanted;
    public DeviceWatcher Devices { get; } = new();
    public MonitorReader Monitors { get; } = new();
    public PcSession? Pc { get; private set; }
    /// <summary>The link to the second machine beside this one. There whenever <see cref="Pc"/> is, but idle until one is paired.</summary>
    public PcSession? Pc2 { get; private set; }
    public LaptopSession? Laptop { get; private set; }
    public PcInput? Input { get; private set; }
    public SoundSender? Sender { get; private set; }
    public SoundPlayer? Player { get; private set; }
    public ViewModels.VirtualSpeakerViewModel VirtualSpeaker { get; }
    /// <summary>A second virtual cable, for a microphone on a machine whose sound already needs the first.</summary>
    public ViewModels.VirtualSpeakerViewModel SecondCable { get; }
    public MicrophoneSender? MicrophoneOut { get; private set; }
    public MicrophoneReceiver? MicrophoneIn { get; private set; }
    /// <summary>On the PC: the first machine as an extra monitor.</summary>
    public SecondScreen? Screen { get; private set; }
    /// <summary>On the laptop: showing the PC's extra monitor.</summary>
    public ScreenReceiver? ScreenIn { get; private set; }
    /// <summary>There is another picture to show in the whole screen, or none. Raised on any thread.</summary>
    public event Action? PictureChanged;
    /// <summary>On the laptop: letting the PC see and control this machine.</summary>
    public RemoteHost? RemoteIn { get; private set; }
    public RemoteTunnel? Tunnel { get; private set; }
    /// <summary>Somebody at the PC began or stopped controlling this machine. Raised on any thread.</summary>
    public event Action? ControlledChanged;
    /// <summary>Files copied on another machine could not be pasted here. A sentence for the user. Raised on any thread.</summary>
    public event Action<string>? PasteFailed;
    /// <summary>The session is about to end, and with it whatever uses it.</summary>
    public event Action? Stopping;
    LaptopInput? _laptopInput;
    TabSharing? _tabs;
    ClipboardSharing? _clipboard;
    bool _watchdog;
    public Session? Session => (Session?)Pc ?? Laptop;
    /// <summary>Why the session could not start, for the user. Null when all is well.</summary>
    public string? StartError { get; private set; }

    /// <summary>The page to show may have changed: role chosen, paired, or forgotten.</summary>
    public event Action? RouteChanged;
    /// <summary>Connection or switching lock changed. Raised on any thread.</summary>
    public event Action? StatusChanged;

    void OnScreen()
    {
        bool attached = Screen?.IsAttached == true;
        if (Input is { } i) i.FirstIsScreen = attached;
        if (!attached) Program.AfterPowerCut.Cancel();
    }

    /// <summary>A second process gives this machine its sound back if this one dies while the speakers are silenced or the default microphone is ours, and takes the extra monitor away.</summary>
    void StartWatchdog()
    {
        if (_watchdog) return;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, (string[])["--watchdog", Environment.ProcessId.ToString(), .. Program.ProfileArgs]) { UseShellExecute = false });
            _watchdog = true;
        }
        catch (Win32Exception) { } // the state is also on disk for the next start
    }

    (bool, bool)? _autoStart;
    void ApplyAutoStart()
    {
        var wanted = (Settings.Current.StartWithWindows, Settings.Current.RunElevated && Elevation.IsElevated);
        if (wanted == _autoStart || (_autoStart is null && !wanted.StartWithWindows)) { _autoStart ??= wanted; return; }
        _autoStart = wanted;
        bool made = AutoStart.ForThisApp().Apply(wanted.StartWithWindows, wanted.Item2, taskOutOfReach: Settings.Current.LogonTaskMade && !Elevation.IsElevated);
        Settings.Update(s => s with { LogonTaskMade = made });
    }

    void OnAdminWindow(bool active)
    {
        if (Input is { } input) input.AdminWindowActive = active;
        if (RemoteIn is { } remote) remote.AdminWindowActive = active;
        if (_laptopInput is not null) Laptop?.Send(new AdminWindowActive(active));
        bool sharing = (Session?.State == LinkState.Connected || Pc2?.State == LinkState.Connected) && (Pc is null ? Settings.Current.AllowControl : Settings.Current.InputEnabled);
        if (sharing && Prompt.ShouldAsk(active, Elevation.IsElevated, Elevation.UserCanElevate)) ElevationWanted?.Invoke();
    }

    /// <summary>The user is pairing a second machine.</summary>
    public bool AddingSecond { get; private set; }
    public void AddSecond(bool adding) { AddingSecond = adding; RaiseRouteChanged(); }

    /// <summary>For the PC: forgets one of the machines beside it.</summary>
    public void Forget(bool second)
    {
        StopSession(); // the other machine may get another place, so both links start anew
        Settings.Update(s => s.Without(second));
        ApplyRole();
    }

    /// <summary>A phone was paired before the computer. Only the first machine can be more than a speaker.</summary>
    bool PhoneIsInTheWay => Pc?.PeerDevices is { IsSpeakerOnly: true } && Pc2?.PeerDevices is { IsSpeakerOnly: false };
    void MovePhone()
    {
        if (!PhoneIsInTheWay) return;
        StopSession();
        Settings.Update(s => s.Swapped());
        ApplyRole();
    }

    public void SetRole(Role role)
    {
        AddingSecond = false;
        Session?.ForgetPeer();
        Pc2?.ForgetPeer();
        Settings.Update(s => s with { Role = role, Peer = null, Peer2 = null, SoundToSecond = false, ShareMicrophone = false, SecondScreen = false });
        ApplyRole();
    }

    /// <summary>Replaces the running session with one for the saved role.</summary>
    public void ApplyRole()
    {
        StopSession();
        StartError = null;
        var name = Environment.MachineName;
        switch (Settings.Current.Role)
        {
            case Role.Pc:
                Pc = new(Settings, _cert, name, Devices, Ports.Default);
                Pc2 = new(Settings, _cert, name, Devices, Ports.Default) { Second = true };
                try { Input = new(Pc, Monitors, Pc2) { AdminWindowActive = _admin.Active }; }
                catch (Win32Exception) { StartError = "Windows không cho Deskmate dùng chung chuột và bàn phím. Hãy mở lại Deskmate."; }
                Screen = new(Pc, new VirtualDisplay());
                Screen.Attaching += () => { StartWatchdog(); Program.AfterPowerCut.Run(Environment.ProcessPath!, [Program.RestoreArgument, .. Program.ProfileArgs]); };
                Screen.Changed += OnScreen;
                break;
            case Role.Laptop:
                Laptop = new(Settings, _cert, name, Devices, Monitors, Ports.Default);
                _laptopInput = new(Laptop, new InputInjector(() => Monitors.Current));
                ScreenIn = new(Laptop, (w, h) => new SwapChainTarget(w, h));
                ScreenIn.Changed += () => PictureChanged?.Invoke();
                RemoteIn = new(Laptop, new InputInjector(() => Monitors.Current)) { AdminWindowActive = _admin.Active };
                RemoteIn.Changed += () => ControlledChanged?.Invoke();
                Tunnel = new(Laptop, RemoteIn, (kind, port) => TunnelProgram.Command(kind, port, _directory));
                break;
        }
        void Status()
        {
            StatusChanged?.Invoke();
            if (PhoneIsInTheWay) App.OnUi(MovePhone);
        }
        if (Session is { } session)
        {
            session.Changed += Status;
            if (Pc2 is not null) Pc2.Changed += Status;
            Sender = new(session, Pc2);
            Sender.Silencing += StartWatchdog;
            Player = new(session, Sender.OtherStarts, (port, key, from) => new AudioReceiver(port, key, from), Pc2);
            _clipboard = new(session, new WindowsClipboard(), Pc2);
            _clipboard.FilesFailed += t => PasteFailed?.Invoke(t);
            MicrophoneOut = new(session);
            MicrophoneIn = new(session, Pc2);
            MicrophoneIn.Taking += StartWatchdog;
            _tabs = new(session, new BrowserTabs(), Input, Pc2);
            if (Input?.Hook is InputHook hook) hook.VolumeKey = Sender.OnVolumeKey;
        }
        if (Input is { } input) input.Changed += Status;
        try { Session?.Start(); Pc2?.Start(); }
        catch (SocketException) { StartError = "Cổng mạng của Deskmate đang bị phần mềm khác dùng. Hãy tắt phần mềm đó rồi mở lại Deskmate."; }
        RaiseRouteChanged();
        Status();
    }

    /// <summary>Gives input back to the PC and disconnects. Also call it before the app exits.</summary>
    public void StopSession()
    {
        Stopping?.Invoke();
        Tunnel?.Dispose(); Tunnel = null;
        RemoteIn?.Dispose(); RemoteIn = null;
        if (Screen is { } screen) { screen.Dispose(); if (!screen.IsAttached) Program.AfterPowerCut.Cancel(); Screen = null; }
        ScreenIn?.Dispose(); ScreenIn = null;
        _tabs?.Dispose(); _tabs = null;
        Input?.Dispose(); Input = null;
        Sender?.Dispose(); Sender = null;
        Player?.Dispose(); Player = null;
        MicrophoneOut?.Dispose(); MicrophoneOut = null;
        MicrophoneIn?.Dispose(); MicrophoneIn = null;
        _laptopInput?.Dispose(); _laptopInput = null;
        _clipboard?.Dispose(); _clipboard = null;
        Session?.DisposeAsync().AsTask().Wait();
        Pc2?.DisposeAsync().AsTask().Wait();
        Pc = null; Pc2 = null; Laptop = null;
    }

    public void RaiseRouteChanged() => RouteChanged?.Invoke();
}
