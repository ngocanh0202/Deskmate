using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Net.Wifi;
using Android.OS;
using Android.Views;
using Android.Widget;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Sessions;

namespace Connector.Android;

/// <summary>The only screen: pair, see what is going on, stop.</summary>
[Activity(Label = "Deskmate", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop, Theme = "@android:style/Theme.DeviceDefault.DayNight",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout)]
public sealed class MainActivity : Activity
{
    readonly Handler _ui = new(Looper.MainLooper!);
    TextView _status = null!, _detail = null!, _how = null!, _code = null!, _note = null!;
    ProgressBar _level = null!;
    LinearLayout _pairing = null!, _paired = null!;
    Button _same = null!, _different = null!, _takeBack = null!, _update = null!, _onOff = null!;
    Switch _lowDelay = null!;
    WifiManager.MulticastLock? _heard;
    PairingSession? _asked;
    int _ticks;
    bool _visible, _answering, _filling;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        if (state is null) SpeakerService.Stopped = false; // opened anew
        ActionBar?.Hide();
        VolumeControlStream = global::Android.Media.Stream.Music;
        Build();
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 0);
        _ = LookForUpdate();
    }

    int Dp(int n) => (int)(n * Resources!.DisplayMetrics!.Density);

    T Add<T>(ViewGroup to, T view, int above = 12) where T : View
    {
        to.AddView(view, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(above) });
        return view;
    }
    TextView Text(float size, bool bold = false)
    {
        var t = new TextView(this) { TextSize = size };
        if (bold) t.SetTypeface(null, TypefaceStyle.Bold);
        return t;
    }
    Button Press(string text, Action what)
    {
        var b = new Button(this) { Text = text };
        b.SetAllCaps(false);
        b.Click += (_, _) => what();
        return b;
    }

    void Build()
    {
        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        page.SetPadding(Dp(24), Dp(24), Dp(24), Dp(24));
        var scroll = new ScrollView(this);
        scroll.SetFitsSystemWindows(true);
        scroll.AddView(page);

        Add(page, Text(28, bold: true)).Text = "Deskmate";
        _status = Add(page, Text(20));
        _status.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        _detail = Add(page, Text(14), 4);
        _level = Add(page, new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 100, ContentDescription = "Âm lượng đang phát" });
        _takeBack = Add(page, Press("Phát tiếng PC tiếp", () => SpeakerService.Current?.TakeBack()));

        _pairing = Add(page, new LinearLayout(this) { Orientation = Orientation.Vertical }, 24);
        Add(_pairing, Text(16)).Text = "Mã này có giống mã trên PC không?";
        _code = Add(_pairing, Text(44, bold: true));
        _same = Add(_pairing, Press("Khớp", () => Answer(true)));
        _different = Add(_pairing, Press("Không khớp", () => Answer(false)), 4);
        _note = Add(page, Text(16));

        _how = Add(page, Text(16), 24);
        _paired = Add(page, new LinearLayout(this) { Orientation = Orientation.Vertical }, 24);
        _lowDelay = Add(_paired, new Switch(this) { Text = "Ưu tiên ít trễ (nếu nghe rè thì tắt)", TextSize = 16 });
        _lowDelay.CheckedChange += (_, e) => { if (!_filling) SpeakerService.Current?.Settings.Update(s => s with { LowDelay = e.IsChecked }); };
        Add(_paired, Press("Quên PC này", Forget));

        _onOff = Add(page, Press("", OnOff));
        _update = Add(page, Press("", () => StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(NewVersion.Page)))));
        _update.Visibility = ViewStates.Gone;
        SetContentView(scroll);
        // From Android 15 on the page lies behind the clock and the battery, whose white would not show on a light page.
        if (OperatingSystem.IsAndroidVersionAtLeast(35) && (Resources!.Configuration!.UiMode & global::Android.Content.Res.UiMode.NightMask) != global::Android.Content.Res.UiMode.NightYes)
        {
            const int light = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
            Window!.InsetsController?.SetSystemBarsAppearance(light, light);
        }
    }

    static void Show(View v, bool yes) => v.Visibility = yes ? ViewStates.Visible : ViewStates.Gone;

    protected override void OnStart()
    {
        base.OnStart();
        _visible = true;
        // Without this Android drops the question the PC sends to everyone in the network.
        _heard ??= ((WifiManager)ApplicationContext!.GetSystemService(WifiService)!).CreateMulticastLock("Deskmate:pairing");
        _heard!.Acquire();
        SpeakerService.Changed += Refresh;
        if (SpeakerService.Current is null && !SpeakerService.Stopped) SpeakerService.Start(this);
        Refresh();
        Tick();
    }

    protected override void OnStop()
    {
        _visible = false;
        SpeakerService.Changed -= Refresh;
        if (SpeakerService.Current is { } s) s.Session.PairingOpen = false;
        if (_heard is { IsHeld: true }) _heard.Release();
        base.OnStop();
    }

    void Tick()
    {
        if (!_visible) return;
        if (SpeakerService.Current is { } s)
        {
            int level = Math.Max((int)s.Level, _level.Progress - 8); // falls slowly, so that it can be followed
            if (level != _level.Progress) _level.Progress = level;
            if (_ticks++ % 20 == 0) Detail(s);
        }
        _ui.PostDelayed(Tick, 100);
    }

    void Detail(SpeakerService s) =>
        Say(_detail, s.Player.LatencyMs is { } ms ? $"Trễ khoảng {Math.Round(ms / 10) * 10:F0} ms, chưa kể mạng và loa Bluetooth. Chỉnh to nhỏ bằng phím âm lượng của điện thoại." : "");
    /// <summary>Nothing is drawn, or read out, without a reason.</summary>
    static void Say(TextView v, string text) { if (v.Text != text) v.Text = text; }

    void Refresh() => _ui.Post(() =>
    {
        if (!_visible) return;
        var s = SpeakerService.Current;
        bool isPaired = s?.Session.PeerName is not null, receiving = s?.Player.IsReceiving == true;
        if (s is not null) s.Session.PairingOpen = true; // only while this screen is open
        if (s?.Pairing is { } p && p != _asked) { _asked = p; _answering = false; _note.Text = ""; }
        else if (s?.Pairing is null && _asked is not null && !_answering) { _asked = null; _note.Text = "PC đã từ chối hoặc mất kết nối. Bạn thử lại nhé."; }
        Say(_status, s?.Status ?? "Đang tắt");
        if (s is not null) Detail(s); else Say(_detail, "");
        Show(_level, receiving);
        Show(_takeBack, s?.Yielded == true);
        Show(_pairing, _asked is not null);
        _code.Text = _asked?.Code.Insert(3, " ");
        _same.Enabled = _different.Enabled = !_answering;
        Show(_note, _note.Text?.Length > 0);
        var ip = Phone.Addresses(this);
        _how.Text = s is null ? "" : isPaired
            ? receiving ? "" : "Trên PC, ở mục Âm thanh, chọn Máy kia để nghe ở đây. Nếu PC có hai máy phụ thì chọn điện thoại này."
            : $"Điện thoại và PC phải dùng chung mạng Wi-Fi.\n\n1. Trên PC, mở Deskmate.\n2. Chọn Máy chính, hoặc bấm Thêm máy phụ nếu đã ghép với máy khác.\n3. Chọn \"{Phone.Name(this)}\" trong danh sách."
              + (ip.Length > 0 ? $"\n\nKhông thấy tên? Nhập địa chỉ {ip} trên PC." : "");
        Show(_how, _how.Text?.Length > 0 && _asked is null);
        Show(_paired, isPaired && _asked is null);
        _filling = true; _lowDelay.Checked = s?.Settings.Current.LowDelay == true; _filling = false;
        _onOff.Text = s is null ? "Bật" : "Dừng";
        Show(_onOff, _asked is null);
    });

    async void Answer(bool same)
    {
        if (SpeakerService.Current is not { } s || _asked is not { } p) return;
        _answering = true;
        _note.Text = same ? "Đang chờ PC xác nhận…" : "";
        Refresh();
        bool ok = await s.AnswerAsync(p, same);
        if (_asked != p) return;
        (_asked, _answering) = (null, false);
        _note.Text = ok ? "" : same ? "PC chưa xác nhận. Bạn thử ghép lại nhé." : "Đã hủy vì hai mã không khớp. Nếu thử lại vẫn khác nhau, có thể có máy lạ trong mạng.";
        Refresh();
    }

    void Forget() => new AlertDialog.Builder(this).SetTitle("Quên PC này?")!.SetMessage("Muốn dùng lại, bạn phải ghép đôi lại từ đầu.")!
        .SetNegativeButton("Hủy", (_, _) => { })!.SetPositiveButton("Quên", (_, _) => { if (SpeakerService.Current is { } s) Task.Run(s.Session.ForgetPeer); })!.Show();

    void OnOff()
    {
        if (SpeakerService.Current is null) SpeakerService.Start(this);
        else { SpeakerService.Stopped = true; StopService(new Intent(this, typeof(SpeakerService))); }
    }

    async Task LookForUpdate()
    {
        var own = PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName;
        if (await NewVersion.AfterAsync(own) is not { } latest) return;
        _update.Text = $"Có bản mới {latest}. Mở trang tải";
        _update.Visibility = ViewStates.Visible;
    }
}
