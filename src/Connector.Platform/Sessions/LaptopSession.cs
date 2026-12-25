using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Os;

namespace Connector.Platform.Sessions;

/// <summary>The laptop's side: waits for the paired PC and answers searches.</summary>
public sealed class LaptopSession : Session
{
    readonly LaptopListener _listener;
    readonly ILayoutSource _layout;
    internal Func<System.Net.IPAddress[]> Wired { get; set; } = Discovery.WiredAddresses;

    public LaptopSession(SettingsService settings, X509Certificate2 cert, string machineName, IDeviceSource devices, ILayoutSource layout, Ports ports)
        : base(settings, cert, machineName, devices, ports)
    {
        _layout = layout;
        _layout.Changed += SendLayout;
        _listener = new(cert, machineName, ports.Control);
        _listener.Connected += c => _ = Adopt(c);
        _listener.PairingStarted += p => { if (PairingStarted is { } h) h(p); else p.Dispose(); };
        _listener.Refused += _ => { if (State != LinkState.Connected) State = LinkState.VersionMismatch; };
    }

    public bool PairingOpen { get => _listener.PairingOpen; set => _listener.PairingOpen = value; }
    public event Action<PairingSession>? PairingStarted;

    /// <exception cref="System.Net.Sockets.SocketException">Another program uses the port.</exception>
    public override void Start()
    {
        _listener.PairedCert = Settings.Current.Peer?.CertSha256Hex;
        _listener.Start();
        _ = Task.Run(() => Discovery.RespondAsync(MachineName, Ports.Discovery, Stop.Token, Wired));
        State = Settings.Current.Peer is null ? LinkState.Disconnected : LinkState.Searching;
    }

    protected override void OnLinkUp() => SendLayout();
    void SendLayout() => Send(new LayoutMsg(_layout.Current.Monitors));

    public async Task<bool> ConfirmPairAsync(PairingSession pairing, bool accept, CancellationToken ct)
    {
        if (!await ConfirmAsync(pairing, accept, null, ct).ConfigureAwait(false)) return false;
        CloseChannel(); // an earlier PC loses access at once
        _listener.PairedCert = pairing.PeerCertSha256Hex;
        State = LinkState.Searching;
        return true;
    }

    public override void ForgetPeer()
    {
        _listener.PairedCert = null;
        base.ForgetPeer();
    }

    public override async ValueTask DisposeAsync()
    {
        _layout.Changed -= SendLayout;
        _listener.Dispose();
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
