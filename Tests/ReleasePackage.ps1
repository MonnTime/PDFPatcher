#requires -Version 5.1
# Windows PowerShell。预期清单和摘要须来自已审核的独立记录，禁止从待验目录现场生成。
param(
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$Manifest,
    [Parameter(Mandatory)][string]$ExpectedSha256,
    [Parameter(Mandatory)][string]$Report,
    [ValidateSet('Internal','Merged')][string]$Layout = 'Internal',
    [switch]$Launch
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$result = [ordered]@{
    StartedUtc = [datetime]::UtcNow.ToString('o')
    Status = 'Failed'; Stage = 'Paths'; Layout = $Layout; LaunchRequested = $Launch.IsPresent
    Candidate = $Candidate; Manifest = $Manifest; ExpectedSha256 = $ExpectedSha256
    Windows = [Environment]::OSVersion.VersionString; PowerShell = $PSVersionTable.PSVersion.ToString()
    ProcessId = $null; ExitCode = $null; FaultEvents = $null
}

function Get-LocalPath([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or $Path -match '^[\\/]|[*?]' -or ($Path -replace '^[a-z]:[\\/]', '') -match ':') {
        throw "需要本地文件系统路径：$Path"
    }
    $full = [IO.Path]::GetFullPath([IO.Path]::Combine($PWD.Path, $Path)).TrimEnd('\')
    if ($full -notmatch '^[a-z]:\\' -or [IO.DriveInfo]::new($full).DriveType -notin 'Fixed','Removable','Ram') {
        throw "拒绝驱动器根目录或非本地路径：$Path"
    }
    return $full
}

function Assert-PlainPath([string]$Path) {
    # 逐层检查，不沿目录联接或符号链接查找下一级。
    $current = [IO.Path]::GetPathRoot($Path)
    foreach ($part in $Path.Substring($current.Length).Split('\')) {
        $current = [IO.Path]::Combine($current, $part)
        if ([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) {
            throw "重解析点：$current"
        }
    }
}

function Get-ListHash([string[]]$Lines) {
    [Array]::Sort($Lines, [StringComparer]::Ordinal)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes(($Lines -join "`n") + "`n"))).Replace('-','') }
    finally { $sha.Dispose() }
}

function Read-Manifest {
    Assert-PlainPath $result.Manifest
    $lines = [IO.File]::ReadAllLines($result.Manifest, $utf8)
    $result.ManifestSha256 = Get-ListHash $lines
    if ($ExpectedSha256 -notmatch '^[0-9a-f]{64}$' -or $result.ManifestSha256 -ne $ExpectedSha256) {
        throw "预期清单摘要不符：$($result.ManifestSha256)"
    }
    $files = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    $dirs = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($line in $lines) {
        if ($line -cnotmatch '^([^\t]+)\t(0|[1-9][0-9]*)\t([A-F0-9]{64})$') { throw '清单格式错误' }
        $name = $Matches[1]
        $entry = @{ Length = [long]$Matches[2]; Hash = $Matches[3] }
        foreach ($part in $name.Split('/')) {
            if (!$part -or $part.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $part -match '[. ]$|^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)') {
                throw "清单路径无效：$name"
            }
        }
        if ($name -match '(^|/)(OCR|Tests|AppConfig\.json|ColorPicker\.dll|Cyotek\.Windows\.Forms\.ImageBox\.dll|HtmlRenderer(\.WinForms)?\.dll|JacksonSoft\.CustomTabControl\.dll|ObjectListView\.dll)(/|$)|\.(bak|repair|tmp|snk|pfx|pdb|ps1|log)$') {
            throw "清单含禁止随包项：$name"
        }
        if (!$names.Add($name)) { throw "清单路径重复：$name" }
        $files.Add($name, $entry)
        for ($i = $name.IndexOf('/'); $i -ge 0; $i = $name.IndexOf('/', $i+1)) {
            $dir = $name.Substring(0, $i)
            if ($dirs.Add($dir) -and !$names.Add($dir)) { throw "清单目录冲突：$dir" }
        }
    }
    $required = 'PDFPatcher.exe','PDFPatcher.exe.config','FreeImage.dll','MuPDFLib.dll','ModernWpf.dll',
        'ModernWpf.Controls.dll','授权协议.txt','更新历史.txt'
    if ($Layout -eq 'Internal') {
        $required += 'CLR.dll','FreeImageNET.dll','itextAsian.dll','itextsharp.dll','PowerJson.dll',
            'System.Buffers.dll','System.Memory.dll','System.Numerics.Vectors.dll','System.Resources.Extensions.dll',
            'System.Runtime.CompilerServices.Unsafe.dll'
    }
    foreach ($name in $required) {
        if (!$files.ContainsKey($name)) { throw "清单缺少必需文件：$name" }
    }
    return @{ Files = $files; Dirs = $dirs }
}

function Test-Tree([string]$Root, [switch]$WithConfig) {
    Assert-PlainPath $Root
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push([IO.DirectoryInfo]::new($Root))
    $files = [Collections.Generic.Dictionary[string,IO.FileInfo]]::new([StringComparer]::Ordinal)
    $dirs = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    while ($pending.Count) {
        foreach ($item in $pending.Pop().GetFileSystemInfos()) {
            $name = $item.FullName.Substring($Root.Length + 1).Replace('\','/')
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "重解析点：$name" }
            if ($item -is [IO.DirectoryInfo]) {
                if (!$expected.Dirs.Contains($name)) { throw "额外目录：$name" }
                $null = $dirs.Add($name)
                $pending.Push($item)
            } elseif (!$WithConfig -or $name -cne 'AppConfig.json') {
                if (!$expected.Files.ContainsKey($name)) { throw "额外文件：$name" }
                $files.Add($name, $item)
            }
        }
    }
    foreach ($dir in $expected.Dirs) {
        if (!$dirs.Contains($dir)) { throw "缺少目录：$dir" }
    }
    [long]$total = 0
    $lines = foreach ($name in $expected.Files.Keys) {
        if (!$files.ContainsKey($name)) { throw "缺少文件：$name" }
        $file = $files[$name]
        $entry = $expected.Files[$name]
        if ($file.Length -ne $entry.Length) { throw "长度不符：$name，预期 $($entry.Length)，实际 $($file.Length)" }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        if ($hash -cne $entry.Hash) { throw "摘要不符：$name，预期 $($entry.Hash)，实际 $hash" }
        $total += $file.Length
        "$name`t$($file.Length)`t$hash"
    }
    $digest = Get-ListHash $lines
    if ($digest -ne $ExpectedSha256) { throw "目录摘要不符：$digest" }
    return [ordered]@{ Files = $files.Count; Directories = $dirs.Count; Bytes = $total; Sha256 = $digest }
}

function Test-Identity([string]$Root) {
    $exe = "$Root\PDFPatcher.exe"
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($exe)
    $result.Identity = [ordered]@{
        Product = $version.ProductName; Version = $version.ProductVersion; FileVersion = $version.FileVersion
        Assembly = $assembly.FullName; Architecture = $assembly.ProcessorArchitecture.ToString()
        ExeSha256 = $expected.Files['PDFPatcher.exe'].Hash
    }
    if ($version.ProductName -cne 'PDFPatcher' -or $version.ProductVersion -cne '1.1.0.4657' -or
        $version.FileVersion -cne $version.ProductVersion -or $assembly.Name -cne 'PDFPatcher' -or
        $assembly.Version.ToString() -ne '1.1.0.0' -or $assembly.ProcessorArchitecture -ne 'X86') { throw '产品身份、版本或位数错误' }
    # 标记只区分当前两种输入；强名称验证和实际合并证据仍须在 T6.10 核实。
    if (($assembly.GetPublicKeyToken().Length -gt 0) -ne ($Layout -eq 'Merged')) { throw '公钥标记与所选包类型不符' }
    foreach ($file in 'PDFPatcher.exe','MuPDFLib.dll','FreeImage.dll') {
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead("$Root\$file"))
        try {
            $reader.BaseStream.Position = 60
            $reader.BaseStream.Position = $reader.ReadInt32()
            if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x014c) { throw "需要 x86 PE：$file" }
        } finally { $reader.Dispose() }
    }
    $xml = [xml]::new()
    $reader = [Xml.XmlReader]::Create([IO.File]::OpenRead("$exe.config"), [Xml.XmlReaderSettings]@{CloseInput=$true})
    try { $xml.Load($reader) } finally { $reader.Dispose() }
    $runtime = $xml.configuration.startup.supportedRuntime
    if ($runtime.version -cne 'v4.0' -or $runtime.sku -cne '.NETFramework,Version=v4.8') { throw '运行配置不匹配' }
    $redirects = @{}
    $ns = [Xml.XmlNamespaceManager]::new($xml.NameTable)
    $ns.AddNamespace('asm', 'urn:schemas-microsoft-com:asm.v1')
    foreach ($binding in $xml.SelectNodes('/configuration/runtime/asm:assemblyBinding/asm:dependentAssembly[asm:bindingRedirect]', $ns)) {
        $id = $binding.assemblyIdentity
        $file = $id.name + '.dll'
        if (!$expected.Files.ContainsKey($file)) { throw "缺少重定向目标：$file" }
        $dll = [Reflection.AssemblyName]::GetAssemblyName("$Root\$file")
        $token = [BitConverter]::ToString($dll.GetPublicKeyToken()).Replace('-','')
        if ($dll.Name -cne $id.name -or $dll.Version.ToString() -cne $binding.bindingRedirect.newVersion -or $token -ne $id.publicKeyToken) {
            throw "绑定重定向与文件不符：$file"
        }
        $redirects.Add($id.name, $dll.Version.ToString())
    }
    if ($Layout -eq 'Internal' -and ($redirects['System.Resources.Extensions'] -ne '8.0.0.0' -or
        $redirects['System.Numerics.Vectors'] -ne '4.1.4.0')) { throw '缺少内部构建绑定重定向' }
    $result.Identity.Redirects = $redirects
}

function Find-Control($Window, [string]$Id) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    return $Window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Test-Navigation($Process) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $Process.Refresh()
        if ($Process.HasExited -or $timer.ElapsedMilliseconds -gt 20000) { throw '未就绪或提前退出' }
        if ($Process.MainWindowHandle -ne [IntPtr]::Zero) {
            $window = [Windows.Automation.AutomationElement]::FromHandle($Process.MainWindowHandle)
            if ($window.Current.ProcessId -ne $Process.Id) { throw '主窗口进程错误' }
            $homeOpen = Find-Control $window '_HomeOpen'
            if ($homeOpen -and !$homeOpen.Current.IsOffscreen) { break }
        }
        Start-Sleep -Milliseconds 100
    } while ($true)
    $result.Title = $Process.MainWindowTitle
    $nav = Find-Control $window '_Navigation'
    $header = Find-Control $window '_HeaderTitle'
    $items = $nav.FindAll([Windows.Automation.TreeScope]::Descendants,
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem))
    $selection = [Windows.Automation.SelectionItemPattern]::Pattern
    $pages = '修改 PDF 文档','合并文件','识别图片文本','自动生成书签','提取页面','提取图片','转换页面为图片',
        '批量重命名','书签编辑器','导出/导入信息文件','文档结构探查器','关于','主页'
    if ($result.Title -cne "PDF 补丁丁 [$($result.Identity.Version)]" -or $items.Count -ne $pages.Count -or
        !$items[12].GetCurrentPattern($selection).Current.IsSelected -or $header.Current.Name -cne '主页' -or
        !(Find-Control $window '_OpenFileButton').Current.IsEnabled) { throw '标题、默认主页、导航数或打开入口错误' }
    $result.DefaultIndex = 12
    $result.Pages = @()
    for ($i = 0; $i -lt $pages.Count; $i++) {
        $pattern = $items[$i].GetCurrentPattern($selection)
        $pattern.Select()
        $timer.Restart()
        while (!$pattern.Current.IsSelected -or $header.Current.Name -cne $pages[$i]) {
            if ($timer.ElapsedMilliseconds -gt 5000) { throw "导航失败：$i $($pages[$i])" }
            Start-Sleep -Milliseconds 100
        }
        $result.Pages += $header.Current.Name
    }
}

function Invoke-Smoke([string]$App, [string]$Work) {
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $exe = "$App\PDFPatcher.exe"
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = $Work
    $start.EnvironmentVariables['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
    $mutex = $null
    if ([Threading.Mutex]::TryOpenExisting('PDFPatcher', [ref]$mutex)) { $mutex.Dispose(); throw '已有 PDFPatcher 互斥体' }
    if (Get-Process PDFPatcher -ErrorAction Ignore) { throw '已有 PDFPatcher 实例' }
    $log = [Diagnostics.EventLog]::new('Application')
    $p = $null
    try {
        $entries = $log.Entries
        $result.EventStart = if ($entries.Count) { $entries[$entries.Count-1].Index } else { 0 }
        $p = [Diagnostics.Process]::Start($start)
        $result.ProcessId = $p.Id
        $result.ProcessPath = $p.MainModule.FileName
        if ($result.ProcessPath -ine $exe) { throw '实际进程路径错误' }
        $result.ProcessSha256 = (Get-FileHash -LiteralPath $result.ProcessPath).Hash
        if ($result.ProcessSha256 -cne $result.Identity.ExeSha256) { throw '实际进程文件摘要错误' }
        Test-Navigation $p
        if (!$p.CloseMainWindow() -or !$p.WaitForExit(15000)) { throw '未正常关闭' }
    } finally {
        try {
            if ($p) {
                if (!$p.HasExited -and $p.MainModule.FileName -ieq $exe -and
                    (!$p.CloseMainWindow() -or !$p.WaitForExit(3000))) {
                    $result.ForcedStop = $true
                    $p.Kill()
                    $null = $p.WaitForExit(5000)
                }
                $result.ExitCode = $p.ExitCode
                $end = $entries.Count-1
                $result.EventEnd = if ($end -ge 0) { $entries[$end].Index } else { 0 }
                if ($result.EventEnd -lt $result.EventStart) { throw '应用程序日志已重置' }
                $result.FaultEvents = @(
                    for ($i = $end; $i -ge 0; $i--) {
                        $event = $entries[$i]
                        if ($event.Index -le $result.EventStart) { break }
                        if ($event.EventID -in 1000,1001,1002,1026 -and ($event.ReplacementStrings -join ' ') -match 'PDFPatcher\.exe') {
                            @{ Record = $event.Index; Id = $event.EventID; Source = $event.Source }
                        }
                    }
                )
            }
        } finally {
            if ($p) { $p.Dispose() }
            $log.Dispose()
        }
    }
    if ($result.ExitCode -ne 0 -or $result.FaultEvents.Count) { throw '退出码异常或新增应用程序故障事件' }
}

$output = $null
$stage = $null
try {
    $result.Candidate = Get-LocalPath $Candidate
    $result.Manifest = Get-LocalPath $Manifest
    $reportPath = Get-LocalPath $Report
    $parent = [IO.Path]::GetDirectoryName($reportPath)
    Assert-PlainPath $parent
    if ($reportPath -in $result.Candidate,$result.Manifest -or
        $reportPath.StartsWith($result.Candidate + '\', [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetExtension($reportPath) -ine '.json') { throw '报告须为待验目录外的新 JSON 文件' }
    if ([IO.File]::Exists($reportPath)) { throw '报告已存在' }
    $output = [IO.File]::Open($reportPath, [IO.FileMode]::CreateNew)
    if ($result.Manifest.StartsWith($result.Candidate + '\', [StringComparison]::OrdinalIgnoreCase)) { throw '预期清单必须独立于待验目录' }
    try { Assert-PlainPath $result.Candidate }
    catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] { throw '待验目录不存在' }
    if (![IO.Directory]::Exists($result.Candidate)) { throw '需要指定待验目录' }
    $result.Stage = 'Manifest'
    $expected = Read-Manifest
    $result.Stage = 'Candidate'
    $result.Input = Test-Tree $result.Candidate
    $result.Stage = 'Identity'
    Test-Identity $result.Candidate
    if ($Launch) {
        $result.Stage = 'Copy'
        $stage = (New-Item -ItemType Directory -Path "$parent\PDF补丁丁 验证 $([guid]::NewGuid())").FullName
        $app = "$stage\app"
        $work = "$stage\work"
        $null = [IO.Directory]::CreateDirectory($work)
        foreach ($name in $expected.Files.Keys) {
            $dest = [IO.Path]::Combine($app, $name)
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
            # 只复制已核对的数据流，避免带入只读属性等文件系统元数据。
            $source = [IO.File]::OpenRead([IO.Path]::Combine($result.Candidate, $name))
            try {
                $target = [IO.File]::Open($dest, [IO.FileMode]::CreateNew)
                try { $source.CopyTo($target) } finally { $target.Dispose() }
            } finally { $source.Dispose() }
        }
        $result.Copy = Test-Tree $app
        $config = "$app\AppConfig.json"
        $writer = [IO.StreamWriter]::new([IO.File]::Open($config, [IO.FileMode]::CreateNew), $utf8)
        try { $writer.Write('{"保存程序设置":true,"检查更新间隔":2147483647}') } finally { $writer.Dispose() }
        $result.Stage = 'Launch'
        Invoke-Smoke $app $work
        $result.Stage = 'Readback'
        $result.CopyAfter = Test-Tree $app -WithConfig
        $result.InputAfter = Test-Tree $result.Candidate
        $saved = [IO.File]::ReadAllText($config, $utf8) | ConvertFrom-Json
        if (!$saved.保存程序设置 -or $saved.检查更新间隔 -ne [int]::MaxValue -or $saved.窗口设置.宽 -le 0 -or
            $saved.窗口设置.高 -le 0 -or [IO.Directory]::GetFileSystemEntries($work).Length) { throw '退出配置或工作目录复核失败' }
        $result.UpdateInterval = $saved.检查更新间隔
        $result.ConfigSha256 = (Get-FileHash -LiteralPath $config).Hash
    }
    $result.Status = 'Passed'
    $result.Stage = 'Complete'
} catch {
    $result.Error = $_.Exception.Message
    $result.Line = $_.InvocationInfo.ScriptLineNumber
} finally {
    if ($stage) {
        try { [IO.Directory]::Delete($stage, $true) }
        catch { $result.Status = 'Failed'; $result.CleanupError = $_.Exception.Message }
    }
    $result.FinishedUtc = [datetime]::UtcNow.ToString('o')
    $json = $result | ConvertTo-Json -Depth 6
    if ($output) {
        try {
            $bytes = $utf8.GetBytes($json)
            $output.Write($bytes, 0, $bytes.Length)
        } finally { $output.Dispose() }
    }
    $json
}
if ($result.Status -ne 'Passed') { exit 1 }
exit 0
