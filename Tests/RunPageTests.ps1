param([ValidateSet('PasswordTests','InspectorTests','EditorPageTests','BookmarkTreeTests','UndoBranchTests','ReaderTests','InfoExchangeTests','AutoBookmarkPageTests','PatcherPageTests','OcrPageTests','OcrProtocolTests','OcrWritebackTests','OcrWorkspaceTests','RenamePageTests','ExtractPageTests','RenderImageTests','ExtractImageTests','MergeDocumentTests','EditorDocumentTests','SaveDocumentTests','CloseTests','RecentExitTests','TaskExclusionTests','StartupTests','ExplorerDropTests','NavigationTests','ConfigurationTests')][string]$Suite = 'RenamePageTests', [string]$OcrArchives, [switch]$PartialEditor, [switch]$EditorOcrBookmarks)
$ErrorActionPreference = 'Stop'
if ($EditorOcrBookmarks -and ($Suite -ne 'EditorPageTests' -or !$OcrArchives -or $PartialEditor)) {
    throw '-EditorOcrBookmarks requires EditorPageTests with OCR archives and without -PartialEditor'
}
if ($PartialEditor -and ($Suite -ne 'EditorPageTests' -or $OcrArchives)) {
    throw '-PartialEditor requires EditorPageTests without OCR archives'
}
if (Get-Process PDFPatcher -ErrorAction SilentlyContinue) { throw 'PDFPatcher is already running' }
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$fx = "$env:windir\Microsoft.NET\Framework\v4.0.30319"
try {
    Copy-Item "$PSScriptRoot\..\bin\Release\*" $work -Recurse -Exclude AppConfig.json,OCR
    Copy-Item "$work\PDFPatcher.exe.config" "$work\$Suite.exe.config"
    $sources = @("$PSScriptRoot\$Suite.cs")
    if ($Suite -eq 'BookmarkTreeTests') { $sources += "$PSScriptRoot\ExtractPageTests.cs" }
    if ($Suite -eq 'ReaderTests') { $sources += "$PSScriptRoot\ExtractPageTests.cs","/r:$work\MuPDFLib.dll" }
    if ($Suite -eq 'InspectorTests') { $sources += "/r:$work\MuPDFLib.dll" }
    if ($Suite -eq 'MergeDocumentTests') { $sources += "/r:$work\FreeImageNET.dll" }
    if ($Suite -eq 'EditorPageTests') { $sources += "$PSScriptRoot\SaveDocumentTests.cs","/r:$work\MuPDFLib.dll" }
    if ($Suite -in 'OcrPageTests','EditorPageTests') {
        $sources += "$PSScriptRoot\ExtractPageTests.cs"
        if ($OcrArchives) {
            & "$PSScriptRoot\..\Components\RapidOCR\BuildOffline.ps1" -Archives $OcrArchives -Destination "$work\OCR\RapidOCR\1"
        }
    }
    if ($Suite -in 'PasswordTests','InspectorTests','TaskExclusionTests','NavigationTests','ConfigurationTests','UndoBranchTests') { $sources += "$PSScriptRoot\ExtractPageTests.cs","$PSScriptRoot\SaveDocumentTests.cs" }
    if ($Suite -eq 'ConfigurationTests') { $sources += '/r:System.Web.Extensions.dll' }
    if ($Suite -in 'ConfigurationTests','EditorPageTests') { $sources += "/r:$work\ModernWpf.dll" }
    if ($Suite -eq 'RecentExitTests') {
        $sources += "$PSScriptRoot\ExtractPageTests.cs","/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll"
    }
    if ($Suite -in 'CloseTests','StartupTests','ExplorerDropTests') {
        $sources += "$PSScriptRoot\SaveDocumentTests.cs","$PSScriptRoot\ExtractPageTests.cs","$PSScriptRoot\ReleaseClose.cs",
            "/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll"
    }
    if ($Suite -in 'InfoExchangeTests','AutoBookmarkPageTests','PatcherPageTests','RenderImageTests','ExtractImageTests','MergeDocumentTests','EditorDocumentTests','SaveDocumentTests') { $sources += "$PSScriptRoot\ExtractPageTests.cs" }
    & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 "/out:$work\$Suite.exe" "/main:$Suite" `
        "/r:$fx\WPF\PresentationFramework.dll" "/r:$fx\WPF\WindowsBase.dll" "/r:$fx\WPF\PresentationCore.dll" `
        /r:System.Xaml.dll /r:System.Windows.Forms.dll "/r:$work\PDFPatcher.exe" "/r:$work\itextsharp.dll" `
        /r:System.Drawing.dll $sources
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    Push-Location $work
    try {
        if ($Suite -eq 'OcrPageTests') {
            & "$work\$Suite.exe" engines
            if ($LASTEXITCODE) { throw 'Simulated engine selection failed' }
        }
        if ($Suite -in 'AutoBookmarkPageTests','InfoExchangeTests','MergeDocumentTests') {
            $comparison = @{'InfoExchangeTests'='InfoComparison';'AutoBookmarkPageTests'='BookmarkComparison';'MergeDocumentTests'='MergeComparison'}[$Suite]
            $old = New-Item -ItemType Directory -Path "$work\baseline"
            Copy-Item "$PSScriptRoot\..\baseline\*" $old -Recurse -Exclude AppConfig.json,OCR
            Copy-Item "$old\PDFPatcher.exe.config" "$old\$comparison.exe.config"
            & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 "/out:$old\$comparison.exe" `
                /r:System.Drawing.dll "/r:$old\PDFPatcher.exe" "/r:$old\itextsharp.dll" "$PSScriptRoot\$comparison.cs"
            if ($LASTEXITCODE) { throw "$comparison compilation failed" }
            & "$old\$comparison.exe"
            if ($LASTEXITCODE) { throw "$comparison failed" }
        }
        if ($EditorOcrBookmarks) {
            & "$work\$Suite.exe" '--ocr-bookmarks'
            if ($LASTEXITCODE) { throw 'OCR bookmark checks failed' }
        }
        elseif ($partialEditor) {
            & "$work\$Suite.exe" '--partial-editor'
            if ($LASTEXITCODE) { throw 'Partial editor checks failed' }
        }
        elseif ($Suite -eq 'PasswordTests') {
            $locked = @()
            foreach ($mode in 'editor','extract','render','inspect') {
                $sample = New-Item -ItemType Directory -Path "$work\$mode"
                Push-Location $sample
                try {
                    & "$work\$Suite.exe" $mode
                    if ($LASTEXITCODE -eq 4) { $locked += $mode }
                    elseif ($LASTEXITCODE) { throw "$Suite $mode failed" }
                } finally { Pop-Location }
            }
            if ($locked.Count) { throw "PDF locked after password cancellation: $locked" }
        }
        else {
            & "$work\$Suite.exe"
            if ($LASTEXITCODE) { throw "$Suite failed" }
        }
        if ($Suite -eq 'MergeDocumentTests') {
            & "$work\$Suite.exe" restart
            if ($LASTEXITCODE) { throw 'Merge restart failed' }
        }
        if ($Suite -eq 'PatcherPageTests') {
            $baseline = Join-Path $PSScriptRoot '..\baseline'
            if (Test-Path "$baseline\PDFPatcher.exe") {
                $old = New-Item -ItemType Directory -Path "$work\baseline"
                Copy-Item "$baseline\*" $old -Recurse -Exclude AppConfig.json,OCR
                Copy-Item "$old\PDFPatcher.exe.config" "$old\PatcherComparison.exe.config"
                & "$fx\csc.exe" /codepage:65001 /nologo /platform:x86 "/out:$old\PatcherComparison.exe" `
                    "/r:$old\PDFPatcher.exe" "/r:$old\itextsharp.dll" "$PSScriptRoot\PatcherComparison.cs"
                if ($LASTEXITCODE) { throw 'Baseline test compilation failed' }
                & "$old\PatcherComparison.exe"
                if ($LASTEXITCODE) { throw 'Patch comparison failed' }
            }
            else { Write-Warning 'No baseline (05a05fa); patch comparison NOT RUN' }
        }
        if ($Suite -in 'PatcherPageTests','AutoBookmarkPageTests','InfoExchangeTests','MergeDocumentTests') {
            $saved = [IO.File]::ReadAllBytes("$work\AppConfig.json")
            foreach ($mode in 'cancel','wait') {
                [IO.File]::WriteAllBytes("$work\AppConfig.json",$saved)
                & "$work\$Suite.exe" $mode
                if ($LASTEXITCODE) { throw "$Suite close $mode failed" }
            }
        }
        if ($Suite -eq 'OcrPageTests' -and $OcrArchives) {
            foreach ($mode in 'cancel','wait') {
                & "$work\$Suite.exe" $mode
                if ($LASTEXITCODE) { throw "$Suite close $mode failed" }
            }
        }
    }
    finally { Pop-Location }
}
finally { Remove-Item -LiteralPath $work.FullName -Recurse -Force }
