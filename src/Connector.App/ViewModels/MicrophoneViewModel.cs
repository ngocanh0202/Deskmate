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
    readonly WindowsMicrophone _own = new(App.Host.Settings);
    (string Id, string Name)[]? _microphones; // null until the first look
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
    readonly VoiceWatch _outVoice = new(), _inVoice = new();
    public bool OutQuiet { get; private set; }
    public bool InQuiet { get; private set; }
    void Refresh() => App.OnUi(() =>
    {
        if (_disposed) return;
        PropertyChanged?.Invoke(this, new(string.Empty));
        PropertyChanged?.Invoke(this, new(nameof(ChoiceIndex))); // a new list forgets which line was chosen
    });
    void OnCable(object? s, PropertyChangedEventArgs e) => Refresh();
    void Look()
    {
        var (name, needs) = (_in?.Microphone, _in?.NeedsCable == true);
        bool isDefault = _in?.IsDefault == true, blocked = MicrophoneTroubles.IsBlocked();
        var microphones = _own.List();
        Array.Sort(microphones, (a, b) => string.CompareOrdinal(a.Id, b.Id)); // the usual one comes first, which would move the lines about
        App.OnUi(() =>
        {
            if (_disposed) return;
            bool others = _microphones is null || !_microphones.SequenceEqual(microphones);
            if (name == _incoming && needs == NeedsCable && isDefault == _isDefault && blocked == _blocked && !others) return;
            (_incoming, NeedsCable, _isDefault, _blocked, _microphones) = (name, needs, isDefault, blocked, microphones);
            Refresh();
        });
    }
    bool _blocked;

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
                    _ => $" Nhưng nó chưa gửi được sang {Peer}. " + (HasTrouble ? TroubleText : SendingText),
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
    public bool HasSecondCable => Second.Installed;

    // What is wrong. At most one thing at a time, the first to solve.
    MicrophoneTrouble Trouble => MicrophoneTroubles.Find(_out?.State ?? MicrophoneState.Off, HasMicrophone, _blocked, NeedsCable, OutQuiet, InQuiet);
    public bool HasTrouble => Trouble != MicrophoneTrouble.None;
    public string TroubleTitle => Trouble switch
    {
        MicrophoneTrouble.NeedsCable => Cable.Installed ? "Cáp ảo chưa dùng được" : $"Cần cài thêm cáp ảo để dùng micro của {From}",
        MicrophoneTrouble.Blocked => "Windows đang chặn micro",
        MicrophoneTrouble.NoMicrophone => "Máy này không có micro",
        MicrophoneTrouble.WontOpen => "Không mở được micro",
        MicrophoneTrouble.Refused => $"{Peer} chưa nhận được micro",
        MicrophoneTrouble.SilentHere => "Chưa nghe thấy bạn nói",
        MicrophoneTrouble.SilentThere => $"Chưa nghe thấy tiếng nói từ {From}",
        _ => "",
    };
    public string TroubleText => Trouble switch
    {
        MicrophoneTrouble.NeedsCable => Cable.Installed ? "Hãy khởi động lại máy này. Nếu vẫn vậy, mở Cài đặt Windows > Hệ thống > Âm thanh và chọn lại loa bạn vẫn dùng."
            : IsSecond ? "VB-CABLE ở đây đang bận phát tiếng của máy này, nên micro cần một cáp ảo riêng. Virtual Audio Cable Lite miễn phí khi dùng ở nhà."
            : "Cáp ảo đưa micro đó vào Discord và các phần mềm khác. VB-CABLE của hãng VB-Audio miễn phí cho cá nhân.",
        MicrophoneTrouble.Blocked => "Hãy bật “Microphone access” và “Let desktop apps access your microphone”. Deskmate sẽ tự thử lại.",
        MicrophoneTrouble.NoMicrophone => $"Hãy cắm micro. Nếu bạn chỉ muốn dùng micro của {Peer} ở máy này thì hãy tắt công tắc bên dưới.",
        MicrophoneTrouble.WontOpen => "Có thể phần mềm khác đang giữ micro. Hãy đóng nó, hoặc xem lại micro trong cài đặt Windows. Deskmate sẽ tự thử lại.",
        MicrophoneTrouble.Refused => $"Hãy mở Deskmate trên {Peer} và làm theo hướng dẫn ở mục Micro.",
        MicrophoneTrouble.SilentHere => "Hãy nói thử. Nếu thanh âm lượng vẫn đứng yên, hãy bấm phím tắt/bật micro trên bàn phím, hoặc chọn micro khác trong Nâng cao.",
        MicrophoneTrouble.SilentThere => $"Hãy nói thử vào {From}. Nếu thanh âm lượng vẫn đứng yên, hãy mở Deskmate trên {From} và xem mục Micro.",
        _ => "",
    };
    /// <summary>The page of Windows' settings where it is solved. Null when a cable solves it, or nothing here does.</summary>
    public string? FixPage => Trouble switch
    {
        MicrophoneTrouble.Blocked => "privacy-microphone",
        MicrophoneTrouble.WontOpen or MicrophoneTrouble.SilentHere => "sound",
        _ => null,
    };
    bool CableFixes => Trouble == MicrophoneTrouble.NeedsCable && !Cable.Installed;
    public bool HasFix => FixPage is not null || CableFixes;
    public bool CanFix => !CableFixes || Cable.CanStart;
    public string FixText => CableFixes ? Cable.ButtonText : Trouble == MicrophoneTrouble.Blocked ? "Mở cài đặt quyền micro" : "Mở cài đặt âm thanh";

    public bool IsRunning => !HasTrouble && (IsSending || IsReceiving);
    public string StateText => HasTrouble ? "Cần xử lý" : IsRunning ? "Đang chạy"
        : !Share ? "Đang tắt" : _out?.State == MicrophoneState.NotConnected ? "Chưa kết nối" : "Đang chờ";

    public bool HasMicrophone => _microphones is not { Length: 0 };
    public bool Share { get => App.Host.Settings.Current.ShareMicrophone; set => App.Host.Settings.Update(s => s with { ShareMicrophone = value }); }
    /// <summary>It can always be switched off.</summary>
    public bool CanShare => HasMicrophone || Share;
    public string SendingText => !CanShare ? "Máy này không có micro nên không bật được. Hãy cắm micro rồi thử lại."
        : _out?.State switch
        {
            MicrophoneState.NotConnected => $"Sẽ tự chạy khi {Peer} kết nối lại.",
            MicrophoneState.Asking => $"Đang chờ {Peer}…",
            MicrophoneState.On => _out.DeviceName ?? "",
            _ => "",
        };
    public bool HasSendingText => SendingText.Length > 0;

    // The first line is the automatic choice.
    string[] _choices = [];
    public string[] Choices
    {
        get
        {
            string? own = App.Host.Settings.Current.Microphone;
            string[] now = ["Tự động (nên dùng)", .. (_microphones ?? []).Select(m => m.Name), .. own is not null && Picked < 0 ? ["Micro đã chọn (chưa cắm)"] : Array.Empty<string>()];
            return _choices.SequenceEqual(now) ? _choices : _choices = now; // another list would close the open one
        }
    }
    int Picked => Array.FindIndex(_microphones ?? [], m => m.Id == App.Host.Settings.Current.Microphone);
    public int ChoiceIndex
    {
        get => App.Host.Settings.Current.Microphone is null ? 0 : Picked >= 0 ? Picked + 1 : Choices.Length - 1;
        set
        {
            if (value < 0 || value == ChoiceIndex || value > (_microphones?.Length ?? 0)) return; // -1 while the list changes
            var id = value == 0 ? null : _microphones![value - 1].Id;
            App.Host.Settings.Update(s => s with { Microphone = id });
        }
    }
    public bool HasAdvanced => HasMicrophone || HasSecondCable;

    public bool IsReceiving => _incoming is not null;
    public string ReceivingText => !IsReceiving ? $"Đang tắt. Muốn dùng, hãy mở Deskmate trên {From} và bật “Cho {Environment.MachineName} dùng micro của máy này”."
        : _isDefault ? "Đang nhận. Trong Discord hay phần mềm gọi khác, hãy để micro là Default."
        : $"Đang nhận. Trong Discord hay phần mềm gọi khác, hãy chọn micro “{_incoming}”.";

    public bool NeedsCable { get; private set; }
    /// <summary>The other machine's microphone waits only for a cable that can be installed here, and the user has not said no.</summary>
    public bool ShouldOffer => NeedsCable && !Cable.Installed && Cable.CanStart && !App.Host.Settings.Current.CableDeclined;

    public bool ShowTest => HasMicrophone || IsReceiving || IsTesting;
    public string TestHeader => IsReceiving ? $"Thử micro của {From}" : "Thử micro";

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
