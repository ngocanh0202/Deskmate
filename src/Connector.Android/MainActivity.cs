using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Sessions;
using Google.Android.Material.AppBar;
using Google.Android.Material.Button;
using Google.Android.Material.Card;
using Google.Android.Material.ProgressIndicator;

namespace Connector.Android;

/// <summary>Pair, see what is going on, stop.</summary>
[Activity(Label = "Deskmate", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop)]
public sealed class MainActivity : AppCompatActivity
{
    readonly Handler _ui = new(Looper.MainLooper!);
    PulseView _pulse = null!;
    MaterialCardView _state = null!, _pairing = null!, _how = null!, _update = null!;
    TextView _status = null!, _detail = null!, _code = null!, _note = null!, _name = null!, _address = null!, _updateTitle = null!;
    MaterialButton _same = null!, _different = null!, _takeBack = null!, _onOff = null!, _updateGo = null!, _updatePage = null!;
    LinearProgressIndicator _updateProgress = null!;
    WifiManager.MulticastLock? _heard;
    // These outlive a turned screen and a change between light and dark.
    static PairingSession? _asked;
    static bool _answering;
    static string _said = "";
    static Intent? _shownQuestion;
    static bool _looked;
    int _ticks;
    bool _visible;
    (int, int) _look;

    T Find<T>(int id) where T : View => FindViewById<T>(id)!;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        if (state is null) SpeakerService.Stopped = false; // opened anew
        VolumeControlStream = global::Android.Media.Stream.Music;
        SetContentView(Resource.Layout.main);
        var bar = Find<MaterialToolbar>(Resource.Id.bar);
        bar.InflateMenu(Resource.Menu.main);
        bar.MenuItemClick += (_, _) => StartActivity(new Intent(this, typeof(SettingsActivity)));
        _state = Find<MaterialCardView>(Resource.Id.state);
        _pulse = Find<PulseView>(Resource.Id.pulse);
        _status = Find<TextView>(Resource.Id.status);
        _detail = Find<TextView>(Resource.Id.detail);
        _takeBack = Find<MaterialButton>(Resource.Id.take_back);
        _takeBack.Click += (_, _) => SpeakerService.Current?.TakeBack();
        _pairing = Find<MaterialCardView>(Resource.Id.pairing);
        _code = Find<TextView>(Resource.Id.code);
        _same = Find<MaterialButton>(Resource.Id.same);
        _same.Click += (_, _) => Answer(true);
        _different = Find<MaterialButton>(Resource.Id.different);
        _different.Click += (_, _) => Answer(false);
        _note = Find<TextView>(Resource.Id.note);
        _how = Find<MaterialCardView>(Resource.Id.how);
        _name = Find<TextView>(Resource.Id.step_name);
        _address = Find<TextView>(Resource.Id.address);
        _onOff = Find<MaterialButton>(Resource.Id.on_off);
        _onOff.Click += (_, _) => { if (SpeakerService.Current is null) SpeakerService.Start(this); else SpeakerService.Stop(this); };
        _update = Find<MaterialCardView>(Resource.Id.update);
        _updateTitle = Find<TextView>(Resource.Id.update_title);
        _updateProgress = Find<LinearProgressIndicator>(Resource.Id.update_progress);
        _updateGo = Find<MaterialButton>(Resource.Id.update_go);
        _updateGo.Click += (_, _) => Update();
        _updatePage = Find<MaterialButton>(Resource.Id.update_page);
        _updatePage.Click += (_, _) => { try { StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(AppUpdate.Page))); } catch (ActivityNotFoundException) { } };

        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 0);
        if (!_looked) { _looked = true; _ = AppUpdate.CheckAsync(this, asked: false); }
    }

    static void Show(View v, bool yes) => v.Visibility = yes ? ViewStates.Visible : ViewStates.Gone;
    /// <summary>Nothing is drawn, or read out, without a reason.</summary>
    static void Say(TextView v, string? text) { if (v.Text != (text ?? "")) v.Text = text; }

    protected override void OnStart()
    {
        base.OnStart();
        _visible = true;
        // Without this Android drops the question the PC sends to everyone in the network.
        _heard ??= ((WifiManager)ApplicationContext!.GetSystemService(WifiService)!).CreateMulticastLock("Deskmate:pairing");
        _heard!.Acquire();
        SpeakerService.Changed += Refresh;
        AppUpdate.Changed += Refresh;
        Said += Refresh;
        if (SpeakerService.Current is null && !SpeakerService.Stopped) SpeakerService.Start(this);
        Refresh();
        Tick();
    }

    protected override void OnStop()
    {
        _visible = false;
        SpeakerService.Changed -= Refresh;
        AppUpdate.Changed -= Refresh;
        Said -= Refresh;
        if (SpeakerService.Current is { } s) s.Session.PairingOpen = false;
        if (_heard is { IsHeld: true }) _heard.Release();
        base.OnStop();
    }

    void Tick()
    {
        if (!_visible) return;
        if (SpeakerService.Current is { } s)
        {
            _pulse.Level = s.Yielded ? 0 : (float)s.Level / 100;
            if (_ticks++ % 20 == 0) Say(_detail, Detail(s));
        }
        else _pulse.Level = 0;
        _ui.PostDelayed(Tick, 100);
    }

    static string Detail(SpeakerService? s)
    {
        if (s is null) return "Bật để điện thoại này làm loa cho PC.";
        if (s.Error is not null || s.Session.PeerName is null) return "";
        if (s.Yielded) return "Tiếng PC tự phát lại khi điện thoại yên lặng.";
        if (s.Player.IsReceiving)
            return (s.Player.LatencyMs is { } ms ? $"Trễ khoảng {Math.Round(ms / 10) * 10:F0} ms, chưa kể mạng và loa Bluetooth. " : "") + "Chỉnh to nhỏ bằng phím âm lượng.";
        return s.Session.State switch
        {
            LinkState.Connected => "Để nghe ở đây, vào mục Âm thanh trên PC và chọn Máy kia. Nếu PC có hai máy phụ thì chọn điện thoại này.",
            LinkState.VersionMismatch => "",
            _ => "Hãy mở Deskmate trên PC và dùng chung mạng Wi-Fi.",
        };
    }

    /// <summary>Picture, card, text on the card, disc, picture on the disc.</summary>
    static (int, int, int, int, int) Look(SpeakerService? s) => s switch
    {
        null => (Resource.Drawable.ic_power, Resource.Color.c_surface_container, Resource.Color.c_on_surface, Resource.Color.c_surface_container_highest, Resource.Color.c_on_surface_variant),
        { Error: not null } or { Session.State: LinkState.VersionMismatch } =>
            (Resource.Drawable.ic_warning, Resource.Color.c_error_container, Resource.Color.c_on_error_container, Resource.Color.c_error, Resource.Color.c_on_error),
        { Yielded: true } => (Resource.Drawable.ic_pause, Resource.Color.c_tertiary_container, Resource.Color.c_on_tertiary_container, Resource.Color.c_tertiary, Resource.Color.c_on_tertiary),
        { Player.IsReceiving: true } => (Resource.Drawable.ic_speaker, Resource.Color.c_primary_container, Resource.Color.c_on_primary_container, Resource.Color.c_primary, Resource.Color.c_on_primary),
        { Session.State: LinkState.Connected } => (Resource.Drawable.ic_computer, Resource.Color.c_secondary_container, Resource.Color.c_on_secondary_container, Resource.Color.c_secondary, Resource.Color.c_on_secondary),
        _ => (Resource.Drawable.ic_computer, Resource.Color.c_surface_container, Resource.Color.c_on_surface, Resource.Color.c_surface_container_highest, Resource.Color.c_on_surface_variant),
    };

    void Refresh() => _ui.Post(() =>
    {
        if (!_visible) return;
        var s = SpeakerService.Current;
        bool isPaired = s?.Session.PeerName is not null;
        if (s is not null) s.Session.PairingOpen = true; // only while this screen is open
        if (s?.Pairing is { } p && p != _asked) { _asked = p; _answering = false; _said = ""; }
        else if (s?.Pairing is null && _asked is not null && !_answering) { _asked = null; _said = "PC đã từ chối hoặc mất kết nối. Bạn thử lại nhé."; }

        var (picture, card, text, disc, front) = Look(s);
        if (_look != (picture, card))
        {
            _look = (picture, card);
            _pulse.Look(picture, new Color(GetColor(disc)), new Color(GetColor(front)));
            _state.SetCardBackgroundColor(GetColor(card));
            _status.SetTextColor(new Color(GetColor(text)));
            _detail.SetTextColor(new Color(GetColor(text)));
        }
        Say(_status, s?.Status ?? "Đang tắt");
        var detail = Detail(s);
        Say(_detail, detail);
        Show(_detail, detail.Length > 0);
        Show(_state, _asked is null);
        Show(_takeBack, s?.Yielded == true);

        Show(_pairing, _asked is not null);
        Say(_code, _asked?.Code.Insert(3, " "));
        _same.Enabled = _different.Enabled = !_answering;
        Say(_note, _said);
        Show(_note, _said.Length > 0);

        Show(_how, s is { Error: null } && !isPaired && _asked is null);
        Say(_name, $"Chọn \"{Phone.Name(this)}\" trong danh sách, rồi so mã trên hai máy.");
        var ip = Phone.Addresses(this);
        Say(_address, $"Không thấy tên? Nhập địa chỉ {ip} trên PC.");
        Show(_address, ip.Length > 0);

        Say(_onOff, s is null ? "Bật" : "Dừng");
        _onOff.SetIconResource(s is null ? Resource.Drawable.ic_power : Resource.Drawable.ic_stop);
        Show(_onOff, _asked is null);
        ShowUpdate();
    });

    void ShowUpdate()
    {
        var step = AppUpdate.Step;
        // Trouble with a mere question is said where it was asked, in the settings.
        Show(_update, _asked is null && (step is UpdateStep.Found or UpdateStep.Downloading or UpdateStep.Asking || step == UpdateStep.Failed && AppUpdate.Found is not null));
        Say(_updateTitle, step switch
        {
            UpdateStep.Downloading => AppUpdate.Percent < 100 ? $"Đang tải bản {AppUpdate.Found?.Version}" : "Đang chuẩn bị cài",
            UpdateStep.Asking => $"Bản {AppUpdate.Found?.Version} đã sẵn sàng",
            UpdateStep.Failed => AppUpdate.Trouble,
            _ => $"Có bản mới {AppUpdate.Found?.Version}",
        });
        Show(_updateProgress, step == UpdateStep.Downloading);
        _updateProgress.SetProgressCompat(AppUpdate.Percent, true);
        Show(_updateGo, step != UpdateStep.Downloading);
        Say(_updateGo, step switch { UpdateStep.Asking => "Cài đặt", UpdateStep.Failed => "Thử lại", _ => "Cập nhật" });
        Show(_updatePage, step == UpdateStep.Failed);
        if (step == UpdateStep.Asking && AppUpdate.Question is { } q && q != _shownQuestion) Ask(q);
    }

    void Ask(Intent question)
    {
        _shownQuestion = question;
        try { StartActivity(question); }
        catch (Java.Lang.Exception e) when (e is ActivityNotFoundException or Java.Lang.SecurityException) { AppUpdate.Answered(PackageInstallStatus.Failure, null, e.Message); }
    }

    void Update()
    {
        if (AppUpdate.Step == UpdateStep.Asking && AppUpdate.Question is { } q) Ask(q);
        else _ = AppUpdate.GetAsync(this);
    }

    /// <summary>How the pairing ended.</summary>
    static event Action? Said;

    async void Answer(bool same)
    {
        if (SpeakerService.Current is not { } s || _asked is not { } p) return;
        _answering = true;
        _said = same ? "Đang chờ PC xác nhận…" : "";
        Refresh();
        bool ok = await s.AnswerAsync(p, same);
        if (_asked != p) return;
        (_asked, _answering) = (null, false);
        _said = ok ? "" : same ? "PC chưa xác nhận. Bạn thử ghép lại nhé." : "Đã hủy vì hai mã không khớp. Nếu thử lại vẫn khác nhau, có thể có máy lạ trong mạng.";
        Said?.Invoke(); // the screen may be another one by now
    }
}
