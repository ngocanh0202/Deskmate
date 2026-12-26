// Plays the PC for a phone, or for an emulator whose ports are redirected here. Finds it, pairs, and sends a tone until it is ended.
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Net;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

var clock = Stopwatch.StartNew();
void Say(string s) { Console.WriteLine($"[{clock.Elapsed.TotalSeconds,6:F1}] {s}"); Console.Out.Flush(); }

var folder = args[0];
var settings = new SettingsService(new SettingsStore(folder));
var pc = new PcSession(settings, MachineCertificate.LoadOrCreate(folder), "Test PC", new NoDevices(), Ports.Default);
var up = new TaskCompletionSource();
pc.LinkUp += () => { Say("CONNECTED"); up.TrySetResult(); };
pc.LinkDown += () => Say("LOST");

if (settings.Current.Peer is null)
{
    IPAddress address = IPAddress.Loopback;
    using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
        try { await foreach (var f in pc.SearchAsync(limit.Token)) { Say($"FOUND {f.Name} at {f.Address}"); address = f.Address; break; } }
        catch (OperationCanceledException) { Say("NOT FOUND"); }
    var pairing = await pc.BeginPairAsync(address, default);
    Say($"CODE {pairing.Code.Insert(3, " ")}");
    if (args.Contains("refuse"))
    {
        await Task.Delay(4000);
        await pc.ConfirmPairAsync(pairing, false, default);
        Say("SAID NO");
        return 0;
    }
    if (!await pc.ConfirmPairAsync(pairing, true, new CancellationTokenSource(TimeSpan.FromMinutes(1)).Token)) { Say("REFUSED"); return 1; }
    Say("PAIRED");
}
else pc.Start();
await up.Task.WaitAsync(TimeSpan.FromSeconds(30));
for (int i = 0; i < 50 && (pc.PeerDevices is null || pc.LaptopAllowsControl); i++) await Task.Delay(100);
Say($"SPEAKERS {string.Join(',', pc.PeerDevices?.Speakers ?? [])} CONTROL {pc.LaptopAllowsControl}");

AudioFrameSender? sender = null;
void Begin()
{
    var key = RandomNumberGenerator.GetBytes(32);
    sender = new(new(pc.PeerAddress!, Ports.Default.Audio), key);
    pc.Send(new AudioStart(key));
    Say("PLAYING");
}
Begin();
pc.LinkUp += () => Begin();
var frame = new short[480];
long n = 0;
for (var time = Stopwatch.StartNew(); ; await Task.Delay(2))
    for (; n * 5 < time.ElapsedMilliseconds; n++)
    {
        for (int i = 0; i < 240; i++) frame[2 * i] = frame[2 * i + 1] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * (n * 240 + i) / 48000));
        sender!.Feed(MemoryMarshal.AsBytes(frame.AsSpan()));
    }

sealed class NoDevices : IDeviceSource
{
    public DeviceSnapshot Current { get; } = new([], [], ["PC"]);
    public event Action? Changed { add { } remove { } }
}
