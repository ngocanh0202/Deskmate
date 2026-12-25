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
        bool yes = Vm.Virtual.Installed
            ? await Dialogs.ConfirmAsync(this, "Gỡ loa ảo VB-CABLE?", "Phần mềm khác đang dùng VB-CABLE cũng sẽ mất nó. Deskmate sẽ mở cửa sổ của VB-Audio và Windows sẽ hỏi quyền admin. Bạn bấm Remove Driver, rồi khởi động lại máy.", "Tiếp tục")
            : await Dialogs.ConfirmAsync(this, "Cài loa ảo VB-CABLE?", "Đây là driver của hãng VB-Audio (www.vb-cable.com), không phải của Deskmate. Nó miễn phí cho cá nhân, và hãng mời bạn ủng hộ nếu thấy hữu ích.\n\nDeskmate sẽ tải bộ cài từ trang của hãng, kiểm tra rồi mở nó. Windows sẽ hỏi quyền admin. Bạn bấm Install Driver, rồi khởi động lại máy.", "Tiếp tục");
        if (yes) Vm.Virtual.OpenSetup();
    }
}
