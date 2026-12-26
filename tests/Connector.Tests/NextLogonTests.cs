using Connector.Platform.Os;
using Microsoft.Win32;
namespace Connector.Tests;

public sealed class NextLogonTests
{
    [Fact]
    public void Is_there_until_cancelled()
    {
        var key = @"Software\Deskmate tests\" + Guid.NewGuid().ToString("N");
        try
        {
            var next = new NextLogon("Deskmate", key);
            next.Cancel(); // nothing there yet
            next.Run(@"C:\Program Files\Deskmate\Deskmate.exe", "--restore");
            using var k = Registry.CurrentUser.OpenSubKey(key)!;
            Assert.Equal(@"""C:\Program Files\Deskmate\Deskmate.exe"" ""--restore""", k.GetValue("Deskmate"));
            next.Cancel();
            Assert.Empty(k.GetValueNames());
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Deskmate tests"); }
    }
}
