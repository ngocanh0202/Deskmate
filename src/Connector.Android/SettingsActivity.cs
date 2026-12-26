using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using Google.Android.Material.AppBar;
using Google.Android.Material.Dialog;
using Google.Android.Material.MaterialSwitch;
using AndroidSettings = Android.Provider.Settings;

namespace Connector.Android;

[Activity(Label = "Cài đặt", Exported = false, ParentActivity = typeof(MainActivity))]
public sealed class SettingsActivity : AppCompatActivity
{
    readonly Handler _ui = new(Looper.MainLooper!);
    MaterialSwitch _lowDelay = null!;
    (View Row, TextView Title, TextView About) _battery, _forget, _version;
    bool _filling;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        SetContentView(Resource.Layout.settings);
        FindViewById<MaterialToolbar>(Resource.Id.bar)!.NavigationClick += (_, _) => Finish();
        _lowDelay = FindViewById<MaterialSwitch>(Resource.Id.low_delay)!;
        _lowDelay.SaveEnabled = false; // the settings know
        _lowDelay.CheckedChange += (_, e) => { if (!_filling) SpeakerService.SettingsOf(this).Update(s => s with { LowDelay = e.IsChecked }); };
        _battery = Row("Chạy khi tắt màn hình", Battery);
        _forget = Row("Quên PC này", Forget);
        _version = Row("", Version);
    }

    (View, TextView, TextView) Row(string title, Action what)
    {
        var to = FindViewById<LinearLayout>(Resource.Id.rows)!;
        var row = LayoutInflater!.Inflate(Resource.Layout.row, to, false)!;
        to.AddView(row);
        row.Click += (_, _) => what();
        var name = row.FindViewById<TextView>(Resource.Id.title)!;
        name.Text = title;
        return (row, name, row.FindViewById<TextView>(Resource.Id.about)!);
    }

    protected override void OnStart()
    {
        base.OnStart();
        SpeakerService.Changed += Refresh;
        AppUpdate.Changed += Refresh;
        Refresh();
    }

    protected override void OnStop()
    {
        SpeakerService.Changed -= Refresh;
        AppUpdate.Changed -= Refresh;
        base.OnStop();
    }

    bool Unlimited => ((PowerManager)GetSystemService(PowerService)!).IsIgnoringBatteryOptimizations(PackageName);

    void Refresh() => _ui.Post(() =>
    {
        if (IsDestroyed) return;
        _filling = true; _lowDelay.Checked = SpeakerService.SettingsOf(this).Current.LowDelay; _filling = false;
        _battery.About.Text = Unlimited ? "Android không giới hạn Deskmate." : "Android có thể ngắt tiếng để tiết kiệm pin. Nhấn để bỏ giới hạn.";
        var pc = SpeakerService.Current?.Session.PeerName;
        _forget.Row.Visibility = pc is null ? ViewStates.Gone : ViewStates.Visible;
        _forget.About.Text = $"Đang ghép với {pc}";
        _version.Title.Text = "Phiên bản " + AppUpdate.Own(this);
        _version.About.Text = AppUpdate.Step switch
        {
            UpdateStep.Checking => "Đang kiểm tra bản mới…",
            UpdateStep.Newest => "Đây là bản mới nhất.",
            UpdateStep.Found or UpdateStep.Asking => $"Có bản {AppUpdate.Found?.Version}. Nhấn để cập nhật.",
            UpdateStep.Downloading => $"Đang tải bản {AppUpdate.Found?.Version}: {AppUpdate.Percent}%",
            UpdateStep.Failed => AppUpdate.Trouble,
            _ => "Nhấn để kiểm tra bản mới.",
        };
    });

    void Battery()
    {
        var ask = Unlimited
            ? new Intent(AndroidSettings.ActionApplicationDetailsSettings, global::Android.Net.Uri.Parse("package:" + PackageName))
            : new Intent(AndroidSettings.ActionRequestIgnoreBatteryOptimizations, global::Android.Net.Uri.Parse("package:" + PackageName));
        try { StartActivity(ask); }
        catch (ActivityNotFoundException) { StartActivity(new Intent(AndroidSettings.ActionSettings)); }
    }

    void Forget() => new MaterialAlertDialogBuilder(this).SetTitle("Quên PC này?")!.SetMessage("Muốn dùng lại, bạn phải ghép đôi lại từ đầu.")!
        .SetNegativeButton("Hủy", (_, _) => { })!.SetPositiveButton("Quên", (_, _) => { if (SpeakerService.Current is { } s) Task.Run(s.Session.ForgetPeer); })!.Show();

    void Version()
    {
        if (AppUpdate.Step is UpdateStep.Found or UpdateStep.Asking or UpdateStep.Downloading) { Finish(); return; } // the first screen has the button
        _ = AppUpdate.CheckAsync(this, asked: true);
    }
}
