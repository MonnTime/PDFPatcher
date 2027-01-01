#requires -Version 5.1
# 仅用于 T6.4 内部样本。Source 为留存的普通构建；LegacyExe 只用作错包数据。
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$LegacyExe,
    [Parameter(Mandatory)][string]$Evidence
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3
$manifest = "$PSScriptRoot\Internal-9faea8b.tsv"
$digest = '648D0754F582F9FF23EFD1DC2792D88904E4A32160E81527C862783739E9944C'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$lines = [IO.File]::ReadAllLines($manifest, $utf8)
$sha = [Security.Cryptography.SHA256]::Create()
try { $actual = [BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes(($lines -join "`n")+"`n"))).Replace('-','') }
finally { $sha.Dispose() }
if ($actual -cne $digest -or (Get-FileHash -LiteralPath $LegacyExe).Hash -cne '26CF56FDE45AAEB990121B9B0F1DF8F21879701947034A3DC00C99DFCE4D73C5') {
    throw '需要 T6.4 独立清单以及 T6.1 所列的旧版 EXE'
}
if (Get-Process PDFPatcher -ErrorAction Ignore) { throw '已有 PDFPatcher 实例' }
$Source = (Get-Item -LiteralPath $Source).FullName
$LegacyExe = (Get-Item -LiteralPath $LegacyExe).FullName
$Evidence = [IO.Path]::GetFullPath([IO.Path]::Combine($PWD.Path, $Evidence))
if ($Evidence.StartsWith($Source + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $Evidence.StartsWith([IO.Path]::GetDirectoryName($LegacyExe) + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw '证据目录必须独立于输入'
}
$null = New-Item -ItemType Directory -Path $Evidence
$candidate = "$Evidence\候选 [1] 目录"
$passed = [Collections.Generic.List[string]]::new()

function Invoke-Case([string]$Name, [string]$Failure = '', [hashtable]$Options = @{}) {
    $report = "$Evidence\$Name.json"
    $settings = @{Candidate=$candidate; Manifest=$manifest; ExpectedSha256=$digest; Report=$report; Launch=$true}
    foreach ($key in $Options.Keys) { $settings[$key] = $Options[$key] }
    $json = & "$PSScriptRoot\ReleasePackage.ps1" @settings
    $code = $LASTEXITCODE
    $r = $json | ConvertFrom-Json
    if ($Failure) {
        if ($code -ne 1 -or $r.Status -ne 'Failed' -or $null -ne $r.ProcessId -or !$r.Error.Contains($Failure)) {
            throw "${Name}：应在启动前拒绝，预期 $Failure，实际 $json"
        }
    } else {
        if ($code -or $r.Status -ne 'Passed' -or $r.Input.Files -ne 150 -or $r.Input.Directories -ne 66 -or
            $r.Input.Bytes -ne 26700921 -or $r.Input.Sha256 -cne $digest) { throw "${Name}：$json" }
        if ($settings.Launch) {
            if (!$r.ProcessId -or $r.ExitCode -ne 0 -or $r.FaultEvents.Count -or $r.DefaultIndex -ne 12 -or
                $r.Pages.Count -ne 13 -or $r.UpdateInterval -ne [int]::MaxValue -or $r.ProcessSha256 -cne $r.Identity.ExeSha256 -or
                $r.Copy.Sha256 -cne $digest -or $r.CopyAfter.Sha256 -cne $digest -or $r.InputAfter.Sha256 -cne $digest -or
                $r.ProcessPath -ieq "$candidate\PDFPatcher.exe" -or [IO.File]::Exists($r.ProcessPath)) { throw $json }
        } elseif ($null -ne $r.ProcessId) { throw '静态核验启动了产品' }
    }
    # 输出路径不安全时只能从标准输出取报告。
    if (!$Options.ContainsKey('Report') -and [IO.File]::ReadAllText($report, $utf8) -cne $json) { throw "报告不一致：$Name" }
    $passed.Add($Name)
    "PASS $Name"
}

function Test-BadManifest([string]$Name, [string[]]$Rows, [string]$Failure) {
    # 只为拒绝用例构造有独立摘要的错误清单，不读取候选目录来生成预期值。
    [Array]::Sort($Rows, [StringComparer]::Ordinal)
    $path = "$Evidence\$Name.tsv"
    [IO.File]::WriteAllText($path, ($Rows -join "`n")+"`n", $utf8)
    Invoke-Case $Name $Failure @{ Manifest=$path; ExpectedSha256=(Get-FileHash -LiteralPath $path).Hash }
}

try {
    foreach ($line in $lines) {
        $rel = $line.Split("`t")[0]
        $dest = [IO.Path]::Combine($candidate, $rel)
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        [IO.File]::Copy([IO.Path]::Combine($Source, $rel), $dest, $false)
    }
    Invoke-Case 'static' '' @{Launch=$false}
    Invoke-Case 'missing-path' '待验目录不存在' @{Candidate="$Evidence\missing"}
    Invoke-Case 'file-as-folder' '需要指定待验目录' @{Candidate="$candidate\PDFPatcher.exe"}
    Invoke-Case 'inside-report' '待验目录外' @{Report="$candidate\wrong.json"}
    if ([IO.File]::Exists("$candidate\wrong.json")) { throw '写入了待验目录' }
    $initial = (Get-FileHash -LiteralPath "$Evidence\static.json").Hash
    Invoke-Case 'existing-report' '报告已存在' @{Report="$Evidence\static.json"}
    if ($initial -cne (Get-FileHash -LiteralPath "$Evidence\static.json").Hash) { throw '覆盖了已有报告' }
    [IO.File]::Copy($manifest, "$candidate\self.tsv")
    Invoke-Case 'inside-manifest' '独立于待验目录' @{Manifest="$candidate\self.tsv"}
    [IO.File]::Delete("$candidate\self.tsv")
    Invoke-Case 'wrong-digest' '预期清单摘要不符' @{ExpectedSha256=('F'*64)}
    Invoke-Case 'wrong-layout' '公钥标记' @{Layout='Merged'}
    Test-BadManifest 'duplicate' ($lines + $lines[0].Replace('CLR.dll','clr.dll')) '清单路径重复'
    Test-BadManifest 'traversal' ($lines + "../$($lines[0])") '清单路径无效'
    Test-BadManifest 'forbidden' ($lines + $lines[0].Replace('CLR.dll','AppConfig.json')) '禁止随包项'
    Test-BadManifest 'incomplete' $lines[1..149] '清单缺少必需文件'

    # 配置本身通过长度和摘要检查后，还必须核对绑定目标。
    $config = "$candidate\PDFPatcher.exe.config"
    $badXml = '<configuration><startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup>' +
        '<runtime><assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1"><dependentAssembly>' +
        '<assemblyIdentity name="System.Resources.Extensions" publicKeyToken="cc7b13ffcd2ddd51"/>' +
        '<bindingRedirect newVersion="1.0.0.0"/></dependentAssembly></assemblyBinding></runtime></configuration>'
    $badBytes = $utf8.GetBytes($badXml)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $badHash = [BitConverter]::ToString($sha.ComputeHash($badBytes)).Replace('-','') } finally { $sha.Dispose() }
    [IO.File]::Move($config,"$Evidence\hold")
    [IO.File]::WriteAllBytes($config, $badBytes)
    $rows = $lines -creplace '^PDFPatcher\.exe\.config\t.*$', "PDFPatcher.exe.config`t$($badBytes.Length)`t$badHash"
    Test-BadManifest 'wrong-binding' $rows '绑定重定向与文件不符：System.Resources.Extensions.dll'
    [IO.File]::Delete($config)
    [IO.File]::Move("$Evidence\hold",$config)

    foreach ($rel in 'MuPDFLib.dll','itextsharp.dll','PDFPatcher.exe.config','zh-Hans\ModernWpf.resources.dll') {
        [IO.File]::Move("$candidate\$rel","$Evidence\hold")
        Invoke-Case ('missing-' + [IO.Path]::GetFileName($rel)) ('缺少文件：' + $rel.Replace('\','/'))
        [IO.File]::Move("$Evidence\hold","$candidate\$rel")
    }
    [IO.Directory]::Move("$candidate\zh-Hant","$Evidence\hold")
    Invoke-Case 'missing-directory' '缺少目录：zh-Hant'
    [IO.Directory]::Move("$Evidence\hold","$candidate\zh-Hant")
    [IO.File]::Move("$candidate\CLR.dll","$Evidence\hold")
    [IO.File]::Move("$Evidence\hold","$candidate\clr.dll")
    Invoke-Case 'wrong-case' '额外文件：clr.dll'
    [IO.File]::Move("$candidate\clr.dll","$Evidence\hold")
    [IO.File]::Move("$Evidence\hold","$candidate\CLR.dll")

    $exe = "$candidate\PDFPatcher.exe"
    [IO.File]::Move($exe,"$Evidence\hold")
    [IO.File]::Copy($LegacyExe,$exe)
    Invoke-Case 'winforms' '长度不符：PDFPatcher.exe'
    [IO.File]::Delete($exe)
    [IO.File]::Move("$Evidence\hold",$exe)
    $file = "$candidate\zh-Hans\ModernWpf.resources.dll"
    $bytes = [IO.File]::ReadAllBytes($file)
    $bytes[100] = $bytes[100] -bxor 1
    [IO.File]::WriteAllBytes($file,$bytes)
    Invoke-Case 'same-length' '摘要不符：zh-Hans/ModernWpf.resources.dll'
    $bytes[100] = $bytes[100] -bxor 1
    [IO.File]::WriteAllBytes($file,$bytes)
    foreach ($name in 'AppConfig.json','ObjectListView.dll','HtmlRenderer.WinForms.dll','ReleaseNavigation.ps1',
        'PDFPatcher.pdb','extra.dll','hidden.log','sample.pdf','saved.bak') {
        $file = "$candidate\$name"
        [IO.File]::WriteAllText($file,'fixture')
        if ($name -eq 'hidden.log') { [IO.File]::SetAttributes($file, [IO.FileAttributes]::Hidden) }
        Invoke-Case "extra-$name" "额外文件：$name"
        if ([IO.File]::ReadAllText($file) -cne 'fixture') { throw "改动了输入：$name" }
        [IO.File]::Delete($file)
    }
    foreach ($name in 'empty','OCR') {
        $null = [IO.Directory]::CreateDirectory("$candidate\$name")
        Invoke-Case "dir-$name" "额外目录：$name"
        [IO.Directory]::Delete("$candidate\$name")
    }
    $null = [IO.Directory]::CreateDirectory("$Evidence\target")
    $link = "$candidate\link"
    $null = New-Item -Path $link -ItemType Junction -Target "$Evidence\target"
    try {
        Invoke-Case 'nested-junction' '重解析点：link'
        Invoke-Case 'root-junction' '重解析点' @{Candidate=$link}
    } finally { [IO.Directory]::Delete($link) }

    [IO.File]::SetAttributes("$candidate\CLR.dll", [IO.FileAttributes]::ReadOnly)
    try { Invoke-Case 'launch' } finally { [IO.File]::SetAttributes("$candidate\CLR.dll", [IO.FileAttributes]::Normal) }
    if ([IO.File]::Exists("$candidate\AppConfig.json")) { throw '输入目录出现了配置' }
    "PASS $($passed.Count) cases; reports: $Evidence"
} finally {
    if ([IO.Directory]::Exists($candidate)) { [IO.Directory]::Delete($candidate, $true) }
}
