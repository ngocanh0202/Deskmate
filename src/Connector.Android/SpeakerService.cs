using System.Net.Sockets;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Net;
using Connector.Platform.Sessions;

namespace Connector.Android;

/// <summary>Holds the connection to the PC and plays its sound, with the screen off too. Ends when the user says so.</summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public sealed class SpeakerService : Service
{
    const string Channel = "speaker", StopAction = "stop";
    const int NotificationId = 1;
    /// <summary>The PC tries again within seconds, and asks the whole network if this phone has another address now. A sleeping phone would miss both.</summary>
    const long AwakeAfterLossMs = 120_000;

    PhoneSpeaker? _speaker;
    SpeakerFocus _focus = null!;
    WifiManager.MulticastLock _heard = null!;
    NetworkWatcher? _networks;
    readonly Handler _ui = new(Looper.MainLooper!);
    bool _wasConnected;
    PowerManager.WakeLock _awake = null!;
    WifiManager.WifiLock _wifi = null!;
    string? _shown;

    /// <summary>Null while it is not running.</summary>
    public static SpeakerService? Current { get; private set; }
    /// <summary>Anything to show changed, or the service came or went. Raised on any thread.</summary>
    public static event Action? Changed;

    public LaptopSession Session { get; private set; } = null!;
    public SoundPlayer Player { get; private set; } = null!;
    public SettingsService Settings { get; private set; } = null!;
    /// <summary>Why it cannot work, for the user.</summary>
    public string? Error { get; private set; }
    /// <summary>A PC that wants to pair. The user has to compare the code.</summary>
    public PairingSession? Pairing { get; private set; }
    public bool Yielded => Player.IsReceiving && _focus.Yielded;
    public void TakeBack() => _focus.TakeBack();
    /// <summary>The user stopped it, so opening the screen again does not start it.</summary>
    public static bool Stopped { get; set; }
    /// <summary>0 to 100, since the last look.</summary>
    public double Level => Player.IsReceiving ? _speaker?.Level.Take() ?? 0 : 0;

    /// <summary>Also while it is not running.</summary>
    public static SettingsService SettingsOf(Context c) => Current?.Settings ?? new(new SettingsStore(c.NoBackupFilesDir!.AbsolutePath));
    static ISharedPreferences Notes(Context c) => c.GetSharedPreferences("app", FileCreationMode.Private)!;
    static void Note(Context c, bool on) => Notes(c).Edit()!.PutBoolean("on", on)!.Apply();
    /// <summary>It was running, for a PC, when the app was last ended by something other than the user.</summary>
    public static bool WasOn(Context c) => Notes(c).GetBoolean("on", false) && SettingsOf(c).Current.Peer is not null;
    /// <summary>The user wants it to end.</summary>
    public static void Stop(Context c) { Stopped = true; Note(c, false); c.StopService(new Intent(c, typeof(SpeakerService))); }

    public static void Start(Context c) { Stopped = false; c.StartForegroundService(new Intent(c, typeof(SpeakerService))); }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        var power = (PowerManager)GetSystemService(PowerService)!;
        _awake = power.NewWakeLock(WakeLockFlags.Partial, "Deskmate:speaker")!;
        _awake.SetReferenceCounted(false);
        var wifi = (WifiManager)ApplicationContext!.GetSystemService(WifiService)!;
        _wifi = wifi.CreateWifiLock(OperatingSystem.IsAndroidVersionAtLeast(34) ? global::Android.Net.WifiMode.FullLowLatency : global::Android.Net.WifiMode.FullHighPerf, "Deskmate:speaker")!;
        _wifi.SetReferenceCounted(false);
        _heard = wifi.CreateMulticastLock("Deskmate:speaker")!;
        _heard.SetReferenceCounted(false);
        _focus = new(this, Refresh);

        var folder = NoBackupFilesDir!.AbsolutePath;
        Settings = new(new SettingsStore(folder));
        if (Settings.Current.Role != Role.Laptop) Settings.Update(s => s with { Role = Role.Laptop, AllowControl = false });
        var phone = new Phone();
        Session = new(Settings, MachineCertificate.LoadOrCreate(folder), Phone.Name(this), phone, phone, Ports.Default) { Wired = () => [] };
        Session.LinkUp += () => Session.Send(new ControlAllowed(false)); // there is nothing here to control
        Session.Message += Decline;
        Session.PairingStarted += OnPairing;
        Player = new(Session, (_, _) => true, (port, key, from) => _speaker = new PhoneSpeaker(this, _focus, port, key, from));
        Session.Changed += Refresh;
        Player.Changed += Refresh;
        Settings.Changed += Refresh;
        Current = this;
        Note(this, true);
        _networks = new(this, () => _ui.Post(() => { if (Current == this && Session.State != LinkState.Connected) StayReachable(); }));
        try { Session.Start(); }
        catch (SocketException) { Error = "Cổng mạng của Deskmate đang bị ứng dụng khác dùng. Hãy khởi động lại điện thoại rồi thử lại."; }
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopAction) { Stop(this); return StartCommandResult.NotSticky; }
        try { StartForeground(NotificationId, Notification(), ForegroundService.TypeMediaPlayback); }
        catch (Java.Lang.IllegalStateException) { StopSelf(); return StartCommandResult.NotSticky; } // brought back by Android at a time when it is not allowed to run
        Refresh();
        return StartCommandResult.Sticky;
    }

    /// <summary>What a computer could do beside the PC, and a phone cannot.</summary>
    void Decline(ControlMessage m)
    {
        ControlMessage? no = m switch
        {
            ScreenStart => new ScreenReady(false),
            MicrophoneStart => new MicrophoneReady(false),
            TabOpen => new TabOpened(false),
            _ => null,
        };
        if (no is not null) Session.Send(no);
    }

    async void OnPairing(PairingSession p)
    {
        Pairing = p;
        Refresh();
        try { await p.PeerRejected.ConfigureAwait(false); } catch (System.OperationCanceledException) { }
        if (Pairing == p) { Pairing = null; Refresh(); }
    }

    /// <returns>True once both sides agreed.</returns>
    public async Task<bool> AnswerAsync(PairingSession p, bool same)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            return await Session.ConfirmPairAsync(p, same, limit.Token).ConfigureAwait(false);
        }
        catch (System.OperationCanceledException) { return false; }
        finally { if (Pairing == p) Pairing = null; Refresh(); }
    }

    /// <summary>In a few words, for the notification and the screen.</summary>
    public string Status
    {
        get
        {
            var pc = Session.PeerName;
            return Error ?? (pc is null ? "Chưa ghép với PC nào" : Session.State switch
            {
                LinkState.Connected when Yielded => "Đang nhường loa cho ứng dụng khác",
                LinkState.Connected when Player.IsReceiving => $"Đang làm loa cho {pc}",
                LinkState.Connected => $"Đã kết nối với {pc}",
                LinkState.VersionMismatch => $"{pc} dùng phiên bản Deskmate khác. Hãy cập nhật cả hai.",
                _ => $"Đang chờ {pc}",
            });
        }
    }

    void Refresh()
    {
        _ui.Post(() =>
        {
            if (Current != this) return;
            bool connected = Session.State == LinkState.Connected;
            if (connected != _wasConnected)
            {
                _wasConnected = connected;
                if (connected) { _awake.Acquire(); _wifi.Acquire(); StopListening(); }
                else { _wifi.Release(); StayReachable(); }
            }
            if (Status != _shown) ((NotificationManager)GetSystemService(NotificationService)!).Notify(NotificationId, Notification());
        });
        Changed?.Invoke();
    }

    /// <summary>For a while, so that the PC can find this phone with the screen off.</summary>
    void StayReachable()
    {
        _awake.Acquire(AwakeAfterLossMs);
        _heard.Acquire();
        _enough ??= new(StopListening);
        _ui.RemoveCallbacks(_enough);
        _ui.PostDelayed(_enough, AwakeAfterLossMs);
    }
    Java.Lang.Runnable? _enough;
    void StopListening() { if (_enough is not null) _ui.RemoveCallbacks(_enough); if (_heard.IsHeld) _heard.Release(); }

    sealed class NetworkWatcher : global::Android.Net.ConnectivityManager.NetworkCallback
    {
        readonly global::Android.Net.ConnectivityManager _all;
        readonly Action _changed;
        public NetworkWatcher(Context c, Action changed)
        {
            _changed = changed;
            _all = (global::Android.Net.ConnectivityManager)c.GetSystemService(ConnectivityService)!;
            _all.RegisterDefaultNetworkCallback(this);
        }
        public override void OnLinkPropertiesChanged(global::Android.Net.Network network, global::Android.Net.LinkProperties linkProperties) => _changed();
        public void End() => _all.UnregisterNetworkCallback(this);
    }

    Notification Notification()
    {
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        manager.CreateNotificationChannel(new NotificationChannel(Channel, "Loa cho PC", NotificationImportance.Low));
        _shown = Status;
        var open = PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)).SetFlags(ActivityFlags.SingleTop), PendingIntentFlags.Immutable);
        var stop = PendingIntent.GetService(this, 1, new Intent(this, typeof(SpeakerService)).SetAction(StopAction), PendingIntentFlags.Immutable);
        return new Notification.Builder(this, Channel).SetSmallIcon(Resource.Drawable.ic_speaker)!.SetContentTitle("Deskmate")!.SetContentText(_shown)!
            .SetContentIntent(open)!.SetOngoing(true)!.AddAction(new Notification.Action.Builder(null, "Dừng", stop).Build())!.Build()!;
    }

    public override void OnDestroy()
    {
        Current = null;
        _networks?.End();
        StopListening();
        Session.Changed -= Refresh;
        Player.Changed -= Refresh;
        Settings.Changed -= Refresh;
        Pairing?.Dispose();
        Player.Dispose();
        // Closing the connection waits for the network, which Android forbids here.
        Task.Run(async () => await Session.DisposeAsync()).Wait(3000);
        if (_wifi.IsHeld) _wifi.Release();
        if (_awake.IsHeld) _awake.Release();
        Changed?.Invoke();
        base.OnDestroy();
    }
}
