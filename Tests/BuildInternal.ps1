#requires -Version 5.1
# Build committed HEAD only. Each run owns a new directory under TEMP.
param(
    [string]$DotNet = "$HOME\.dotnet\dotnet.exe",
    [switch]$Launch
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repo = Split-Path $PSScriptRoot
$commit = git -C $repo rev-parse --verify HEAD
if ($LASTEXITCODE -or $commit -notmatch '^[0-9a-f]{40}$') { throw 'Cannot resolve HEAD' }
$id = $commit.Substring(0, 8)
$root = Join-Path ([IO.Path]::GetTempPath()) "opencode\PDFPatcher-Internal-$id-$([guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory -Path $root
Write-Host "Internal build: $root"
$src = "$root\source"
$bin = "$src\bin\Release"
$utf8 = [Text.UTF8Encoding]::new($false)
git -C $repo archive --format=zip "--output=$root\source.zip" $commit
if ($LASTEXITCODE) { throw 'Source export failed' }
[IO.Compression.ZipFile]::ExtractToDirectory("$root\source.zip", $src, $utf8)
foreach ($path in 'bin','App\obj','App\wmjordan.snk','CopyReleasedFiles.js') {
    if (Test-Path -LiteralPath "$src\$path") { throw "Unexpected build input: $path" }
}

# Freeze the reviewed layout and all 149 invariant hashes before compiling.
$lines = [IO.File]::ReadAllLines("$src\Tests\Internal-9faea8b.tsv", $utf8)
$manifest = "$root\expected.tsv"
[IO.File]::WriteAllText($manifest, ($lines -join "`n") + "`n", $utf8)
if ($lines.Count -ne 150 -or (Get-FileHash $manifest).Hash -cne '648D0754F582F9FF23EFD1DC2792D88904E4A32160E81527C862783739E9944C') {
    throw 'Review the internal baseline before packaging'
}
$cache = (Get-Item -LiteralPath "$HOME\.nuget\packages").FullName
$solution = "$src\PDFPatcher.slnx"
$telemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
$notifications = $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
    & $DotNet restore $solution -p:Platform=x86 -p:NuGetAudit=false --source $cache -v:q > "$root\restore.log"
    if ($LASTEXITCODE) { throw 'Offline restore failed; see restore.log' }
    & $DotNet build $solution -c Release -p:Platform=x86 --no-restore -v:q > "$root\build.log"
    if ($LASTEXITCODE) { throw 'Release build failed; see build.log' }
} finally {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $telemetry
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = $notifications
}
$exe = Get-Item -LiteralPath "$bin\PDFPatcher.exe"
$exeHash = (Get-FileHash -LiteralPath $exe.FullName).Hash
$expected = $lines -creplace '^PDFPatcher\.exe\t.*$', "PDFPatcher.exe`t$($exe.Length)`t$exeHash"
[IO.File]::WriteAllText($manifest, ($expected -join "`n") + "`n", $utf8)
$digest = (Get-FileHash $manifest).Hash
$exclude = 'PDFPatcher.pdb','FreeImageNET.xml','itextsharp.xml','MuPDFLib.xml','PowerJson.xml'
$names = $expected | ForEach-Object { $_.Split("`t")[0] }
$actual = Get-ChildItem -LiteralPath $bin -Recurse -Force -File | ForEach-Object {
    $_.FullName.Substring($bin.Length + 1).Replace('\','/')
}
if (Compare-Object ($names + $exclude) $actual -CaseSensitive) { throw 'Unexpected Release file set' }
foreach ($name in $exclude) { [IO.File]::Move("$bin\$name", "$root\$name") }

function Test-Internal($directory, $report, [switch]$Run) {
    $options = @()
    if ($Run) { $options += '-Launch' }
    & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$src\Tests\ReleasePackage.ps1" `
        -Candidate $directory -Manifest $manifest -ExpectedSha256 $digest -Layout Internal -Report "$root\$report.json" @options
    if ($LASTEXITCODE) { throw "Check failed: $report.json" }
}
Test-Internal $bin 'preflight'
$pending = "$root\pending.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($bin, $pending, [IO.Compression.CompressionLevel]::Optimal, $false, $utf8)
[IO.Compression.ZipFile]::ExtractToDirectory($pending, "$root\unpacked", $utf8)
Test-Internal "$root\unpacked" 'verified' -Run:$Launch
$zip = "$root\PDFPatcher-Internal-x86-$id-$($exeHash.Substring(0,8)).zip"
$record = [ordered]@{
    Commit = $commit
    SourceSha256 = (Get-FileHash "$root\source.zip").Hash
    ExeSha256 = $exeHash
    PdbSha256 = (Get-FileHash "$root\PDFPatcher.pdb").Hash
    ManifestSha256 = $digest
    Zip = $zip
    Bytes = (Get-Item $pending).Length
    ZipSha256 = (Get-FileHash $pending).Hash
    LaunchChecked = $Launch.IsPresent
} | ConvertTo-Json
[IO.File]::Move($pending, $zip)
[IO.File]::WriteAllText("$root\build.json", $record, $utf8)
$record
