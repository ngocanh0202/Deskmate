# Installs VAC Lite the way a user does: through the app, pressing the buttons of the setup, which has no quiet mode.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public static class Press { [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }'
$any = [System.Windows.Automation.Condition]::TrueCondition
$env:DESKMATE_EXE = (Get-ChildItem src/Connector.App/bin -Recurse -Filter Deskmate.exe)[0].FullName
$t = (Get-ChildItem tests/Connector.Tests/bin/Debug -Recurse -Filter Connector.Tests.exe)[0].FullName
$run = Start-Process $t '-explicit', 'only', '-method', '*The_app_opens_the_setup_of_the_second_cable' -PassThru -NoNewWindow
$null = $run.Handle # keeps the exit code readable
for ($i = 0; $i -lt 90 -and -not $run.HasExited; $i++) {
  Start-Sleep 1
  $setup = @(Get-Process setup64 -ErrorAction SilentlyContinue).Id
  $parts = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $any) | Where-Object { $_.Current.ProcessId -in $setup } |
    ForEach-Object { $_.FindAll('Descendants', $any) }
  if ($problem = $parts | Where-Object { $_.Current.Name -like 'Cannot *' } | Select-Object -First 1) { throw $problem.Current.Name }
  $button = $parts | Where-Object { $_.Current.IsEnabled -and $_.Current.Name -in 'Yes', 'I accept', 'Install', 'OK' } | Select-Object -First 1
  if ($button) { "Pressing $($button.Current.Name)"; [void][Press]::PostMessage([IntPtr]$button.Current.NativeWindowHandle, 0xF5, 0, 0) }
}
if (-not $run.HasExited) { throw "The setup did not end" }
if ($run.ExitCode) { throw "The test failed" }
Start-Sleep 3
Get-PnpDevice -Class AudioEndpoint | Format-Table FriendlyName, Status
