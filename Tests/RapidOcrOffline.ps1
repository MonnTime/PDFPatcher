param([Parameter(Mandatory)][string]$Archives)
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ("OCR " + [guid]::NewGuid())
try {
    $package = Join-Path $root 'OCR\RapidOCR\1'
    & "$PSScriptRoot\..\Components\RapidOCR\BuildOffline.ps1" -Archives $Archives -Destination $package
    Copy-Item "$PSScriptRoot\..\bin\Release\*" $root -Recurse -Exclude AppConfig.json,OCR
    Copy-Item "$root\PDFPatcher.exe.config" "$root\OcrProtocolTests.exe.config"
    $fx = "$env:windir\Microsoft.NET\Framework\v4.0.30319"
    & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 "/out:$root\OcrProtocolTests.exe" `
        "/r:$root\PDFPatcher.exe" /r:System.Drawing.dll "$PSScriptRoot\OcrProtocolTests.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    Push-Location $root
    try {
        & "$root\OcrProtocolTests.exe" real
        if ($LASTEXITCODE) { throw 'Offline protocol failed' }
    }
    finally { Pop-Location }
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
