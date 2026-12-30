# Windows PowerShell 5.1. Only uses disposable fixtures created by OcrWritebackTests.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$pdfType = [Windows.Data.Pdf.PdfDocument,Windows.Data.Pdf,ContentType=WindowsRuntime]
$fileType = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$streamType = [Windows.Storage.Streams.InMemoryRandomAccessStream,Windows.Storage.Streams,ContentType=WindowsRuntime]
$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1
}
$asTask = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }
$asAction = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' }
function Await-Result($task, $type) {
    $work = $asTask.MakeGenericMethod($type).Invoke($null,@($task))
    return $work.GetAwaiter().GetResult()
}
function Render-Pdf($name) {
    $file = Await-Result ($fileType::GetFileFromPathAsync((Resolve-Path -LiteralPath $name).Path)) $fileType
    $doc = Await-Result ($pdfType::LoadFromFileAsync($file)) $pdfType
    if ($doc.PageCount -ne 6) {throw "Unexpected page count: $name"}
    for ($i=0; $i -lt $doc.PageCount; $i++) {
        $page = $doc.GetPage($i)
        $stream = [Activator]::CreateInstance($streamType)
        try {
            $task = $asAction.Invoke($null,@($page.RenderToStreamAsync($stream)))
            $null = $task.GetAwaiter().GetResult()
            $stream.Seek(0)
            $inputStream = [IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream)
            try {
                if ($inputStream.Length -lt 200) {throw "Empty page: $name $i"}
                (Get-FileHash -InputStream $inputStream -Algorithm SHA256).Hash
            }
            finally { $inputStream.Dispose() }
        }
        finally { $stream.Dispose(); $page.Dispose() }
    }
}
$root = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    Copy-Item "$PSScriptRoot\..\bin\Release\*" $root -Recurse -Exclude AppConfig.json,OCR
    Copy-Item "$root\PDFPatcher.exe.config" "$root\OcrWritebackTests.exe.config"
    & "$env:windir\Microsoft.NET\Framework\v4.0.30319\csc.exe" /codepage:65001 /nologo /platform:x86 `
        "/out:$root\OcrWritebackTests.exe" "/r:$root\PDFPatcher.exe" "/r:$root\itextsharp.dll" /r:System.Drawing.dll "$PSScriptRoot\OcrWritebackTests.cs"
    if ($LASTEXITCODE) {throw 'Compilation failed'}
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /codepage:65001 /nologo /platform:x64 `
        "/out:$root\OcrSearchFilter.exe" "$PSScriptRoot\OcrSearchFilter.cs"
    if ($LASTEXITCODE) {throw 'Search test compilation failed'}
    Push-Location $root
    try {
        & "$root\OcrWritebackTests.exe"
        if ($LASTEXITCODE) {throw 'Writeback tests failed'}
        & "$root\OcrSearchFilter.exe"
        if ($LASTEXITCODE) {throw 'Windows PDF text extraction failed'}
        $original = @(Render-Pdf 'book.pdf')
        foreach ($name in 'book-out.pdf','book-again.pdf') {
            $actual = @(Render-Pdf $name)
            for ($i=0;$i -lt 6;$i++) {
                if (!$original[$i] -or $actual[$i] -ne $original[$i]) {throw "Windows.Data.Pdf rendering mismatch: $name page $($i+1)"}
            }
        }
        'PASS Windows.Data.Pdf: 6 pages, 2 imports, all rendered images identical'
    }
    finally { Pop-Location }
}
finally {
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    Remove-Item -LiteralPath $root.FullName -Recurse -Force
}
