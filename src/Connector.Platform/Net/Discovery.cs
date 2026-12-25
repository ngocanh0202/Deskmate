using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;

namespace Connector.Platform.Net;

public sealed record FoundLaptop(string Name, IPAddress Address);

/// <summary>
/// Finds laptops on the local network. The PC broadcasts a question and laptops answer it directly,
/// so the PC needs no inbound firewall rule. Answers are only hints: pairing decides who is trusted.
/// </summary>
public static class Discovery
{
    static readonly byte[] Question = "DESKMATE?1"u8.ToArray(), Answer = "DESKMATE!1"u8.ToArray();
    static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(2);

    /// <summary>Answers questions until cancelled, then returns normally.</summary>
    public static async Task RespondAsync(string machineName, int port, CancellationToken ct)
    {
        using var udp = Open(new IPEndPoint(IPAddress.Any, port));
        byte[] reply = [.. Answer, .. Encoding.UTF8.GetBytes(machineName)];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                if (r.Buffer.AsSpan().SequenceEqual(Question)) await udp.SendAsync(reply, r.RemoteEndPoint, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { }
        }
    }

    /// <summary>Asks every 2 seconds on every IPv4 interface. Each laptop is reported once per search.</summary>
    public static async IAsyncEnumerable<FoundLaptop> SearchAsync(int port, [EnumeratorCancellation] CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var results = Channel.CreateUnbounded<FoundLaptop>();
        var asking = Task.Run(() => AskLoop(port, results.Writer, stop.Token), CancellationToken.None);
        var seen = new HashSet<FoundLaptop>();
        try
        {
            await foreach (var f in results.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                if (seen.Add(f)) yield return f;
        }
        finally
        {
            stop.Cancel();
            await asking.ConfigureAwait(false);
        }
    }

    static async Task AskLoop(int port, ChannelWriter<FoundLaptop> found, CancellationToken ct)
    {
        var sockets = new Dictionary<IPAddress, UdpClient>();
        try
        {
            while (true)
            {
                foreach (var (local, target) in Interfaces())
                {
                    try
                    {
                        if (!sockets.TryGetValue(local, out var udp))
                        {
                            sockets[local] = udp = Open(new IPEndPoint(local, 0));
                            udp.EnableBroadcast = true;
                            _ = Listen(udp, found, ct);
                        }
                        await udp.SendAsync(Question, new IPEndPoint(target, port), ct).ConfigureAwait(false);
                    }
                    catch (SocketException) { } // this interface is not usable right now
                }
                await Task.Delay(AskEvery, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally { foreach (var s in sockets.Values) s.Dispose(); }
    }

    static async Task Listen(UdpClient udp, ChannelWriter<FoundLaptop> found, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                var r = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                if (r.Buffer.AsSpan().StartsWith(Answer))
                    found.TryWrite(new(Handshake.CleanName(Encoding.UTF8.GetString(r.Buffer.AsSpan(Answer.Length))), r.RemoteEndPoint.Address));
            }
            catch (SocketException) { }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
        }
    }

    static IEnumerable<(IPAddress Local, IPAddress Broadcast)> Interfaces() =>
        from n in NetworkInterface.GetAllNetworkInterfaces()
        where n.OperationalStatus == OperationalStatus.Up
        from a in n.GetIPProperties().UnicastAddresses
        where a.Address.AddressFamily == AddressFamily.InterNetwork
        select (a.Address, IPAddress.IsLoopback(a.Address) ? a.Address : BroadcastOf(a.Address, a.IPv4Mask));

    static IPAddress BroadcastOf(IPAddress address, IPAddress mask)
    {
        byte[] a = address.GetAddressBytes(), m = mask.GetAddressBytes();
        return new([.. a.Zip(m, (x, y) => (byte)(x | ~y))]);
    }

    static UdpClient Open(IPEndPoint local)
    {
        var udp = new UdpClient(local);
        // Otherwise one "port unreachable" reply makes the next receive fail on Windows.
        const int SIO_UDP_CONNRESET = unchecked((int)0x9800000C);
        udp.Client.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null);
        return udp;
    }
}
