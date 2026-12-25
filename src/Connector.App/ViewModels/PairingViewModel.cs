using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using Connector.Platform.Net;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>Finding the other machine, then comparing the code. Both roles use it. UI thread only.</summary>
public sealed partial class PairingViewModel : ObservableObject, IDisposable
{
    readonly CancellationTokenSource _stop = new();
    PairingSession? _pairing;

    public PairingViewModel()
    {
        Error = App.Host.StartError ?? "";
        if (App.Host.Laptop is { } laptop)
        {
            laptop.PairingStarted += OnIncoming;
            laptop.PairingOpen = true;
        }
        else _ = Search();
        _ = ShowHelpLater();
    }

    /// <summary>The link that gets the machine being paired.</summary>
    readonly PcSession? _pc = App.Host.AddingSecond ? App.Host.Pc2 : App.Host.Pc;
    public bool IsAdding { get; } = App.Host.AddingSecond;
    public bool IsNotAdding => !IsAdding;
    public string Title => IsAdding ? "Thêm máy phụ" : "Ghép đôi hai máy";
    public void GoBack() => App.Host.AddSecond(false);
    public bool IsPc => _pc is not null;
    public bool IsLaptop => !IsPc;
    public string MachineName => Environment.MachineName;
    public string Addresses => LocalAddresses.Text;
    public ObservableCollection<FoundLaptop> Found { get; } = [];

    [ObservableProperty] public partial string Address { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] public partial string Error { get; set; }
    [ObservableProperty] public partial bool ShowHelp { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsComparing), nameof(IsFinding), nameof(PeerName))] public partial string Code { get; set; } = "";
    /// <summary>The user has answered and the other machine has not.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAnswer))] public partial bool IsWaiting { get; set; }

    public bool HasError => Error.Length > 0;
    public bool IsComparing => Code.Length > 0;
    public bool IsFinding => !IsComparing;
    public bool CanAnswer => !IsWaiting;
    public string PeerName => _pairing?.PeerName ?? "";

    async Task Search()
    {
        try
        {
            await foreach (var f in _pc!.SearchAsync(_stop.Token))
            {
                if (IsAdding && App.Host.Pc is { State: LinkState.Connected } first && f.Name == first.PeerName) continue; // already here
                Found.Add(f);
                ShowHelp = false;
            }
        }
        catch (OperationCanceledException) { }
    }

    async Task ShowHelpLater()
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (!_stop.IsCancellationRequested && Found.Count == 0 && !IsComparing) ShowHelp = true;
    }

    public void ConnectTyped()
    {
        if (IPAddress.TryParse(Address.Trim(), out var ip) && ip.AddressFamily == AddressFamily.InterNetwork) _ = Connect(ip);
        else Error = "Địa chỉ IP chưa đúng, ví dụ đúng: 192.168.1.20";
    }

    public async Task Connect(IPAddress address)
    {
        if (IsBusy) return;
        IsBusy = true; Error = "";
        try { Begin(await _pc!.BeginPairAsync(address, _stop.Token)); }
        catch (VersionMismatchException) { Error = "Hai máy đang dùng hai phiên bản Deskmate khác nhau. Hãy cài cùng một phiên bản."; }
        catch (IOException) { Error = "Không kết nối được. Trên máy phụ, hãy mở Deskmate và để ở màn hình ghép đôi."; }
        catch (OperationCanceledException) { }
        finally { IsBusy = false; }
    }

    void OnIncoming(PairingSession p) => App.OnUi(() => { if (_stop.IsCancellationRequested) p.Dispose(); else Begin(p); });

    async void Begin(PairingSession p)
    {
        _pairing = p;
        Error = ""; IsWaiting = false; ShowHelp = false;
        Code = p.Code.Insert(3, " ");
        try { await p.PeerRejected; } catch (OperationCanceledException) { return; }
        if (_pairing == p && !IsWaiting) Reset("Máy kia đã từ chối hoặc mất kết nối. Bạn thử lại nhé.");
    }

    public async void Accept()
    {
        if (_pairing is not { } p) return;
        IsWaiting = true;
        bool ok;
        try
        {
            ok = _pc is { } pc ? await pc.ConfirmPairAsync(p, true, _stop.Token) : await App.Host.Laptop!.ConfirmPairAsync(p, true, _stop.Token);
        }
        catch (OperationCanceledException) { return; }
        if (ok) App.Host.AddSecond(false); // on to the main page
        else Reset("Máy kia chưa xác nhận. Bạn thử ghép lại nhé.");
    }

    public async void Reject()
    {
        if (_pairing is not { } p) return;
        Reset("Đã hủy vì hai mã không khớp. Hãy thử lại. Nếu vẫn khác nhau, có thể có máy lạ trong mạng.");
        await p.ConfirmAsync(false, CancellationToken.None);
    }

    void Reset(string error) { _pairing = null; Code = ""; IsWaiting = false; Error = error; }

    public void Dispose()
    {
        _stop.Cancel();
        _pairing?.Dispose();
        if (App.Host.Laptop is { } laptop) { laptop.PairingOpen = false; laptop.PairingStarted -= OnIncoming; }
    }
}
