# Installs VAC Lite by pressing the buttons of its setup, as a user would: it has no quiet mode.
$source = Get-Content src/Connector.Platform/Os/VirtualSpeaker.cs -Raw
$pinned = [regex]::Match($source, 'vac\d+lite\.zip",\s*"([0-9A-F]{64})"').Groups[1].Value
Invoke-WebRequest ([regex]::Match($source, '"(https://[^"]*vac\d+lite\.zip)"').Groups[1].Value) -OutFile vac.zip
if ((Get-FileHash vac.zip).Hash -ne $pinned) { throw "The package has changed: check it again and update the pinned hash" }
Expand-Archive vac.zip vac
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public static class Press { [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }'
$any = [System.Windows.Automation.Condition]::TrueCondition
$setup = Start-Process vac\setup64.exe -PassThru
for ($i = 0; $i -lt 90 -and -not $setup.HasExited; $i++) {
  Start-Sleep 1
  $button = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $any) | Where-Object { $_.Current.ProcessId -eq $setup.Id } |
    ForEach-Object { $_.FindAll('Descendants', $any) } | Where-Object { $_.Current.IsEnabled -and $_.Current.Name -in 'Yes', 'I accept', 'Install', 'OK' } | Select-Object -First 1
  if ($button) { "Pressing $($button.Current.Name)"; [void][Press]::PostMessage([IntPtr]$button.Current.NativeWindowHandle, 0xF5, 0, 0) }
}
if (-not $setup.HasExited) { throw "The setup did not end" }
Start-Sleep 3
Get-PnpDevice -Class AudioEndpoint | Format-Table FriendlyName, Status
