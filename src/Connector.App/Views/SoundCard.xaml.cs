using Connector.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class SoundCard : UserControl
{
    public SoundViewModel Vm { get; } = new();
    public SoundCard()
    {
        InitializeComponent();
        Unloaded += (_, _) => Vm.Dispose();
    }

    async void OnVirtual(object s, RoutedEventArgs e)
    {
        bool yes = await AskFirstCable(this, Vm.Virtual.Installed);
        if (yes) Vm.Virtual.OpenSetup();
    }

    void OnBluetooth(object s, RoutedEventArgs e) => CardState.OpenSettings("bluetooth");

    /// <summary>Explains whose driver this is before installing or removing it.</summary>
    internal static Task<bool> AskFirstCable(FrameworkElement on, bool installed) => installed
            ? Dialogs.ConfirmAsync(on, "Gỡ loa ảo VB-CABLE?", "Phần mềm khác đang dùng VB-CABLE cũng sẽ mất nó. Deskmate sẽ mở cửa sổ của VB-Audio và Windows sẽ hỏi quyền admin. Bạn bấm Remove Driver, rồi khởi động lại máy.", "Tiếp tục")
            : Dialogs.ConfirmAsync(on, "Cài loa ảo VB-CABLE?", "Đây là driver của hãng VB-Audio (www.vb-cable.com), không phải của Deskmate. Nó miễn phí cho cá nhân, và hãng mời bạn ủng hộ nếu thấy hữu ích.\n\nDeskmate sẽ tải bộ cài từ trang của hãng, kiểm tra rồi mở nó. Windows sẽ hỏi quyền admin. Bạn bấm Install Driver, rồi khởi động lại máy.", "Tiếp tục");
}
