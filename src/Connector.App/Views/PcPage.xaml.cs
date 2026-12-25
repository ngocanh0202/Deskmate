using Connector.App.ViewModels;
using Connector.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Connector.App.Views;

public sealed partial class PcPage : Page
{
    public PcViewModel Vm { get; } = new(App.Host.Pc!);
    public PcPage() => InitializeComponent();
    protected override void OnNavigatedFrom(NavigationEventArgs e) => Vm.Dispose();

    async void OnForget(object s, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(this, "Quên laptop này?", "Hai máy sẽ ngắt kết nối. Muốn dùng lại thì phải ghép đôi lại.", "Quên")) Vm.ForgetPeer();
    }

    async void OnChangeRole(object s, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(this, "Đổi vai trò của máy này?", "Máy này sẽ quên laptop đã ghép đôi và chọn lại từ đầu.", "Đổi vai trò")) App.Host.SetRole(Role.Unset);
    }
}
