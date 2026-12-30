$ErrorActionPreference = 'Stop'
if (Get-Process PDFPatcher -ErrorAction SilentlyContinue) { throw 'PDFPatcher is already running' }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$process = $null
try {
    Copy-Item "$PSScriptRoot\..\bin\Release\*" $work -Recurse -Exclude AppConfig.json
    $process = Start-Process "$work\PDFPatcher.exe" -WorkingDirectory $work -PassThru
    $null = $process.Handle
    for ($i = 0; $i -lt 60 -and $process.MainWindowHandle -eq [IntPtr]::Zero; $i++) {
        Start-Sleep -Milliseconds 150
        $process.Refresh()
    }
    Start-Sleep -Milliseconds 700
    $process.Refresh()
    $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty),'_Navigation'
    $nav = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    $condition = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty),([Windows.Automation.ControlType]::ListItem)
    $items = $nav.FindAll([Windows.Automation.TreeScope]::Descendants, $condition)
    if ($items.Count -ne 12) { throw "Navigation count: $($items.Count)" }
    if (!$items[8].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) {
        throw 'Default editor was not selected'
    }
    foreach ($item in $items) {
        $pattern = $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
        if ($pattern.Current.IsSelected) { Write-Output "Initially selected: $($item.Current.Name)" }
        $pattern.Select()
        Start-Sleep -Milliseconds 200
        if (!$pattern.Current.IsSelected) { throw "Selection failed: $($item.Current.Name)" }
    }
    if (!$process.CloseMainWindow() -or !$process.WaitForExit(8000)) { throw 'Close failed' }
    if ($process.ExitCode -ne 0) { throw "Exit code: $($process.ExitCode)" }
    Write-Output 'PASS Release navigation 12/12, exit=0'
}
finally {
    if ($process -and !$process.HasExited) {
        $process.Kill()
        $process.WaitForExit()
    }
    Remove-Item -LiteralPath $work -Recurse -Force
}
