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
        new FakeGitHub(u => u.Host == "api.github.com" ? new(status) { Content = new StringContent(json) } : new(HttpStatusCode.OK) { Content = new ByteArrayContent(Setup) }),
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
        await Assert.ThrowsAsync<UpdateException>(() => New(body, status: status).CheckAsync(Ct));

    [Fact]
    public async Task Downloads_the_exact_file_and_reports_progress()
    {
        var u = New(Json());
        double last = 0;
        var file = await u.DownloadAsync((await u.CheckAsync(Ct))!, p => last = p, Ct);
        Assert.Equal(Setup, File.ReadAllBytes(file));
        Assert.Equal(1, last);
    }

    [Fact]
    public async Task A_changed_file_is_deleted_and_refused()
    {
        var u = New(Json(digest: "sha256:" + new string('0', 64)));
        var info = (await u.CheckAsync(Ct))!;
        await Assert.ThrowsAsync<UpdateException>(() => u.DownloadAsync(info, _ => { }, Ct));
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
