using System.ComponentModel;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>One line in the device list. In use means Deskmate shares it between the two machines.</summary>
public sealed record DeviceLine(string Glyph, string Name, bool InUse)
{
    public string State => InUse ? "Đang dùng" : "";
}

/// <summary>What the PC and laptop pages share. Every value is read from the settings or the session,
/// so any change there simply refreshes all bindings.</summary>
public abstract class SessionViewModel : INotifyPropertyChanged, IDisposable
{
    protected const string MouseGlyph = "\uE962", KeyboardGlyph = "\uE92E", SpeakerGlyph = "\uE767";
    readonly Session _session;
    readonly SoundSender? _sender = App.Host.Sender;
    readonly SoundPlayer? _player = App.Host.Player;
    bool _disposed;

    protected SessionViewModel(Session session)
    {
        _session = session;
        _session.Changed += Refresh;
        Settings.Changed += Refresh;
        App.Host.Devices.Changed += Refresh;
        if (_sender is not null) _sender.Changed += Refresh;
        if (_player is not null) _player.Changed += Refresh;
    }

    protected static SettingsService Settings => App.Host.Settings;
    protected static AppSettings S => Settings.Current;
    protected bool Connected => _session.State == LinkState.Connected;

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Refresh() => App.OnUi(() => { if (!_disposed) PropertyChanged?.Invoke(this, new(string.Empty)); });

    public string PeerName => S.Peer?.Name ?? "";
    public bool IsConnected => Connected;
    public string StateText => Describe(_session);
    protected static string Describe(Session session) => session.State switch
    {
        LinkState.Connected when session is PcSession { IsWired: true } => "Đã kết nối (máy kia cắm dây mạng)",
        LinkState.Connected => "Đã kết nối",
        LinkState.Searching => "Đang tìm…",
        LinkState.VersionMismatch => "Khác phiên bản",
        LinkState.Unreachable => "Không tìm thấy",
        _ => "Đã ngắt",
    };
    protected virtual LinkState ProblemState => _session.State;
    public bool HasProblem => App.Host.StartError is not null || ProblemState is LinkState.VersionMismatch or LinkState.Unreachable;
    public string ProblemText => App.Host.StartError ?? ProblemState switch
    {
        LinkState.VersionMismatch => "Hai máy đang dùng hai phiên bản Deskmate khác nhau. Hãy cài cùng một phiên bản trên cả hai máy.",
        LinkState.Unreachable => "Kiểm tra máy kia đã mở Deskmate và cùng mạng Wi-Fi chưa, và tường lửa có cho phép Deskmate không.",
        _ => "",
    };

    public DeviceLine[] OwnDevices => Lines(App.Host.Devices.Current, SharesOwnInput, App.Host.Player?.IsReceiving == true);
    public DeviceLine[] PeerDevices => DevicesOf(_session);
    protected static DeviceLine[] DevicesOf(Session s) => s.PeerDevices is { } d ? Lines(d, false, App.Host.Sender is { IsSending: true } o && o.Target == s) : [];
    public bool HasPeerDevices => _session.PeerDevices is not null;

    protected virtual bool SharesOwnInput => false;
    static DeviceLine[] Lines(DeviceSnapshot d, bool inputInUse, bool speakerInUse) =>
    [
        .. d.Mice.Select(n => new DeviceLine(MouseGlyph, n, inputInUse)),
        .. d.Keyboards.Select(n => new DeviceLine(KeyboardGlyph, n, inputInUse)),
        .. d.Speakers.Select(n => new DeviceLine(SpeakerGlyph, n, speakerInUse)),
    ];

    /// <summary>-1 comes from the control while it is being built or taken down.</summary>
    public int ThemeIndex { get => (int)S.Theme; set { if (value >= 0) Settings.Update(s => s with { Theme = (AppTheme)value }); } }
    public bool ShareClipboard { get => S.ShareClipboard; set => Settings.Update(s => s with { ShareClipboard = value }); }
    public bool ShareTabs { get => S.ShareTabs; set => Settings.Update(s => s with { ShareTabs = value }); }
    public bool StartWithWindows { get => S.StartWithWindows; set => Settings.Update(s => s with { StartWithWindows = value }); }
    public bool CanRunElevated => Elevation.UserCanElevate || Elevation.IsElevated;
    public bool RunElevated
    {
        get => S.RunElevated;
        set
        {
            if (value == S.RunElevated) return;
            if (!value || Elevation.IsElevated) Settings.Update(s => s with { RunElevated = value });
            else if (!App.RestartElevated()) Refresh(); // said no: put the switch back
        }
    }

    public void ForgetPeer() { _session.ForgetPeer(); App.Host.RaiseRouteChanged(); }

    public virtual void Dispose()
    {
        _disposed = true;
        _session.Changed -= Refresh;
        Settings.Changed -= Refresh;
        App.Host.Devices.Changed -= Refresh;
        if (_sender is not null) _sender.Changed -= Refresh;
        if (_player is not null) _player.Changed -= Refresh;
    }
}
