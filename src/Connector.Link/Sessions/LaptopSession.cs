using System.Collections.Concurrent;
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
        _listener.RemoteConnected += l => { if (RemoteConnected is { } h) h(l); else l.Dispose(); };
        _listener.FilesConnected += OnFiles;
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

    RemoteInfo _remote = new(false, "");
    /// <summary>What the PC is to know about controlling this machine from afar. Decides whether it is let in.</summary>
    public RemoteInfo Remote
    {
        get => _remote;
        set { _listener.RemoteAllowed = value.Allowed; if (value != _remote) Send(_remote = value); }
    }
    /// <summary>Lets nobody in any more, without telling the PC: this machine is about to go, not its user's permission.</summary>
    public void CloseRemote() => _listener.RemoteAllowed = false;
    public event Action<RemoteLink>? RemoteConnected;
    /// <summary>For a connection that came through a tunnel.</summary>
    public void AcceptRemote(Stream stream) => _listener.AcceptRemote(stream);

    static readonly TimeSpan FilesLimit = TimeSpan.FromSeconds(10);
    readonly ConcurrentDictionary<long, TaskCompletionSource<FileLink>> _wanted = new();

    /// <summary>Only the PC can open connections, so it is asked to.</summary>
    public override async Task<FileLink> OpenFilesAsync(long offer, CancellationToken ct)
    {
        if (State != LinkState.Connected) throw new IOException("The PC is not connected.");
        long token;
        do token = Random.Shared.NextInt64(); while (token == 0);
        var answer = _wanted[token] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            Send(new FilesWanted(offer, token));
            return await answer.Task.WaitAsync(FilesLimit, ct).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            if (!answer.TrySetCanceled(CancellationToken.None) && answer.Task.IsCompletedSuccessfully) answer.Task.Result.Dispose(); // it came just too late
            if (e is TimeoutException) throw new IOException("The PC does not answer.", e);
            throw;
        }
        finally { _wanted.TryRemove(token, out _); }
    }

    void OnFiles(FilesHello hello, FileLink link)
    {
        if (hello.Token == 0) RequestFiles(hello.Offer, link);
        else if (!_wanted.TryRemove(hello.Token, out var t) || !t.TrySetResult(Track(link))) link.Dispose();
    }

    protected override void OnLinkUp() { SendLayout(); Send(_remote); }
    void SendLayout() => Send(new LayoutMsg(_layout.Current.Monitors));

    public async Task<bool> ConfirmPairAsync(PairingSession pairing, bool accept, CancellationToken ct)
    {
        var earlier = Settings.Current.Peer?.CertSha256Hex;
        if (!await ConfirmAsync(pairing, accept, null, ct).ConfigureAwait(false)) return false;
        if (pairing.PeerCertSha256Hex != earlier) Settings.Update(WithoutRemote);
        CloseChannel(); CloseFiles(); // an earlier PC loses access at once
        _listener.PairedCert = pairing.PeerCertSha256Hex;
        State = LinkState.Searching;
        return true;
    }

    /// <summary>The permission was for one PC.</summary>
    static AppSettings WithoutRemote(AppSettings s) => s with { AllowRemote = false, RemoteInternet = false, RemoteToken = null };

    public override void ForgetPeer()
    {
        _listener.PairedCert = null;
        Settings.Update(WithoutRemote);
        base.ForgetPeer();
    }

    public override async ValueTask DisposeAsync()
    {
        _layout.Changed -= SendLayout;
        _listener.Dispose();
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
