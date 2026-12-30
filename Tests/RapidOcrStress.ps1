param(
    [Parameter(Mandatory)][string]$Archives,
    [Parameter(Mandatory)][string]$Image,
    [Parameter(Mandatory)][string]$Csv,
    [ValidateRange(1,100)][int]$Pages = 100
)
$ErrorActionPreference='Stop'
$imagePath=(Resolve-Path -LiteralPath $Image).Path
$target=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Csv)
if (Test-Path -LiteralPath $target) { throw 'Choose a new CSV path' }
$root=Join-Path ([IO.Path]::GetTempPath()) ("OCR Stress " + [guid]::NewGuid())
try {
    & "$PSScriptRoot\..\Components\RapidOCR\BuildOffline.ps1" -Archives $Archives -Destination "$root\OCR\RapidOCR\1"
    Copy-Item "$PSScriptRoot\..\bin\Release\*" $root -Recurse -Exclude AppConfig.json,OCR
    Copy-Item "$root\PDFPatcher.exe.config" "$root\OcrStressTests.exe.config"
    $fx="$env:windir\Microsoft.NET\Framework\v4.0.30319"
    & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 /main:OcrStressTests "/out:$root\OcrStressTests.exe" `
        "/r:$root\PDFPatcher.exe" "/r:$root\itextsharp.dll" /r:System.Drawing.dll `
        "$PSScriptRoot\OcrWritebackTests.cs" "$PSScriptRoot\OcrStressTests.cs"
    if ($LASTEXITCODE) { throw 'Stress test compilation failed' }
    Push-Location $root
    try {
        & "$root\OcrStressTests.exe" $imagePath $Pages $target
        if ($LASTEXITCODE) { throw 'OCR stress failed' }
    }
    finally { Pop-Location }
}
finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
