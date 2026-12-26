using Connector.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Connector.App.Views;

public sealed partial class RemoteHostCard : UserControl
{
    public RemoteHostViewModel Vm { get; } = new();

    public RemoteHostCard()
    {
        InitializeComponent();
        Vm.InstallWanted += AskInstall;
        Unloaded += (_, _) => Vm.Dispose();
    }

    async void AskInstall()
    {
        string text = Vm.Program == "cloudflared"
            ? "Khi hai máy khác mạng, Deskmate cần một chương trình tên cloudflared để tạo link. Nó là của Cloudflare, mã nguồn mở, miễn phí và không cần tài khoản.\n\nDeskmate sẽ cài nó bằng winget của Windows, từ trang của Cloudflare. Bấm Cài là bạn đồng ý với điều khoản của gói này. Windows sẽ hỏi quyền admin. Bạn gỡ được trong Cài đặt của Windows."
            : "Khi hai máy khác mạng, Deskmate cần một chương trình tên ngrok để tạo link. Nó là của công ty ngrok, có bản miễn phí nhưng bạn phải có tài khoản ngrok.\n\nDeskmate sẽ cài nó từ Microsoft Store. Bấm Cài là bạn đồng ý với điều khoản của ngrok và của Store. Bạn gỡ được trong Cài đặt của Windows.";
        if (await Dialogs.ConfirmAsync(this, $"Cài {Vm.Program}?", text, "Cài")) Vm.Install();
    }

    void OnInstall(object s, RoutedEventArgs e) => AskInstall();

    void OnToken(object s, RoutedEventArgs e) { Vm.SaveToken(Token.Password); Token.Password = ""; }

    async void OnCopy(object s, RoutedEventArgs e)
    {
        var data = new DataPackage();
        data.SetText(Vm.Link);
        try { Clipboard.SetContent(data); }
        catch (System.Runtime.InteropServices.COMException) { return; } // another program holds it
        CopyButton.Content = "Đã sao chép";
        await Task.Delay(1500);
        CopyButton.Content = "Sao chép";
    }
}
