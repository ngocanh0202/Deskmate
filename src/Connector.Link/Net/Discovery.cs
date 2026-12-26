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
    static readonly byte[] Question = "DESKMATE?1"u8.ToArray(), Answer = "DESKMATE!1"u8.ToArray(),
        WiredQuestion = "DESKMATE?2"u8.ToArray(), WiredAnswer = "DESKMATE!2"u8.ToArray();
    const int MaxWired = 4;
    static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(2);

    /// <summary>Answers questions until cancelled, then returns normally.</summary>
    public static async Task RespondAsync(string machineName, int port, CancellationToken ct, Func<IPAddress[]>? wired = null)
    {
        wired ??= WiredAddresses;
        using var udp = Open(new IPEndPoint(IPAddress.Any, port));
        byte[] reply = [.. Answer, .. Encoding.UTF8.GetBytes(machineName)];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                if (r.Buffer.AsSpan().SequenceEqual(Question)) await udp.SendAsync(reply, r.RemoteEndPoint, ct).ConfigureAwait(false);
                else if (r.Buffer.AsSpan().SequenceEqual(WiredQuestion))
                    await udp.SendAsync((byte[])[.. WiredAnswer, .. Encoding.ASCII.GetBytes(string.Join(',', wired().Take(MaxWired)))], r.RemoteEndPoint, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is SocketException or NetworkInformationException) { }
        }
    }

    /// <summary>Asks every 2 seconds on every IPv4 interface. Each laptop is reported once per search.</summary>
    public static async IAsyncEnumerable<FoundLaptop> SearchAsync(int port, [EnumeratorCancellation] CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var results = Channel.CreateUnbounded<FoundLaptop>();
        var asking = Task.Run(() => AskLoop(port, Question, r =>
        {
            if (r.Buffer.AsSpan().StartsWith(Answer))
                results.Writer.TryWrite(new(Handshake.CleanName(Encoding.UTF8.GetString(r.Buffer.AsSpan(Answer.Length))), r.RemoteEndPoint.Address));
        }, stop.Token), CancellationToken.None);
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

    /// <summary>Asks the laptops nearby which of their addresses are on a network cable. Hints too: whoever is there must still prove who it is.</summary>
    public static async Task<IPAddress[]> AskWiredAsync(int port, TimeSpan wait, CancellationToken ct)
    {
        var found = new HashSet<IPAddress>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(wait);
        await AskLoop(port, WiredQuestion, r =>
        {
            if (!r.Buffer.AsSpan().StartsWith(WiredAnswer)) return;
            foreach (var text in Encoding.ASCII.GetString(r.Buffer.AsSpan(WiredAnswer.Length)).Split(',').Take(MaxWired))
                if (IPAddress.TryParse(text, out var a) && IsLocal(a)) lock (found) if (found.Count < 2 * MaxWired) found.Add(a);
        }, stop.Token).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        lock (found) return [.. found];
    }

    /// <summary>Home networks only, so a forged answer cannot send us out to the Internet.</summary>
    internal static bool IsLocal(IPAddress a) => a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes() is var b
        && (b[0] is 10 or 127 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 169 && b[1] == 254));

    /// <summary>This machine's addresses on real network cables, without the ones virtual machines, VPNs and Bluetooth make up.</summary>
    internal static IPAddress[] WiredAddresses() =>
    [
        .. from n in NetworkInterface.GetAllNetworkInterfaces()
           where n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet && !IsMadeUp(n.Description)
           from a in n.GetIPProperties().UnicastAddresses
           where a.Address.AddressFamily == AddressFamily.InterNetwork
           select a.Address,
    ];

    internal static bool IsMadeUp(string adapter) => ((string[])["Virtual", "Hyper-V", "VMware", "VPN", "TAP-", "Tunnel", "Bluetooth"])
        .Any(w => adapter.Contains(w, StringComparison.OrdinalIgnoreCase));

    static async Task AskLoop(int port, byte[] question, Action<UdpReceiveResult> answered, CancellationToken ct)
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
                            _ = Listen(udp, answered, ct);
                        }
                        await udp.SendAsync(question, new IPEndPoint(target, port), ct).ConfigureAwait(false);
                    }
                    catch (SocketException) { } // this interface is not usable right now
                }
                await Task.Delay(AskEvery, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        finally { foreach (var s in sockets.Values) s.Dispose(); }
    }

    static async Task Listen(UdpClient udp, Action<UdpReceiveResult> answered, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                answered(await udp.ReceiveAsync(ct).ConfigureAwait(false));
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
        if (OperatingSystem.IsWindows()) udp.Client.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null);
        return udp;
    }
}
