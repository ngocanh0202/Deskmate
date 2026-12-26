using Connector.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class SecondScreenCard : UserControl
{
    public SecondScreenViewModel Vm { get; } = new();

    public SecondScreenCard()
    {
        InitializeComponent();
        Vm.DriverWanted += AskInstall;
        Unloaded += (_, _) => Vm.Dispose();
    }

    async void AskInstall()
    {
        if (await Dialogs.ConfirmAsync(this, "Cài màn hình ảo?",
            "Windows chỉ có thêm màn hình khi có trình điều khiển cho nó. Deskmate dùng Virtual Display Driver, một dự án mã nguồn mở miễn phí (github.com/VirtualDrivers), không phải của Deskmate.\n\nDeskmate sẽ tải bản đã kiểm tra rồi cài. Windows sẽ hỏi quyền admin. Khi cài xong, màn hình có thể chớp một chút. Bạn gỡ được bất cứ lúc nào ở mục này.", "Cài")) Vm.Install();
    }

    async void OnRemove(object s, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(this, "Gỡ màn hình ảo?", "Bạn sẽ không dùng được chế độ màn hình thứ hai cho tới khi cài lại. Windows sẽ hỏi quyền admin.", "Gỡ")) Vm.Remove();
    }
}
