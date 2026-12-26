using System.Net;
using System.Security.Cryptography;
using Connector.Platform.Os;
namespace Connector.Tests;

public sealed class UpdaterTests : IDisposable
{
    sealed class FakeGitHub(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(answer(r.RequestUri!));
    }

    static readonly byte[] Setup = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i * 31))];
    const string Good = "https://github.com/ngocanh0202/Deskmate/releases/download/v1.2.0/Deskmate-Setup.exe";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    static string Json(string tag = "v1.2.0", string url = Good, string? digest = null, string name = "Deskmate-Setup.exe") =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"{{name}}","browser_download_url":"{{url}}","digest":"{{digest ?? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Setup))}}"}]}""";
    Updater New(string json, string current = "1.1.9", HttpStatusCode status = HttpStatusCode.OK) => new(
        new FakeGitHub(u => u.Host == "api.github.com" ? new(status) { Content = new StringContent(json) } : u.AbsolutePath.EndsWith(".json") ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) }),
        Version.Parse(current), _dir);

    [Theory, InlineData("1.1.9", true), InlineData("1.2.0", false), InlineData("1.10.0", false), InlineData("0.9.0", true)]
    public async Task Offers_only_newer_versions(string current, bool offered) =>
        Assert.Equal(offered, await New(Json(), current).CheckAsync(Ct) is not null);

    [Fact] public async Task No_release_yet_means_no_update() => Assert.Null(await New("{}", status: HttpStatusCode.NotFound).CheckAsync(Ct));
    [Fact] public async Task A_release_without_our_installer_is_skipped() => Assert.Null(await New(Json(name: "source.zip")).CheckAsync(Ct));
    [Fact] public async Task A_download_from_elsewhere_is_skipped() => Assert.Null(await New(Json(url: "https://example.com/Deskmate-Setup.exe")).CheckAsync(Ct));
    [Fact] public async Task A_release_without_a_checksum_is_skipped() => Assert.Null(await New(Json(digest: "")).CheckAsync(Ct));

    [Theory, InlineData(HttpStatusCode.Forbidden, "{}"), InlineData(HttpStatusCode.OK, "not json"), InlineData(HttpStatusCode.OK, "[]")]
    public async Task Trouble_is_one_kind_of_error(HttpStatusCode status, string body) =>
        await Assert.ThrowsAsync<DownloadException>(() => New(body, status: status).CheckAsync(Ct));

    static HttpResponseMessage Text(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body) };
    static readonly string Sha = Convert.ToHexStringLower(SHA256.HashData(Setup));
    Updater WithFile(Func<HttpResponseMessage> file, Func<HttpResponseMessage> api) => new(
        new FakeGitHub(u => u.Host == "api.github.com" ? api() : u.AbsolutePath.EndsWith("/latest/download/latest.json") ? file() : new(HttpStatusCode.NotFound)), new(1, 1, 9), _dir);

    [Fact]
    public async Task The_release_file_is_enough_without_the_limited_api()
    {
        var u = WithFile(() => Text(HttpStatusCode.OK, $$"""{"version":"1.2.0","sha256":"{{Sha}}"}"""), () => throw new InvalidOperationException("not needed"));
        Assert.Equal(new UpdateInfo(new(1, 2, 0), Good, Sha), await u.CheckAsync(Ct));
    }

    [Theory, InlineData("{}"), InlineData("not json"), InlineData("{\"version\":\"1.2.0\",\"sha256\":\"12\"}")]
    public async Task A_bad_release_file_falls_back_to_the_api(string body) =>
        Assert.Equal(new(1, 2, 0), (await WithFile(() => Text(HttpStatusCode.OK, body), () => Text(HttpStatusCode.OK, Json())).CheckAsync(Ct))!.Version);

    const string PhoneFile = "https://github.com/ngocanh0202/Deskmate/releases/download/v1.2.0/Deskmate.apk";

    [Fact]
    public async Task A_phone_gets_its_own_file_and_checksum()
    {
        var u = new Updater(new FakeGitHub(_ => Text(HttpStatusCode.OK, $$"""{"version":"1.2.0","sha256":"{{new string('0', 64)}}","apkSha256":"{{Sha}}"}""")), new(1, 1, 9), _dir, UpdateFile.Phone);
        Assert.Equal(new UpdateInfo(new(1, 2, 0), PhoneFile, Sha), await u.CheckAsync(Ct));
    }

    [Fact] // as in 0.7.0
    public async Task A_release_file_without_the_phones_checksum_falls_back_to_the_api()
    {
        var u = new Updater(new FakeGitHub(r => r.Host == "api.github.com" ? Text(HttpStatusCode.OK, Json(url: PhoneFile, name: "Deskmate.apk")) : Text(HttpStatusCode.OK, $$"""{"version":"1.2.0","sha256":"{{new string('0', 64)}}"}""")),
            new(1, 1, 9), _dir, UpdateFile.Phone);
        Assert.Equal(new UpdateInfo(new(1, 2, 0), PhoneFile, Sha), await u.CheckAsync(Ct));
    }

    [Fact]
    public async Task A_used_up_limit_says_when_to_try_again()
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var u = WithFile(() => throw new HttpRequestException("down"), () =>
        {
            var r = Text(HttpStatusCode.Forbidden, "{}");
            r.Headers.Add("X-RateLimit-Remaining", "0"); r.Headers.Add("X-RateLimit-Reset", "1800000000");
            return r;
        });
        Assert.Equal(at, (await Assert.ThrowsAsync<DownloadException>(() => u.CheckAsync(Ct))).RetryAt);
    }

    [Fact]
    public async Task Downloads_the_exact_file_and_reports_progress()
    {
        var u = New(Json());
        double last = 0;
        var file = await u.DownloadAsync((await u.CheckAsync(Ct))!, p => last = p, Ct);
        Assert.Equal(Setup, File.ReadAllBytes(file));
        Assert.Equal(1, last);
    }

    sealed class Silent : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) { await Task.Delay(-1, ct); return 0; }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_download_that_stalls_ends_with_an_error()
    {
        var u = new Updater(new FakeGitHub(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new Silent()) }), new(1, 0), _dir) { StallLimit = TimeSpan.FromMilliseconds(200) };
        await Assert.ThrowsAsync<DownloadException>(() => u.DownloadAsync(new(new(2, 0), Good, new('0', 64)), _ => { }, Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct));
    }

    /// <summary>Started as admin, the installer could only open the new version as admin too.</summary>
    [Fact]
    public void The_installer_asks_for_admin_rights_itself()
    {
        var start = Updater.InstallerStart("x.exe");
        Assert.Equal("", start.Verb);
        Assert.Contains("/relaunch=1", start.Arguments);
    }

    [Fact]
    public async Task A_changed_file_is_deleted_and_refused()
    {
        var u = New(Json(digest: "sha256:" + new string('0', 64)));
        var info = (await u.CheckAsync(Ct))!;
        await Assert.ThrowsAsync<DownloadException>(() => u.DownloadAsync(info, _ => { }, Ct));
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
