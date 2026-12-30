param([Parameter(Mandatory)][string]$Archives,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Destination) {throw 'Destination must be new'}
$dest=(New-Item -ItemType Directory -Path $Destination).FullName
$package=Join-Path ([IO.Path]::GetTempPath()) ("OCR generator " + [guid]::NewGuid())
try {
    & "$PSScriptRoot\..\Components\RapidOCR\BuildOffline.ps1" -Archives $Archives -Destination $package
    & "$package\runtime\python.exe" -I -B -X utf8 "$PSScriptRoot\OcrSamples.py" $dest
    if ($LASTEXITCODE) { throw 'Template generation failed' }
    & "$env:windir\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x86 /r:System.Drawing.dll `
        "/out:$package\Draw.exe" "$PSScriptRoot\OcrSamples.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    & "$package\Draw.exe" $dest
    if ($LASTEXITCODE) { throw 'GDI+ sample generation failed' }
    $images=Get-ChildItem -LiteralPath $dest -File -Recurse -Filter *.png
    if ($images.Count -ne 83) {throw 'Missing test samples'}
    $images | Sort-Object FullName | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName).Hash + '  ' + $_.FullName.Substring($dest.Length+1).Replace('\','/')
    } | Set-Content -LiteralPath "$dest\SHA256SUMS.txt" -Encoding Ascii
}
finally {
    if(Test-Path -LiteralPath $package) {Remove-Item -LiteralPath $package -Recurse -Force}
}
