using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Connector.Platform.Os;

namespace Connector.Android;

enum UpdateStep { Unknown, Checking, Newest, Found, Downloading, /* Android asks the user */ Asking, Failed }

/// <summary>Finds, downloads and hands over a new version. Lives as long as the app, so that turning the screen loses nothing. Used from the main thread.</summary>
static class AppUpdate
{
    public const string Page = "https://github.com/ngocanh0202/Deskmate/releases/latest";

    public static UpdateStep Step { get; private set; }
    public static UpdateInfo? Found { get; private set; }
    public static int Percent { get; private set; }
    public static string? Trouble { get; private set; }
    /// <summary>Android's own window with the question. It can only be opened while the user looks at this app.</summary>
    public static Intent? Question { get; private set; }
    public static event Action? Changed;

    static bool Busy => Step is UpdateStep.Checking or UpdateStep.Downloading or UpdateStep.Asking;
    static void Become(UpdateStep step, string? trouble = null) { (Step, Trouble) = (step, trouble); Changed?.Invoke(); }

    public static string Own(Context c) => c.PackageManager!.GetPackageInfo(c.PackageName!, 0)!.VersionName ?? "0.0.0";
    static string Folder(Context c) => System.IO.Path.Combine(c.CacheDir!.AbsolutePath, "update");
    // Android's own web client cannot be interrupted while it waits for data.
    static Updater New(Context c) => new(new SocketsHttpHandler(), Version.TryParse(Own(c), out var v) ? v : new(0, 0, 0), Folder(c), UpdateFile.Phone);

    /// <param name="asked">The user wants to know, so trouble is said too.</param>
    public static async Task CheckAsync(Context c, bool asked)
    {
        if (Busy) return;
        c = c.ApplicationContext!;
        Become(UpdateStep.Checking);
        try
        {
            Found = await Task.Run(() => New(c).CheckAsync(default));
            Become(Found is null ? UpdateStep.Newest : UpdateStep.Found);
        }
        catch (DownloadException e)
        {
            if (!asked) Become(UpdateStep.Unknown);
            else Become(UpdateStep.Failed, e.RetryAt is { } at ? $"GitHub đang giới hạn số lần hỏi. Hãy thử lại sau {at.ToLocalTime():HH:mm}." : $"Chưa kiểm tra được bản mới (lỗi: {e.Reason}). Hãy xem lại kết nối Internet.");
        }
    }

    public static async Task GetAsync(Context c)
    {
        if (Busy || Found is not { } found) return;
        c = c.ApplicationContext!;
        Percent = 0;
        Become(UpdateStep.Downloading);
        var main = SynchronizationContext.Current!;
        try
        {
            await Task.Run(async () =>
            {
                int last = 0;
                var file = await New(c).DownloadAsync(found, p =>
                {
                    int now = (int)(p * 100);
                    if (now == last) return;
                    last = now;
                    main.Post(_ => { Percent = now; if (Step == UpdateStep.Downloading) Changed?.Invoke(); }, null);
                }, default);
                HandOver(c, file);
                System.IO.File.Delete(file);
            });
            // Android answers InstallAnswer.
        }
        catch (DownloadException e) { Become(UpdateStep.Failed, $"Tải bản mới không thành công (lỗi: {e.Reason})."); }
        catch (Exception e) when (e is Java.Lang.Exception or System.IO.IOException or UnauthorizedAccessException) { Become(UpdateStep.Failed, "Không chuẩn bị được bản mới để cài. Điện thoại có thể sắp hết chỗ trống."); }
    }

    static void HandOver(Context c, string file)
    {
        var installer = c.PackageManager!.PackageInstaller;
        foreach (var old in installer.MySessions) try { installer.AbandonSession(old.SessionId); } catch (Java.Lang.SecurityException) { } // already over
        var what = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        what.SetAppPackageName(c.PackageName);
        int id = installer.CreateSession(what);
        using var session = installer.OpenSession(id);
        using (var from = System.IO.File.OpenRead(file))
        using (var to = session.OpenWrite("Deskmate.apk", 0, from.Length))
        {
            from.CopyTo(to);
            session.Fsync(to);
        }
        var flags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) flags |= PendingIntentFlags.Mutable; // Android adds its answer
        session.Commit(PendingIntent.GetBroadcast(c, id, new Intent(c, typeof(InstallAnswer)), flags)!.IntentSender);
    }

    internal static void Answered(PackageInstallStatus status, Intent? question, string? why)
    {
        Question = null;
        if (status == PackageInstallStatus.PendingUserAction) { Question = question; Become(UpdateStep.Asking); }
        else if (status == PackageInstallStatus.FailureAborted) Become(Found is null ? UpdateStep.Unknown : UpdateStep.Found); // the user said no
        else if (status == PackageInstallStatus.FailureStorage) Become(UpdateStep.Failed, "Điện thoại không đủ chỗ trống để cài bản mới.");
        else if (status != PackageInstallStatus.Success) Become(UpdateStep.Failed, $"Android không cài được bản mới ({why ?? status.ToString()}).");
    }
}

[BroadcastReceiver(Exported = false)]
public sealed class InstallAnswer : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent is null) return;
#pragma warning disable CA1422 // the newer way needs Android 13
        AppUpdate.Answered((PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure),
            intent.GetParcelableExtra(Intent.ExtraIntent) as Intent, intent.GetStringExtra(PackageInstaller.ExtraStatusMessage));
#pragma warning restore CA1422
    }
}

/// <summary>An update ends the app. If it was the PC's speaker before, it is again.</summary>
[BroadcastReceiver(Exported = false), IntentFilter([Intent.ActionMyPackageReplaced])]
public sealed class AfterUpdate : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.Action != Intent.ActionMyPackageReplaced || !SpeakerService.WasOn(context)) return;
        try { SpeakerService.Start(context); }
        catch (Java.Lang.IllegalStateException e) { global::Android.Util.Log.Warn("Deskmate", "Not started after the update: " + e.Message); }
    }
}
