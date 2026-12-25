// Throwaway: does WASAPI loopback still carry sound while the endpoint is muted?
using NAudio.CoreAudioApi;
using NAudio.Wave;

Console.OutputEncoding = System.Text.Encoding.UTF8;
using var en = new MMDeviceEnumerator();
foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active | DeviceState.Unplugged))
    Console.WriteLine($"device: {d.FriendlyName} [{d.State}]");
if (!en.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) { Console.WriteLine("NO RENDER DEVICE"); Wait(); return; }

using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
Console.WriteLine($"default: {dev.FriendlyName}, volume {dev.AudioEndpointVolume.MasterVolumeLevelScalar:P0}, muted {dev.AudioEndpointVolume.Mute}");
bool original = dev.AudioEndpointVolume.Mute;
try
{
    using var tone = new WasapiOut(dev, AudioClientShareMode.Shared, true, 50);
    tone.Init(new Sine());
    tone.Play();
    Console.WriteLine($"RMS unmuted: {Measure(false):F5}");
    Console.WriteLine($"RMS muted:   {Measure(true):F5}");
}
finally { dev.AudioEndpointVolume.Mute = original; }
Console.WriteLine($"mute restored: {dev.AudioEndpointVolume.Mute == original}");
Wait();

double Measure(bool mute)
{
    dev.AudioEndpointVolume.Mute = mute;
    Thread.Sleep(500);
    double sum = 0; long n = 0;
    using var cap = new WasapiLoopbackCapture(dev);
    if (cap.WaveFormat.BitsPerSample != 32) Console.WriteLine($"unexpected format {cap.WaveFormat}");
    cap.DataAvailable += (_, e) =>
    {
        for (int i = 0; i + 4 <= e.BytesRecorded; i += 4) { float f = BitConverter.ToSingle(e.Buffer, i); sum += f * f; n++; }
    };
    cap.StartRecording(); Thread.Sleep(3000); cap.StopRecording(); Thread.Sleep(200);
    return n == 0 ? 0 : Math.Sqrt(sum / n);
}
static void Wait() { if (!Console.IsInputRedirected) { Console.WriteLine("Press Enter to close"); Console.ReadLine(); } }

sealed class Sine : IWaveProvider
{
    long t;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public int Read(Span<byte> b)
    {
        for (int i = 0; i + 8 <= b.Length; i += 8, t++)
        {
            float s = (float)(0.05 * Math.Sin(2 * Math.PI * 440 * t / 48000));
            BitConverter.TryWriteBytes(b[i..], s); BitConverter.TryWriteBytes(b[(i + 4)..], s);
        }
        return b.Length;
    }
}
