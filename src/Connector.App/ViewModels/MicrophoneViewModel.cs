using System.ComponentModel;
using Connector.Platform.Audio;

namespace Connector.App.ViewModels;

/// <summary>The microphone card, the same on both machines.</summary>
public sealed class MicrophoneViewModel : INotifyPropertyChanged, IDisposable
{
    readonly MicrophoneSender? _out = App.Host.MicrophoneOut;
    readonly MicrophoneReceiver? _in = App.Host.MicrophoneIn;
    readonly Timer _timer; // the free cable can change without an event
    readonly Timer _levels;
    volatile string? _incoming;
    volatile bool _isDefault;
    bool _disposed;

    public MicrophoneViewModel()
    {
        if (_out is not null) _out.Changed += Refresh;
        if (_in is not null) _in.Changed += Look;
        App.Host.Settings.Changed += Refresh;
        First.PropertyChanged += OnCable; Second.PropertyChanged += OnCable;
        _timer = new(_ => Look(), null, 0, 3000);
        _levels = new(_ => Measure(), null, 100, 100);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>By name, because "this" and "that" machine are easily mixed up with a screen on each.</summary>
    static string Peer => App.Host.Settings.Current.Peer?.Name ?? "máy kia";
    /// <summary>Whose microphone comes in here, or could.</summary>
    string From => _in?.From?.PeerName ?? Peer;
    public string InHeader => $"Dùng micro của {From} ở máy này";
    public string OutHeader => $"Cho {Peer} dùng micro của máy này";
    public bool IsIdle => !IsReceiving && !NeedsCable;
    public string IdleText => $"Đang tắt. Muốn dùng, hãy mở Deskmate trên {From}, vào mục Micro và bật “Cho {Environment.MachineName} dùng micro của máy này”.";

    readonly VoiceWatch _outVoice = new(), _inVoice = new();
    public bool OutQuiet { get; private set; }
    public bool InQuiet { get; private set; }
    public string InQuietTitle => $"Chưa nghe thấy tiếng nói từ {From}";
    public string InQuietText => $"Hai máy đã nối được với nhau, nhưng micro trên {From} đang im. Hãy nói thử. Nếu thanh ở trên vẫn đứng yên, trên {From} hãy bấm phím tắt/bật micro trên bàn phím, rồi xem đúng micro chưa trong Cài đặt Windows > Hệ thống > Âm thanh.";
    public string OutQuietText => "Hãy nói thử. Nếu thanh ở trên vẫn đứng yên, hãy bấm phím tắt/bật micro trên bàn phím, rồi xem đúng micro chưa trong Cài đặt Windows > Hệ thống > Âm thanh.";
    void Refresh() => App.OnUi(() => { if (!_disposed) PropertyChanged?.Invoke(this, new(string.Empty)); });
    void OnCable(object? s, PropertyChangedEventArgs e) => Refresh();
    void Look()
    {
        var (name, needs) = (_in?.Microphone, _in?.NeedsCable == true);
        bool isDefault = _in?.IsDefault == true;
        if (name == _incoming && needs == NeedsCable && isDefault == _isDefault) return;
        (_incoming, NeedsCable, _isDefault) = (name, needs, isDefault);
        Refresh();
    }

    void Measure()
    {
        if (!IsSending && !IsReceiving && !OutQuiet && !InQuiet) return;
        // Falls slowly, so that the bar can be followed.
        var (arrived, sent) = (_in?.Level ?? 0, _out?.Level ?? 0);
        long now = Environment.TickCount64;
        var (outQuiet, inQuiet) = (_outVoice.Look(IsSending, sent, now), _inVoice.Look(IsReceiving, arrived, now));
        var (sending, receiving) = (Math.Max(sent, SendingLevel - 8), Math.Max(arrived, ReceivingLevel - 8));
        App.OnUi(() =>
        {
            if (_disposed) return;
            (SendingLevel, ReceivingLevel) = (sending, receiving);
            if (IsRecording) _arrived.Add(arrived);
            if ((outQuiet, inQuiet) != (OutQuiet, InQuiet)) { (OutQuiet, InQuiet) = (outQuiet, inQuiet); Refresh(); }
            PropertyChanged?.Invoke(this, new(nameof(SendingLevel)));
            PropertyChanged?.Invoke(this, new(nameof(ReceivingLevel)));
        });
    }
    /// <summary>0 to 100.</summary>
    public double SendingLevel { get; private set; }
    public double ReceivingLevel { get; private set; }
    public bool IsSending => _out?.State == MicrophoneState.On;

    readonly List<double> _arrived = []; // how loud, since the test began
    public bool IsTesting { get; private set; }
    public bool IsRecording { get; private set; }
    public bool CanTest => !IsTesting;
    public double TestLevel { get; private set; }
    public string TestText { get; private set; } = "";
    public bool HasTestText => TestText.Length > 0;

    /// <summary>Lets the user speak, tells what was heard, and plays it back.</summary>
    public async Task TestAsync()
    {
        if (IsTesting) return;
        var cable = await Task.Run(() => _in?.MicrophoneId);
        void Show(string text, bool recording = false) { (TestText, IsRecording) = (text, recording); Refresh(); }
        IsTesting = true;
        try
        {
            if (cable is null && NeedsCable) { Show($"{From} đang chờ gửi micro, nhưng máy này chưa có cáp ảo dùng được. Hãy làm theo thông báo ở trên rồi thử lại."); return; }
            _arrived.Clear();
            const int seconds = 5;
            Show($"Hãy nói vào {(cable is null ? "máy này" : From)} trong {seconds} giây…", recording: true);
            var heard = await MicrophoneTest.RecordAsync(cable, TimeSpan.FromSeconds(seconds), level => App.OnUi(() =>
            {
                TestLevel = Math.Max(level, TestLevel - 8);
                PropertyChanged?.Invoke(this, new(nameof(TestLevel)));
            }), settings: App.Host.Settings);
            TestLevel = 0;
            var verdict = MicrophoneTest.Judge(heard, cable is null ? null : _arrived);
            var text = verdict switch
            {
                MicrophoneVerdict.Good when cable is null => "Micro của máy này thu tốt." + (_out?.State switch
                {
                    MicrophoneState.On => $" Nó đang gửi sang {Peer}. Hãy bấm Thử micro ở máy đó để kiểm tra cả đường đi.",
                    MicrophoneState.Off => $" Muốn {Peer} dùng được, hãy bật công tắc ở trên.",
                    _ => $" Nhưng nó chưa gửi được sang {Peer}: " + SendingText,
                }),
                MicrophoneVerdict.Good => $"Tốt: tiếng từ {From} đã vào tới micro của máy này. " + (_isDefault
                    ? "Nếu Discord vẫn không nghe, hãy để thiết bị đầu vào của Discord là Default, rồi tắt hẳn và mở lại Discord."
                    : $"Trong Discord, hãy chọn micro tên là “{_incoming}”."),
                MicrophoneVerdict.Quiet => "Có tiếng nhưng nhỏ quá. Hãy nói gần micro hơn, hoặc tăng âm lượng micro trong Cài đặt Windows, mục Âm thanh, ở máy có micro.",
                MicrophoneVerdict.Silent => "Micro đã mở nhưng không nghe thấy bạn nói. Hãy xem micro có bị tắt tiếng không (phím tắt micro trên bàn phím), và chọn đúng micro trong Cài đặt Windows, mục Âm thanh.",
                MicrophoneVerdict.NothingArrived => $"{From} đang gửi micro nhưng không có tiếng nói. Hãy bấm Thử micro trên {From} để kiểm tra micro của máy đó.",
                MicrophoneVerdict.LostInCable => "Tiếng đã sang tới máy này nhưng không ra khỏi cáp ảo. Hãy khởi động lại máy này rồi thử lại.",
                _ => "Không mở được micro của máy này. Hãy xem lại micro, và quyền dùng micro trong Cài đặt Windows, mục Quyền riêng tư."
                    + (_in is not null && !IsSending ? $" Nếu bạn muốn dùng micro của {Peer}, hãy bật chia sẻ micro trên {Peer} trước." : ""),
            };
            if (heard is null || verdict is not (MicrophoneVerdict.Good or MicrophoneVerdict.Quiet)) { Show(text); return; }
            Show(text + " Đang phát lại tiếng vừa thu…");
            bool played = await MicrophoneTest.PlayAsync(heard);
            Show(played ? text : text + " Máy này không có loa để phát lại.");
        }
        finally { (IsTesting, IsRecording) = (false, false); Refresh(); }
    }

    static VirtualSpeakerViewModel First => App.Host.VirtualSpeaker;
    static VirtualSpeakerViewModel Second => App.Host.SecondCable;
    /// <summary>The one to install next, or to remove.</summary>
    public VirtualSpeakerViewModel Cable => First.Installed || First.IsBusy ? Second : First;
    public bool IsSecond => Cable == Second;

    public bool Share { get => App.Host.Settings.Current.ShareMicrophone; set => App.Host.Settings.Update(s => s with { ShareMicrophone = value }); }
    public string SendingText => _out?.State switch
    {
        MicrophoneState.NotConnected => $"Chưa kết nối với {Peer}.",
        MicrophoneState.Asking => $"Đang chờ {Peer}…",
        MicrophoneState.Refused => $"{Peer} chưa sẵn sàng nhận, nên micro ở đây chưa mở. Hãy mở Deskmate trên {Peer} và xem mục Micro.",
        MicrophoneState.NoMicrophone => $"Máy này không có micro nào dùng được. Hãy cắm micro, hoặc cho phép dùng micro trong Cài đặt Windows > Quyền riêng tư. Nếu bạn chỉ muốn dùng micro của {Peer} ở máy này thì hãy tắt công tắc này.",
        MicrophoneState.On => $"Đang gửi sang {Peer}{(_out.DeviceName is { } mic ? $", từ {mic}" : "")}.",
        _ => "",
    };
    public bool HasSendingText => SendingText.Length > 0;

    public bool IsReceiving => _incoming is not null;
    public string ReceivingText => "Đang nhận. " + (_isDefault
        ? "Deskmate đã đặt nó làm micro mặc định của Windows. Trong Discord hay phần mềm gọi khác, hãy để thiết bị đầu vào là Default."
        : $"Trong Discord hay phần mềm gọi khác, hãy chọn micro tên là “{_incoming}”.");

    public bool NeedsCable { get; private set; }
    public string NeedsText => Second.Installed ? "Cáp ảo thứ hai đã cài nhưng chưa dùng được. Hãy khởi động lại máy này. Nếu vẫn vậy, mở Cài đặt Windows, mục Âm thanh, và chọn lại loa bạn vẫn dùng."
        : First.Installed ? $"{From} muốn cho máy này dùng micro. Loa ảo VB-CABLE ở đây đang bận phát tiếng của máy này, nên cần thêm một cáp ảo nữa, nếu không bạn bè sẽ nghe lẫn tiếng của máy này."
        : $"{From} muốn cho máy này dùng micro. Máy này cần loa ảo VB-CABLE để các phần mềm khác nhận được micro đó.";
    /// <summary>The other machine's microphone waits only for a cable that can be installed here, and the user has not said no.</summary>
    public bool ShouldOffer => NeedsCable && !Cable.Installed && Cable.CanStart && !App.Host.Settings.Current.CableDeclined;
    public bool ShowCable => (NeedsCable && !Cable.Installed) || Second.Installed || Cable.HasMessage;
    public string CableText => IsSecond ? "Cáp ảo thứ hai là Virtual Audio Cable Lite của Eugene Muzychenko, miễn phí khi dùng ở nhà." : "VB-CABLE là của hãng VB-Audio, miễn phí cho cá nhân.";
    public Uri CableSite => new(IsSecond ? "https://vac.muzychenko.net/en/" : "https://vb-audio.com/Cable/");

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _levels.Dispose();
        if (_out is not null) _out.Changed -= Refresh;
        if (_in is not null) _in.Changed -= Look;
        App.Host.Settings.Changed -= Refresh;
        First.PropertyChanged -= OnCable; Second.PropertyChanged -= OnCable;
    }
}
