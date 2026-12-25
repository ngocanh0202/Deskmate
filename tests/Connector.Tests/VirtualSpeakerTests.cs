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

    public static TheoryData<CableDriver> Drivers => [CableDriver.VbCable, CableDriver.VacLite];

    [Theory, MemberData(nameof(Drivers))]
    public async Task A_changed_package_is_refused_and_nothing_is_left(CableDriver driver)
    {
        await Assert.ThrowsAsync<DownloadException>(() => new VirtualSpeaker(new Site(Zip()), _dir, driver).OpenSetupAsync(_ => { }, Ct));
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
        var setup = new VirtualSpeaker(new Site(bytes), _dir, CableDriver.VbCable with { Sha256 = Convert.ToHexString(SHA256.HashData(bytes)) }).Unpack(zip, Path.Combine(_dir, "files"), held);
        Assert.Equal("not a program: VBCABLE_Setup_x64.exe", File.ReadAllText(setup));
        Assert.Throws<IOException>(() => File.WriteAllText(setup, "changed"));
        Assert.Throws<IOException>(() => File.Delete(Path.Combine(_dir, "files", "driver.sys")));
        held.ForEach(f => f.Dispose());
    }

    /// <summary>For a machine without speakers where VB-CABLE was just installed. GitHub runs it; see virtual-speaker.yml.</summary>
    [Fact(Explicit = true)]
    public async Task Sound_can_be_taken_from_the_virtual_speaker()
    {
        Assert.True(CableDriver.VbCable.IsInstalled);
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

    /// <summary>With both cables installed: this machine's sound goes out on one, and another machine's microphone comes in on the other.</summary>
    [Fact(Explicit = true)]
    public async Task A_microphone_from_another_machine_can_be_recorded_without_this_machines_sound()
    {
        var cable = VirtualCable.Find();
        Assert.NotNull(cable);
        Assert.True(CableDriver.VacLite.IsInstalled);
        TestContext.Current.SendDiagnosticMessage($"Microphone: {cable.Microphone}");
        int port; using (var u = new System.Net.Sockets.UdpClient(0)) port = ((IPEndPoint)u.Client.LocalEndPoint!).Port;
        var key = new byte[32];
        using var receiver = new AudioReceiver(port, key, IPAddress.Loopback, speaker: () => VirtualCable.Find()?.Speaker);
        using var sender = new AudioFrameSender(new(IPAddress.Loopback, port), key);
        using var talking = new Timer(_ => sender.Feed(_voice.Next(480)), null, 0, 10);
        using var player = await new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithLatency(50).BuildAsync();
        player.Init(new Tone()); // this machine's own sound
        player.Play();
        await Task.Delay(1000, Ct);

        using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        using var end = devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active).First(d => d.FriendlyName == cable.Microphone);
        var heard = new List<short>();
        using (var recorder = new WasapiRecorderBuilder().WithDevice(end).WithFormat(new WaveFormat(48000, 16, 2)).WithBufferLength(100).Build())
        {
            recorder.DataAvailable += (b, _, _, _) => { lock (heard) heard.AddRange(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(b)); };
            recorder.StartRecording();
            await Task.Delay(2000, Ct);
        }
        short[] left; lock (heard) left = [.. heard.Where((_, i) => i % 2 == 0).Skip(24000).Take(24000)];
        double voice = Level(left, 1000), own = Level(left, 440);
        TestContext.Current.SendDiagnosticMessage($"Voice {voice:F0}, this machine's sound {own:F0}");
        Assert.InRange(voice, 1000, 10000);
        Assert.InRange(own, 0, voice / 50);
    }

    readonly Tone _voice = new(1000);
    static double Level(short[] s, double hz)
    {
        double re = 0, im = 0;
        for (int i = 0; i < s.Length; i++) { re += s[i] * Math.Cos(2 * Math.PI * hz * i / 48000); im += s[i] * Math.Sin(2 * Math.PI * hz * i / 48000); }
        return 2 * Math.Sqrt(re * re + im * im) / Math.Max(1, s.Length);
    }

    sealed class Tone(double hz = 440) : IWaveProvider
    {
        public byte[] Next(int frames) { var b = new byte[frames * 4]; Read(b); return b; }
        int _n;
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(Span<byte> b)
        {
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(b);
            for (int i = 0; i < s.Length; i++) s[i] = (short)(8000 * Math.Sin(2 * Math.PI * hz * (_n++ / 2) / 48000));
            return b.Length;
        }
    }
}
