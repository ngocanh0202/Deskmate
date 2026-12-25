using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Connector.App;

public static class LocalAddresses
{
    /// <summary>IPv4 addresses on networks that have a gateway, which leaves out virtual machine networks.</summary>
    public static string Text
    {
        get
        {
            var all = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Select(n => n.GetIPProperties())
                .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                .SelectMany(p => p.UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString());
            var text = string.Join(", ", all);
            return text.Length == 0 ? "chưa có mạng" : text;
        }
    }
}
