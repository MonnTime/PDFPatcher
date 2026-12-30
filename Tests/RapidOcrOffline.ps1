param([Parameter(Mandatory)][string]$Archives, [string]$Samples)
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
    & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 /main:OcrIntegrationTests "/out:$root\OcrIntegrationTests.exe" `
        "/r:$root\PDFPatcher.exe" "/r:$root\itextsharp.dll" "/r:$root\MuPDFLib.dll" /r:System.Drawing.dll `
        "$PSScriptRoot\OcrWritebackTests.cs" "$PSScriptRoot\OcrIntegrationTests.cs"
    if ($LASTEXITCODE) { throw 'Integration test compilation failed' }
    Copy-Item "$root\PDFPatcher.exe.config" "$root\OcrIntegrationTests.exe.config"
    if ($Samples) { $Samples = (Resolve-Path -LiteralPath $Samples).Path }
    Push-Location $root
    try {
        & "$root\OcrProtocolTests.exe" real
        if ($LASTEXITCODE) { throw 'Offline protocol failed' }
        & "$root\OcrIntegrationTests.exe" $Samples
        if ($LASTEXITCODE) { throw 'Integration failed' }
    }
    finally { Pop-Location }
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
