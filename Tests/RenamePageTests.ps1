$ErrorActionPreference = 'Stop'
if (Get-Process PDFPatcher -ErrorAction SilentlyContinue) { throw 'PDFPatcher is already running' }
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$fx = "$env:windir\Microsoft.NET\Framework\v4.0.30319"
try {
    Copy-Item "$PSScriptRoot\..\bin\Release\*" $work -Recurse -Exclude AppConfig.json
    Copy-Item "$work\PDFPatcher.exe.config" "$work\RenamePageTests.exe.config"
    & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 "/out:$work\RenamePageTests.exe" `
        "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\PresentationCore.dll" `
        /r:System.Xaml.dll /r:System.Windows.Forms.dll "/r:$work\PDFPatcher.exe" "/r:$work\itextsharp.dll" `
        "$PSScriptRoot\RenamePageTests.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    Push-Location $work
    try {
        & "$work\RenamePageTests.exe"
        if ($LASTEXITCODE) { throw 'Rename tests failed' }
    }
    finally { Pop-Location }
}
finally { Remove-Item -LiteralPath $work.FullName -Recurse -Force }
