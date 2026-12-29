$ErrorActionPreference = 'Stop'
$dotnet = if (Test-Path "$HOME\.dotnet\dotnet.exe") { "$HOME\.dotnet\dotnet.exe" } else { 'dotnet' }
$sdk = & $dotnet --version
$base = (& $dotnet --list-sdks | Where-Object { $_.StartsWith("$sdk [") }) -replace '^.*\[|\]$',''
$framework = "$env:windir\Microsoft.NET\Framework\v4.0.30319"
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    & $dotnet "$base\$sdk\Roslyn\bincore\csc.dll" /nologo /platform:x86 /nostdlib `
        "/r:$framework\mscorlib.dll" "/r:$framework\System.dll" "/r:$framework\System.Core.dll" `
        "/out:$work\Test.exe" "$PSScriptRoot\..\App\Services\BatchPathPreflight.cs" "$PSScriptRoot\BatchPathTests.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    & "$work\Test.exe"
    if ($LASTEXITCODE) { throw 'Preflight tests failed' }
}
finally {
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
