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

    void OnForget(object s, RoutedEventArgs e) => Forget(second: false, Vm.PeerName);
    void OnForgetSecond(object s, RoutedEventArgs e) => Forget(second: true, Vm.SecondName);

    async void Forget(bool second, string name)
    {
        if (await Dialogs.ConfirmAsync(this, $"Quên {name}?", "Hai máy sẽ ngắt kết nối. Muốn dùng lại thì phải ghép đôi lại.", "Quên")) App.Host.Forget(second);
    }

    async void OnChangeRole(object s, RoutedEventArgs e)
    {
        if (await Dialogs.ConfirmAsync(this, "Đổi vai trò của máy này?", "Máy này sẽ quên mọi máy phụ đã ghép đôi và chọn lại từ đầu.", "Đổi vai trò")) App.Host.SetRole(Role.Unset);
    }
}
