using Connector.App.ViewModels;
using Connector.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Connector.App.Views;

public sealed partial class LaptopPage : Page
{
    public LaptopViewModel Vm { get; } = new(App.Host.Laptop!);
    public LaptopPage() => InitializeComponent();
    protected override void OnNavigatedFrom(NavigationEventArgs e) => Vm.Dispose();

    async void OnForget(object s, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(this, "Quên máy chính?", "Hai máy sẽ ngắt kết nối. Muốn dùng lại thì phải ghép đôi lại.", "Quên")) Vm.ForgetPeer();
    }

    async void OnChangeRole(object s, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(this, "Đổi vai trò của máy này?", "Máy này sẽ quên máy chính đã ghép đôi và chọn lại từ đầu.", "Đổi vai trò")) App.Host.SetRole(Role.Unset);
    }
}
