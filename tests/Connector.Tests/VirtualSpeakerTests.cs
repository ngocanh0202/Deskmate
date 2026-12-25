using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Connector.Platform.Audio;
using Connector.Platform.Os;
using NAudio.Wave;
namespace Connector.Tests;

public sealed class VirtualSpeakerTests : IDisposable
{
    sealed class Site(byte[] file) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
    }

    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    static byte[] Zip()
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var name in (string[])["VBCABLE_Setup_x64.exe", "driver.sys"])
                using (var w = new StreamWriter(z.CreateEntry(name).Open())) w.Write("not a program: " + name);
        return m.ToArray();
    }

    [Theory]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)", true), InlineData("CABLE In 16ch (VB-Audio Virtual Cable)", true)]
    [InlineData("Speakers (Senary Audio)", false), InlineData("LG TV (HD Audio)", false)]
    public void Knows_speakers_nobody_can_hear(string name, bool isVirtual) => Assert.Equal(isVirtual, VirtualSpeaker.IsVirtual(name));

    [Fact]
    public async Task A_changed_package_is_refused_and_nothing_is_left()
    {
        await Assert.ThrowsAsync<DownloadException>(() => new VirtualSpeaker(new Site(Zip()), _dir).OpenSetupAsync(_ => { }, Ct));
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public void Unpacked_files_cannot_be_changed_before_the_setup_reads_them()
    {
        var bytes = Zip();
        Directory.CreateDirectory(_dir);
        var zip = Path.Combine(_dir, "p.zip");
        File.WriteAllBytes(zip, bytes);
        var held = new List<FileStream>();
        var setup = new VirtualSpeaker(new Site(bytes), _dir) { Sha256 = Convert.ToHexString(SHA256.HashData(bytes)) }.Unpack(zip, Path.Combine(_dir, "files"), held);
        Assert.Equal("not a program: VBCABLE_Setup_x64.exe", File.ReadAllText(setup));
        Assert.Throws<IOException>(() => File.WriteAllText(setup, "changed"));
        Assert.Throws<IOException>(() => File.Delete(Path.Combine(_dir, "files", "driver.sys")));
        held.ForEach(f => f.Dispose());
    }

    /// <summary>For a machine without speakers where VB-CABLE was just installed. GitHub runs it; see virtual-speaker.yml.</summary>
    [Fact(Explicit = true)]
    public async Task Sound_can_be_taken_from_the_virtual_speaker()
    {
        Assert.True(VirtualSpeaker.IsInstalled);
        Assert.True(VirtualSpeaker.AnyOutput());
        using (var devices = new DeviceWatcher()) Assert.Empty(devices.Current.Speakers);
        var speakers = new WindowsEndpointMute();
        var id = speakers.DefaultDeviceId()!;
        Assert.True(speakers.IsVirtual(id));

        int port; using (var u = new System.Net.Sockets.UdpClient(0)) port = ((IPEndPoint)u.Client.LocalEndPoint!).Port;
        var key = new byte[32];
        using var receiver = new AudioReceiver(port, key, IPAddress.Loopback, play: false);
        using var sender = new AudioFrameSender(new(IPAddress.Loopback, port), key);
        var capture = new LoopbackCapture();
        capture.Start(id, sender);
        Assert.True(capture.Running);
        using var player = await new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithLatency(50).BuildAsync();
        player.Init(new Tone());
        player.Play();
        await Task.Delay(1500, Ct);
        var heard = new short[48 * 2 * 40];
        receiver.Buffer.Read(heard);
        capture.Stop();
        double rms = Math.Sqrt(heard.Average(s => (double)s * s));
        TestContext.Current.SendDiagnosticMessage($"RMS {rms}");
        Assert.InRange(rms, 1000, 20000);
    }

    sealed class Tone : IWaveProvider
    {
        int _n;
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(Span<byte> b)
        {
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(b);
            for (int i = 0; i < s.Length; i++) s[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * (_n++ / 2) / 48000));
            return b.Length;
        }
    }
}
