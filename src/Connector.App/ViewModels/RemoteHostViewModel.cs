using System.ComponentModel;
using Connector.Core;
using Connector.Platform.Remote;

namespace Connector.App.ViewModels;

/// <summary>On a secondary machine: letting the main one see and control it.</summary>
public sealed class RemoteHostViewModel : INotifyPropertyChanged, IDisposable
{
    readonly RemoteTunnel? _tunnel = App.Host.Tunnel;
    bool _disposed, _working;
    string _message = "";

    public RemoteHostViewModel()
    {
        App.Host.Settings.Changed += Refresh;
        if (_tunnel is not null) _tunnel.Changed += Refresh;
    }

    static AppSettings S => App.Host.Settings.Current;
    static void Update(Func<AppSettings, AppSettings> f) => App.Host.Settings.Update(f);
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The program is missing, and the user has just asked for something that needs it.</summary>
    public event Action? InstallWanted;
    void Refresh() => App.OnUi(() => { if (!_disposed) PropertyChanged?.Invoke(this, new(string.Empty)); });

    TunnelState State => _tunnel?.State ?? TunnelState.Off;

    public bool Allow { get => S.AllowRemote; set { if (value != Allow) Update(s => s with { AllowRemote = value }); } }
    public bool Internet
    {
        get => S.RemoteInternet;
        set
        {
            if (value == Internet) return;
            _message = "";
            Update(s => s with { RemoteInternet = value });
            if (value) AskIfMissing();
        }
    }
    /// <summary>-1 comes from the control while it is being built or taken down.</summary>
    public int KindIndex
    {
        get => (int)S.RemoteTunnel;
        set
        {
            if (value < 0 || value == KindIndex) return;
            _message = "";
            Update(s => s with { RemoteTunnel = (TunnelKind)value });
            AskIfMissing();
        }
    }
    void AskIfMissing() { if (TunnelProgram.Find(S.RemoteTunnel) is null) InstallWanted?.Invoke(); }

    public bool UsesInternet => S is { AllowRemote: true, RemoteInternet: true };
    public string Program => S.RemoteTunnel == TunnelKind.Cloudflare ? "cloudflared" : "ngrok";
    public string InstallText => $"Cài {Program}";
    public bool NeedsInstall => UsesInternet && State == TunnelState.Missing && !_working;
    public bool NeedsToken => UsesInternet && State == TunnelState.NeedsToken && !_working;
    public bool IsBusy => _working || (UsesInternet && State == TunnelState.Starting);
    public string Link => UsesInternet ? _tunnel?.Link ?? "" : "";
    public bool HasLink => Link.Length > 0;
    public Uri Guide => new($"https://github.com/ngocanh0202/Deskmate/blob/main/docs/{(S.RemoteTunnel == TunnelKind.Cloudflare ? "cloudflare" : "ngrok")}.md");

    public string Status => !UsesInternet ? "" : _message.Length > 0 ? _message : State switch
    {
        TunnelState.Starting => $"Đang bật {Program}…",
        TunnelState.Ready => "Đã bật. Máy chính tự nhận link này khi hai máy đang kết nối. Nếu không, hãy gửi link rồi dán vào Deskmate trên máy chính.",
        TunnelState.Missing => $"Máy này chưa có {Program}.",
        TunnelState.NeedsToken => "ngrok cần authtoken của tài khoản bạn. Lấy ở dashboard.ngrok.com, mục Your Authtoken, rồi dán vào đây. Token được lưu trong cài đặt của ngrok, Deskmate không giữ.",
        TunnelState.Failed when _tunnel!.Error == "ERR_NGROK_108" => "ngrok báo tài khoản này đang chạy ở quá nhiều máy. Hãy tắt bớt. Deskmate sẽ thử lại.",
        TunnelState.Failed when _tunnel!.Error == "ERR_NGROK_334" => "Link ngrok của bạn đang được dùng ở máy khác. Hãy tắt nó ở máy đó, hoặc cho máy này dùng Cloudflare. Deskmate sẽ thử lại.",
        TunnelState.Failed => $"{Program} chưa bật được{(_tunnel!.Error is { } e ? $" (mã lỗi {e})" : "")}. Hãy kiểm tra Internet. Deskmate sẽ thử lại sau ít giây.",
        _ => "",
    };
    public bool HasStatus => Status.Length > 0;

    public async void Install()
    {
        if (_working) return;
        if (!TunnelProgram.CanInstall) { _message = $"Máy này không có winget nên Deskmate không tự cài được. Hãy bấm Hướng dẫn để cài {Program} bằng tay."; Refresh(); return; }
        (_working, _message) = (true, $"Đang cài {Program}… Windows có thể hỏi quyền admin.");
        Refresh();
        bool ok = await Task.Run(() => TunnelProgram.InstallAsync(S.RemoteTunnel, default));
        (_working, _message) = (false, ok ? "" : $"Chưa cài được {Program}. Hãy thử lại, hoặc bấm Hướng dẫn để cài bằng tay.");
        if (ok) _tunnel?.Restart();
        Refresh();
    }

    public async void SaveToken(string token)
    {
        if (_working) return;
        if (TunnelProgram.CleanToken(token) is not { } t) { _message = "Đó không phải authtoken của ngrok. Hãy sao chép lại cả dòng."; Refresh(); return; }
        (_working, _message) = (true, "Đang lưu token…");
        Refresh();
        bool ok = await Task.Run(() => TunnelProgram.SetTokenAsync(t, default));
        (_working, _message) = (false, ok ? "" : "ngrok không nhận token này. Hãy sao chép lại từ dashboard.ngrok.com.");
        if (ok) _tunnel?.Restart();
        Refresh();
    }

    public void Dispose()
    {
        _disposed = true;
        App.Host.Settings.Changed -= Refresh;
        if (_tunnel is not null) _tunnel.Changed -= Refresh;
    }
}
