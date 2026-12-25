using Connector.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class MicrophoneCard : UserControl
{
    public MicrophoneViewModel Vm { get; } = new();
    public MicrophoneCard()
    {
        InitializeComponent();
        Unloaded += (_, _) => Vm.Dispose();
    }

    async void OnCable(object s, RoutedEventArgs e)
    {
        var cable = Vm.Cable;
        bool yes = !Vm.IsSecond ? await SoundCard.AskFirstCable(this, cable.Installed)
            : cable.Installed ? await Dialogs.ConfirmAsync(this, "Gỡ cáp ảo thứ hai?", "Sau khi gỡ Virtual Audio Cable Lite, máy này có thể không nhận được micro của máy kia nữa. Windows sẽ hỏi quyền admin.", "Tiếp tục")
            : await Dialogs.ConfirmAsync(this, "Cài cáp ảo thứ hai?", "Đây là Virtual Audio Cable Lite của Eugene Muzychenko (vac.muzychenko.net), không phải của Deskmate. Bản này miễn phí, chỉ được dùng ở nhà, không dùng cho công việc kiếm tiền.\n\nDeskmate sẽ tải bộ cài từ trang của tác giả, kiểm tra rồi mở nó. Windows sẽ hỏi quyền admin. Bạn bấm Yes, I accept, Install. Khi nó hỏi về thiết bị mặc định, bấm No.", "Tiếp tục");
        if (yes) cable.OpenSetup();
    }
}
