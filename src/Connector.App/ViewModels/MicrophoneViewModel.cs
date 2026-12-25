using System.ComponentModel;
using Connector.Platform.Audio;

namespace Connector.App.ViewModels;

/// <summary>The microphone card, the same on both machines.</summary>
public sealed class MicrophoneViewModel : INotifyPropertyChanged, IDisposable
{
    readonly MicrophoneSender? _out = App.Host.MicrophoneOut;
    readonly MicrophoneReceiver? _in = App.Host.MicrophoneIn;
    readonly Timer _timer; // the free cable can change without an event
    volatile string? _incoming;
    bool _disposed;

    public MicrophoneViewModel()
    {
        if (_out is not null) _out.Changed += Refresh;
        if (_in is not null) _in.Changed += Look;
        App.Host.Settings.Changed += Refresh;
        First.PropertyChanged += OnCable; Second.PropertyChanged += OnCable;
        _timer = new(_ => Look(), null, 0, 3000);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Refresh() => App.OnUi(() => { if (!_disposed) PropertyChanged?.Invoke(this, new(string.Empty)); });
    void OnCable(object? s, PropertyChangedEventArgs e) => Refresh();
    void Look()
    {
        var (name, needs) = (_in?.Microphone, _in?.NeedsCable == true);
        if (name == _incoming && needs == NeedsCable) return;
        (_incoming, NeedsCable) = (name, needs);
        Refresh();
    }

    static VirtualSpeakerViewModel First => App.Host.VirtualSpeaker;
    static VirtualSpeakerViewModel Second => App.Host.SecondCable;
    /// <summary>The one to install next, or to remove.</summary>
    public VirtualSpeakerViewModel Cable => First.Installed || First.IsBusy ? Second : First;
    public bool IsSecond => Cable == Second;

    public bool Share { get => App.Host.Settings.Current.ShareMicrophone; set => App.Host.Settings.Update(s => s with { ShareMicrophone = value }); }
    public string SendingText => _out?.State switch
    {
        MicrophoneState.NotConnected => "Chưa kết nối với máy kia.",
        MicrophoneState.Asking => "Đang chờ máy kia…",
        MicrophoneState.Refused => "Máy kia chưa nhận được micro, nên micro ở đây chưa mở. Hãy mở Deskmate ở máy kia và xem mục Micro.",
        MicrophoneState.NoMicrophone => "Không mở được micro của máy này. Hãy xem lại micro, và quyền dùng micro trong Cài đặt Windows, mục Quyền riêng tư.",
        MicrophoneState.On => $"Micro của máy này đang mở và gửi sang {App.Host.Settings.Current.Peer?.Name ?? "máy kia"}.",
        _ => "",
    };
    public bool HasSendingText => SendingText.Length > 0;

    public bool IsReceiving => _incoming is not null;
    public string ReceivingText => $"Đang nhận micro của máy kia. Trong Discord hay phần mềm gọi khác, hãy chọn micro tên là “{_incoming}”.";

    public bool NeedsCable { get; private set; }
    public string NeedsText => Second.Installed ? "Cáp ảo thứ hai đã cài nhưng chưa dùng được. Hãy khởi động lại máy này."
        : First.Installed ? "Máy kia muốn cho máy này dùng micro. Loa ảo VB-CABLE ở đây đang bận phát tiếng của máy này, nên cần thêm một cáp ảo nữa, nếu không bạn bè sẽ nghe lẫn tiếng của máy này."
        : "Máy kia muốn cho máy này dùng micro. Máy này cần loa ảo VB-CABLE để các phần mềm khác nhận được micro đó.";
    public bool ShowCable => (NeedsCable && !Cable.Installed) || Second.Installed || Cable.HasMessage;
    public string CableText => IsSecond ? "Cáp ảo thứ hai là Virtual Audio Cable Lite của Eugene Muzychenko, miễn phí khi dùng ở nhà." : "VB-CABLE là của hãng VB-Audio, miễn phí cho cá nhân.";
    public Uri CableSite => new(IsSecond ? "https://vac.muzychenko.net/en/" : "https://vb-audio.com/Cable/");

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        if (_out is not null) _out.Changed -= Refresh;
        if (_in is not null) _in.Changed -= Look;
        App.Host.Settings.Changed -= Refresh;
        First.PropertyChanged -= OnCable; Second.PropertyChanged -= OnCable;
    }
}
