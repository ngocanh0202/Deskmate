using System.ComponentModel;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>On the main machine: one of the machines beside it, to be controlled from a window.</summary>
public sealed class RemoteMachineViewModel : INotifyPropertyChanged, IDisposable
{
    readonly PcSession _session;
    string? _stored;
    string _text;
    bool _disposed;

    public RemoteMachineViewModel(PcSession session)
    {
        _session = session;
        _text = _stored = Stored ?? "";
        session.Changed += Refresh;
        session.Settings.Changed += Refresh;
    }

    string? Stored => (_session.Second ? _session.Settings.Current.Peer2 : _session.Settings.Current.Peer)?.RemoteLink;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Refresh() => App.OnUi(() =>
    {
        if (_disposed) return;
        if ((Stored ?? "") is var now && now != _stored) _text = _stored = now; // it said a new one; what is being typed stays otherwise
        PropertyChanged?.Invoke(this, new(string.Empty));
    });

    /// <summary>There is one, and it is not a phone.</summary>
    public bool IsThere => _session.PeerName is not null && _session.PeerDevices is not { IsSpeakerOnly: true };
    public string Name => _session.PeerName ?? "";
    public string Note => _session.State != LinkState.Connected ? "Chưa kết nối trong cùng mạng. Muốn điều khiển từ mạng khác thì cần link của máy đó."
        : _session.RemoteAllowed ? "Sẵn sàng." : "Máy này chưa bật \"Cho phép điều khiển từ xa\".";

    public string Link
    {
        get => _text;
        set
        {
            if (value == _text) return;
            _text = value;
            var link = RemoteAddress.Parse(value);
            if (link is not null || value.Trim().Length == 0) { _stored = link?.ToString() ?? ""; _session.SetRemoteLink(link); }
            Refresh();
        }
    }
    public bool IsBadLink => _text.Trim().Length > 0 && RemoteAddress.Parse(_text) is null;

    public void Open() => App.OpenRemote(_session);

    public void Dispose()
    {
        _disposed = true;
        _session.Changed -= Refresh;
        _session.Settings.Changed -= Refresh;
    }
}
