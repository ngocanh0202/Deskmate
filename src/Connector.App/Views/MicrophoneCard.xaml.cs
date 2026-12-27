using Connector.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class MicrophoneCard : UserControl
{
    public MicrophoneViewModel Vm { get; } = new();
    static bool _offered; // once each time the app runs

    public MicrophoneCard()
    {
        InitializeComponent();
        Vm.PropertyChanged += (_, _) => Offer();
        Unloaded += (_, _) => Vm.Dispose();
    }

    /// <summary>Asks to install the missing cable without waiting for the user to find the button.</summary>
    async void Offer()
    {
        if (_offered || !Vm.ShouldOffer) return;
        _offered = true;
        App.ShowMainWindow();
        for (int i = 0; i < 20 && !IsLoaded; i++) await Task.Delay(100);
        if (!IsLoaded || !Vm.ShouldOffer) return;
        try { if (!await Ask()) App.Host.Settings.Update(s => s with { CableDeclined = true }); }
        catch (System.Runtime.InteropServices.COMException) { } // another question is open; the button is still there
    }

    async void OnTest(object s, RoutedEventArgs e) => await Vm.TestAsync();

    async void OnFix(object s, RoutedEventArgs e)
    {
        if (Vm.FixPage is { } page) CardState.OpenSettings(page);
        else await Ask();
    }

    async void OnCable(object s, RoutedEventArgs e) => await Ask();

    async Task<bool> Ask()
    {
        var cable = Vm.Cable;
        bool yes = !Vm.IsSecond ? await SoundCard.AskFirstCable(this, cable.Installed)
            : cable.Installed ? await Dialogs.ConfirmAsync(this, "Gỡ cáp ảo thứ hai?", "Sau khi gỡ Virtual Audio Cable Lite, máy này có thể không nhận được micro của máy kia nữa. Windows sẽ hỏi quyền admin.", "Tiếp tục")
            : await Dialogs.ConfirmAsync(this, "Cài cáp ảo thứ hai?", "Đây là Virtual Audio Cable Lite của Eugene Muzychenko (vac.muzychenko.net), không phải của Deskmate. Bản này miễn phí, chỉ được dùng ở nhà, không dùng cho công việc kiếm tiền.\n\nDeskmate sẽ tải bộ cài từ trang của tác giả, kiểm tra rồi mở nó. Windows sẽ hỏi quyền admin. Bạn bấm Yes, I accept, Install. Khi nó hỏi về thiết bị mặc định, bấm No.", "Tiếp tục");
        if (yes) cable.OpenSetup();
        return yes;
    }
}
