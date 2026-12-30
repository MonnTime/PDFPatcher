param(
    [Parameter(Mandatory)][string]$Archives,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitOperatingSystem) { throw 'Windows x64 required' }
$archives = (Resolve-Path -LiteralPath $Archives).Path
$lock = Join-Path (Split-Path (Split-Path $PSScriptRoot)) "OCR$([char]0x9a8c)$([char]0x8bc1)\SHA256SUMS.txt"
$entries = Get-Content -LiteralPath $lock
if ($entries.Count -ne 23) { throw 'Incomplete archive lock' }
foreach ($line in $entries) {
    if ($line -notmatch '^([0-9A-F]{64})  ([A-Za-z0-9_.-]+)$') { throw "Invalid lock entry: $line" }
    $file = Join-Path $archives $Matches[2]
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Matches[1]) { throw "Archive mismatch: $file" }
}
if (Test-Path -LiteralPath $Destination) { throw 'Destination must be new' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$dest = (New-Item -ItemType Directory -Path $Destination).FullName
$runtime = Join-Path $dest runtime
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $archives 'py.zip'), $runtime)
& "$runtime\python.exe" -I -B -X utf8 "$PSScriptRoot\build.py" $archives $lock
if ($LASTEXITCODE) { throw 'Offline assembly failed. Do not use the incomplete directory.' }
Get-FileHash -LiteralPath "$dest\manifest.json" -Algorithm SHA256
