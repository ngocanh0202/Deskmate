using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Connector.Core.Screen;
using SharpGen.Runtime;
using Vortice.Direct3D11;

namespace Connector.Platform.Screen;

/// <summary>Where pictures end up. Used from one thread.</summary>
public interface IPictureTarget : IDisposable
{
    Gpu Gpu { get; }
    /// <summary>Drawn into before each <see cref="Show"/>, in BGRA.</summary>
    ID3D11Texture2D Picture { get; }
    void Show();
}

/// <summary>Waits for one <see cref="ScreenStreamer"/> and shows what it sends. Owns the target.</summary>
public sealed class ScreenViewer : IDisposable
{
    static readonly byte[] Shown = [], NeedsKey = [1];
    static readonly TimeSpan FirstLimit = TimeSpan.FromSeconds(1);

    readonly TcpListener _listener;
    readonly ScreenRecords _records;
    readonly Thread _thread;
    volatile TcpClient? _client;
    volatile bool _stop;
    int _ended;

    /// <exception cref="SocketException">The port is in use.</exception>
    public ScreenViewer(int port, byte[] key, IPAddress from, int width, int height, IPictureTarget target)
    {
        Target = target;
        _records = new(key);
        _listener = new(IPAddress.Any, port);
        _listener.Start();
        _thread = new(() =>
        {
            try { Run(from, width, height); }
            catch (Exception e) { if (!_stop) Trace.TraceWarning("Shown screen: " + e); }
            finally { _listener.Stop(); _client?.Dispose(); End(); target.Dispose(); }
        }) { IsBackground = true, Name = "Shown screen", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public IPictureTarget Target { get; }
    /// <summary>The other side stopped sending. Raised once, on a background thread, and not after <see cref="Dispose"/>.</summary>
    public event Action? Ended;

    void Run(IPAddress from, int width, int height)
    {
        NetworkStream stream;
        while (true)
        {
            var client = _listener.AcceptTcpClient();
            _client = client;
            if (_stop) return;
            if (IsExpected(client, from)) { stream = client.GetStream(); break; }
            client.Dispose();
        }
        _listener.Stop();
        _ = SetThreadExecutionState(0x80000003); // nobody touches this machine, but its screen must stay on; ends with this thread
        var decoder = new VideoDecoder(Target.Gpu, width, height);
        try
        {
            bool lost = false;
            ulong answers = 0;
            for (ulong n = 1; ScreenWire.Read(stream, _records, ScreenDirection.Picture, n) is { } frame; n++)
            {
                if (!lost || VideoEncoder.IsKeyFrame(frame))
                    try
                    {
                        lost = false;
                        if (decoder.Decode(frame, Target.Picture)) Target.Show();
                    }
                    catch (SharpGenException e)
                    {
                        Trace.TraceWarning("A picture could not be decoded: " + e.Message);
                        decoder.Dispose();
                        decoder = new(Target.Gpu, width, height); // throws, and so ends, when the graphics card is gone
                        lost = true;
                    }
                stream.Write(_records.Seal(ScreenDirection.Answer, answers++, lost ? NeedsKey : Shown));
            }
        }
        finally { decoder.Dispose(); }
    }

    /// <summary>The first record proves that it has the key. Someone else, or someone silent, must not keep the right one waiting.</summary>
    bool IsExpected(TcpClient client, IPAddress from)
    {
        try
        {
            if (client.Client.RemoteEndPoint is not IPEndPoint { Address: var a } || !a.Equals(from)) return false;
            client.NoDelay = true;
            client.ReceiveTimeout = (int)FirstLimit.TotalMilliseconds;
            if (ScreenWire.Read(client.GetStream(), _records, ScreenDirection.Picture, 0) is null) return false;
            client.ReceiveTimeout = 0;
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint SetThreadExecutionState(uint state);

    void End() { if (Interlocked.Exchange(ref _ended, 1) == 0) Ended?.Invoke(); }

    public void Dispose()
    {
        Interlocked.Exchange(ref _ended, 1);
        _stop = true;
        _listener.Stop();
        _client?.Dispose();
        if (Thread.CurrentThread != _thread) _thread.Join(5000);
    }
}
