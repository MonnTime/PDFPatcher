# PDF 补丁丁 UI 重构执行方案（WPF + ModernWpf）

> 文档版本：1.5　　更新日期：2027-01-01　　分支：`feature/wpf-ui`　　原始审查快照：`d8bb3d4`
>
> 适用对象：接手 PDF 补丁丁界面重构的开发者或 AI 模型。背景见[《PDFPatcher项目分析与Rust重构评估报告》](PDFPatcher项目分析与Rust重构评估报告.md)。

**T5.7 [主页、关于与更新开发验收通过](#home-update)。** 见[迁移后功能与发行复核](T5.7-迁移后功能与发行复核.md)。[T6.1 内部验证优先](PDF补丁丁正式发行准备与验收方案.md#identity)，保留现有产品标识和版本。Windows 11 图标须在正式发行前补验，稳定版发行继续暂缓。

| 进度快照（产品和测试 `9faea8b`） | 结论与证据 |
|---|---|
| 52/52 项已提交并达到当时的推进条件 | T0、T1 各 4 项，F01～F16 共 16 项，T2 共 10 项，T3 共 5 项，T4 共 6 项，T5 共 7 项。按编号计数，不能推算发行进度。见[进度表](#task-status)。 |
| 11/11 个业务主页面已切换 WPF | 9 个普通页面、逐文档编辑器和结构探查器，加上关于及默认主页共 13 项。已移除隐藏主窗体和产品 WinForms 直接依赖，见[当前调用关系](#shell-state)。 |
| T4.6 已完成 A、B 及清理 | [独立构建、清理前后对照及回退](T4.6-清理与回归.md)。更新检查见 [T5.7](#home-update)。 |
| 稳定版发布暂缓 | T2.6 仅开发验收通过，[V01～V06](#release-gaps) 全部开放。RapidOCR 公开分发 D 另审。最终包、签名与合并、双系统、DPI、许可和回退见[发行验收](#release-checks)。 |

**阅读顺序：** [接手与验证](#start) → [阶段复核](#gates) → [范围](#scope)与[红线](#limits) → [探查器回归](#inspector-scope) → [T4 对话框与清理](#dialogs) → [T5 与发行](#finish)。查问题时按 [S01～S14](#smoke)、[F01～F16](#fix-results) 和第 10 节定位。第 3、4 节折叠的原始示例仅供追溯，不得据此重建分支或覆盖现有实现。

---

<a id="start"></a>

## 0. 给执行者的工作守则（必读）

### 0.1 换模型或换电脑时从这里开始

1. 在当前仓库运行 `git rev-parse --show-toplevel`、`git status --short --branch`、`git log -15 --oneline --decorate`。除明确标注的子目录外，路径相对仓库根目录；两台电脑的盘符和用户目录可以不同。保留他人未提交的修改。不要重建已有分支或重做 T0.1。
2. 用 `git merge-base --is-ancestor <提交号> HEAD` 逐个核对 `d8bb3d4`、文首最近的产品提交及最新决定（退出码 0 表示包含）。用 `git log -1 --oneline -- App Components Tests` 区分代码与文档更新。换机时本地未推送的提交、`baseline/`、OCR 离线归档、临时样本和日志不会自动同步。缺少前置提交时先报告差异，不以旧快照覆盖新工作。
3. **固定顺序：** T0.1～T0.4 → T1.1～T1.4 → T2.1～T2.3 → F01～F16 → T2.4～T2.10 → T3.1～T3.5 → T4.1～T4.6 → T5.1～T5.7 → 最终发行验收。F16 已在 `3be5104` 登记通过后恢复 T2.4。验收、授权和修复复验记录不增加任务编号。
4. 对照第 11 节任务行、最新失败或复验记录和用户暂停指令。已有改动先看 `git diff`、`git diff --cached` 和验证记录。`S` 是冒烟用例，`R` 是技术红线，`F` 是专项修复，`V` 仅指已批准的 T2.6 环境缺口。旧记录中的“下一步”以当时版本为准。

可直接交给下一位执行者的指令：

> 请先读文首交接及第 0～2、11 节，核对分支、进度和暂停指令。范围批准与开始实施分开记录；暂停期间不得自行开工或跳至后续任务。获准继续后，按顺序执行首个未完成任务，先确认复现条件和验收方法，再修改、构建、验证、独立提交并更新进度。不得用真实原件测试。结束时交代提交号、已测和未测项目、阻塞原因及下一项。

### 0.2 构建、基线和测试环境

| 用途 | 基准 |
|---|---|
| 改造前源码 | `fd1c35c`（原 net40）；`git diff --stat fd1c35c..d8bb3d4 -- App` 共 31 个文件，新增 1,933 行、删除 77 行 |
| 行为对照 | `05a05fa` 的 **net48 WinForms** 构建。`baseline/` 已被 Git 忽略。缺失时用 `git archive --format=zip -o "$env:TEMP\PDFPatcher-05a05fa.zip" 05a05fa` 导出到未占用的文件名，解压到新目录，在该目录还原、构建，复制完整 `bin/Release/` 作为对照。不要切换当前工作区，也不要用新版覆盖基线 |
| 审查版本 | `c6d767e` 为 T2.3 代码，`d8bb3d4` 为其进度记录。独立归档构建 Debug、Release x86 均为 0 错误、8 个既有警告。后续记录警告的变化 |

在仓库根目录使用 PowerShell。已验证的开发工具是 .NET SDK 10.0.405，支持 `.slnx`；优先使用当前机器可用的 SDK。首次构建、切换源码目录或依赖变化后还原。每步检查退出码，失败时先处理错误。

```powershell
$dotnet = if (Test-Path "$HOME\.dotnet\dotnet.exe") { "$HOME\.dotnet\dotnet.exe" } else { "dotnet" }
& $dotnet --version
& $dotnet restore PDFPatcher.slnx -p:Platform=x86
& $dotnet build PDFPatcher.slnx -c Debug -p:Platform=x86 --no-restore -v:q
& $dotnet build PDFPatcher.slnx -c Release -p:Platform=x86 --no-restore -v:q
```

- 输出为 `bin/Debug/`、`bin/Release/`。从完整输出的独立副本启动 `PDFPatcher.exe`，排除用户的 `AppConfig.json`，只使用临时配置。已有人在用输出目录时改用独立源码目录构建。不要覆盖 `baseline/`、`bin/OcrPreview*/` 或其中的用户配置。
- 新旧程序共用单实例机制。确认没有其他 PDFPatcher 实例后逐套串行运行，禁止结束用户进程。鼠标、拖放、跨进程窗口测试需独立、无遮挡的交互桌面；剪贴板测试只用可丢弃内容，遇占用或恢复失败须记录。功能测试可用宿主，退出、单实例和崩溃须另用独立 Release 进程。

**代码任务验证入口（仓库根目录，按受影响范围选择）：**

| 入口 | 用途、前提与证据边界 |
|---|---|
| `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 StartupTests` | S01、启动及转发。将末尾套件名换成 `NavigationTests` 验 S02 的切换通知、命令、输入和状态；按第 1.4 节补齐实际操作。 |
| `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/ReleaseNavigation.ps1` | 独立 Release 导航和退出。当前脚本断言 13 项、默认选中序号 12（主页）。页面类型与通知另用 NavigationTests 核对。 |
| `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/BatchPathPreflight.ps1` | F01 共用预检。脚本单独编译服务及用例，另验实际页面、写入、复读与失败恢复。 |
| [RunPageTests.ps1](Tests/RunPageTests.ps1) 的 `ValidateSet` 和 `$sources` | 从 `bin/Release/` 复制并编译 x86 测试宿主。自动书签、信息交换、合并需要 `baseline/`；修改 PDF 缺基线时可能仅警告，跳过对照不可记为已测。变更接口时检查共享测试源码及全部实现者。 |
| `OcrPageTests`、`EditorPageTests` | 普通轮排除 OCR 组件。真实组件轮在套件名后追加 `-OcrArchives <本机锁定归档目录>`，按[组件说明](Components/RapidOCR/README.md)在临时目录离线构建。无包、模拟、真实引擎分别登记，不自动下载或安装。 |

上表仅说明复验方法。每条命令分别检查 `$LASTEXITCODE`、跳过项和断言；测试目录会清理，需要复核的摘要与结果在清理前采集。不得把脚本存在、构建成功或宿主退出码当作功能通过。

### 0.3 每项任务的完成标准

1. 一次只做一项。改前完整阅读涉及文件和调用点，列出影响、旧版行为及验收场景。修改界面时保留中文文案、Tab 缩进和项目命名习惯。
2. 遵守第 2.1 节。旧文件保留至 T4.6（`Program.cs` 已在 T1.2 按原方案删除）。不新增第三方库，不升级现有 NuGet 包。遇到红线冲突、同一编译错误连续 3 次未解决、旧行为无法确认时，停止该项并报告具体证据和待决问题。
3. 代码任务必须 Debug、Release **x86** 编译通过，Release 能启动，执行 S01、S02、该任务指定用例和受影响的回归项。记录输入、实际输出和验证方式。必测项未通过或未测不得标记完整验收通过。仅第 0.4 节明确授权的环境缺口可保留至开发验收后。纯文档更新检查差异、编号、表格、路径和引用，不宣称重新做过运行测试。
4. **分阶段验收 S01、S02。** 从 F01 起每次都要验证启动、逐项切换导航和正常退出。S01 的默认内容与打开入口从 F11 起必须通过，S02 的切换通知从 F12 起必须通过，关于页允许占位至 T5.7。已安排在后续任务的缺口要记录且不得恶化；出现新回归先处理。
5. 用 `git diff --check` 检查差异，只提交该任务的改动。独立代码提交示例：`[UI-F01] 增加批次输入输出路径预检`、`[UI-T2.4] 迁移转换页面为图片`。代码提交后将短哈希、实测结果及遗留项填入第 11 节，按已有惯例另作 `docs: ...` 进度提交。纯验证任务用一个含结果的文档提交，记录被测代码版本。未经要求不推送。

---

<a id="gates"></a>

### 0.4 三级验收（2026-12-30 用户采纳）

**2026-12-31 用户调整：** 跨屏 DPI 为可选检查，适用于开发、完整验收和正式发行。不同缩放显示器之间的拖动、定位与窗口恢复未测时不阻塞推进，无需登记延期。保留单屏各缩放档位、窗口还原及 `PerMonitorV2` 要求。历史记录中的跨屏未测项按此规则处理。

**2027-01-01 用户确认继续：** 全屏时切换显示器（含相同缩放）也列为可选，适用上述三个阶段。其他要求不变。

保留 52 项任务、原顺序、14 个冒烟用例和全部红线。第 11.5 节 V01～V06 是本次批准的环境缺口，仅适用于 T2.6；其他任务不得自动沿用。新增延期须单独评审。已知缺陷、数据安全问题、崩溃、失败误报成功、未授权联网和可在本机执行的必测项不得延期。

1. **开发验收决定能否进入下一项。** 按 0.3 节完成本机必测、回归和可控故障模拟，在第 11 节单独记录被测版本、实际证据、未测范围与风险。只有上述环境缺口仍未测、其余开发要求全部满足时，登记“开发验收通过（存在延期项）”，按原顺序继续。模拟与真实结果分列，禁止用模拟关闭 V 项。此前按原方案通过的记录保留。
2. **阶段复核决定相关工作能否继续。** 节点见下表。每次在第 11 节记录环境、结论及依据。条件具备时立即补测；仍受限则逐项重评，涉及直接依赖且无法证明安全时暂停对应任务。发现失败立即登记并处理，撤回受影响的通过结论，修复后按原场景复验。
3. **正式发行验收决定能否发布。** 按第 1.3、8.1 节及 [RapidOCR 方案](RapidOCR%20正式接入实施方案.md)第 10 节验收。V01～V06 均须有真实环境证据并关闭，核对最终包哈希，另验 DPI、全量回归、签名、合并、许可及回退。任一发行必测项缺失或失败均暂缓发行。组件公开分发 D 仍需独立批准。

| 复核节点 | 核对事项 | 记录与结论 |
|---|---|---|
| T2.6 结束 | 识别、写回、文件保护和写入异常模拟 | `907a9f4`，允许继续；V01～V06 保留 |
| T2.10 结束 | 九个批处理页、路径、文件保护、任务互斥、V06 | `71c160e`，允许继续；缺可丢弃限容卷 |
| T3.2 前 | 阅读器坐标、部署、V04 | `0fad44b`，允许继续；缺合法 MODI 环境 |
| T3.4 前 | 编辑器接口、集成、V04、V05 | `42b72ad`，允许继续；真实双引擎未测 |
| T4.6 前 | 替代完整性、直接和间接依赖、必要授权、清理前回归及回退 | [T4.5 复核](#cleanup-review)通过，`d8f55f5` 登记清理授权，`37618b0` 记录 `c08ca6c` 前测 |
| T5.7 后 | 全量功能、延期项实测和最终包准备 | [本机复核和缺口](T5.7-迁移后功能与发行复核.md)，正式环境及最终包未具备，暂缓发行 |

<a id="scope"></a>

## 1. 目标与范围

### 1.1 目标

把 PDF 补丁丁的界面从 WinForms 迁移到 **WPF + ModernWpf**，获得 Fluent 风格外观、高分屏清晰显示、浅色/深色主题，同时**完整保留全部现有功能**。

`d8bb3d4` 是 T2.3 后的历史审查点（当时 2 个 WPF 业务页、9 个托管页、关于占位，首次启动无默认内容）。F11 已补默认入口；最新页面归属见文首和第 4.1 节。验收以实际功能、文档安全和配置兼容为准，页面切换、旧依赖清理、最终发行分别验证。

### 1.2 范围

下表列一般规则。只允许第 2.1 节逐项批准的限定例外；某文件曾在历史任务中修改，不自动授权本次再改。T4.5 如需扩大范围，逐文件列出原因、改动、验证及回退，获批并登记后方可实施。

| 范围内（允许修改） | 范围外（禁止改动） |
|---|---|
| `App/Functions/` 的界面、命令路由、文档生命周期、任务启动和输出校验 | `App/Processor/`（PDF 处理算法），除 T0.4、T4.1 指定的弹窗替换外，按 R05 及其逐项授权处理 |
| `App/MainForm*.cs`、`App/ShellHelper.cs`、`App/Toolkit.cs`；`App/AppContext.cs`、`App/ConfigurationSerialization.cs` 仅限明确指定的界面和配置适配 | `App/Model/`、`App/Options/`（除已完成的 T0.4 指定替换，其他变更须先评审） |
| `App/Common/` 中与界面相关的部分（`FormHelper.cs`、`CustomButton/`、`ImageBox/`、`ObjectListViewHelper.cs`） | `App/Lib/`（第三方 DLL 二进制） |
| `App/PDFPatcher.csproj`、`App/App.xaml(.cs)`、`App/Common/app.manifest`、`App/app.config`、`App/ILRepack.targets`，按相应任务修改 | 授权协议、更新历史、许可证相关文本 |
| `App/Views/`、`App/ViewModels/`、`App/Services/`、对应界面资源和验证脚本 | `App/Processor/ContentParser/`、`App/Processor/Imaging/` |

### 1.3 最终验收标准

- 所有功能页和应用自有对话框均为 WPF 实现；项目源码、资源、配置及项目引用不再依赖 `System.Windows.Forms`（排除 `Lib/` 和生成目录）。先完成 T4.5 依赖评审，再执行 T4.6。
- 在 100%、150%、200% 缩放的显示器上文字和图标清晰。按第 0.4 节，跨屏 DPI 及全屏切换显示器可选。
- 浅色与深色主题可切换。
- 用旧版本生成的 `AppConfig.json` 可以被新版本直接读取，所有设置值保持不变。
- S01～S14、第 2 节的文件保护、文档隔离、任务与退出回归测试全部通过，无未解决的数据损失或崩溃问题。
- 第 1.5 节的两个目标系统运行同一份最终发行包，完成第 8.1 节验收并留存结果。可选 OCR 单独标注依赖和实测范围。

<a id="smoke"></a>

### 1.4 冒烟测试清单

所有用例只使用新建的临时样本。每轮从只读备份复制到独立目录，普通测试分开输入与输出；冲突测试仅在可丢弃的副本上故意同名。记录操作前后文件清单、长度和哈希（可用 `Get-FileHash`），用 PDF 读取器重新打开成品，核实页数、书签、内容和字段。不得单凭日志、进度或退出码判定成功。

| 样本 | 可重建的要求 |
|---|---|
| `A.pdf` | 12 页，每页有不同文本（如 `PAGE 1`～`PAGE 12`）；顶层书签 `Chapter1`、`Chapter5`、`Chapter9` 分别指向第 1、5、9 页；作者为 `B` |
| `B.pdf` | 2 页纯图片，每页 1 张可提取的独立图片；作者为 `C` |
| `C.pdf` | 3 页表单，每页有字段 `Entry1`～`Entry3` 之一，值分别为 `Value1`～`Value3`。交叉覆盖测试目录中**不要放此文件**，保留 `C.pdf` 作为待生成目标 |
| `D.pdf` | 5 页，与 A 的正文、标题明显不同，供跨文档保存验证 |
| `E.pdf` | 另备一份已知打开密码的加密测试文件，供 T4.1 测试。表单测试不覆盖密码框 |

下表第二列是**持续有效的验收目标**，末列只保留 `d8bb3d4` 的历史结果。F16 在 `e489304` 上复跑全部 14 项，见[独立验收](#f16-evidence)。之后各任务按受影响范围复跑，详见[后续迁移记录](#later-tasks)。不能将不同版本的历史通过合并为一次最终包验收。

| 编号 | 操作与验收目标 | 审查时的实测结果 |
|---|---|---|
| S01 | 无参数启动，主窗口和导航可用，默认内容及“打开文件”可用 | 启动通过；初始 `SelectedIndex=-1`，标题为“主页”但内容为空，“打开文件”没有接收页面，待 F11 |
| S02 | 切换所有导航项，页面显示正确，无崩溃，离开和选中通知正确 | 12 项可切换；关于为占位，通知不完整，待 F12、T5.7 |
| S03 | A 提取 `1-3`，核实 3 页及成功日志；C 提取 `2-3`；另测三种拆分、排除、多文件 | 通过。A 为 3 页；C 的 `Entry2`、`Entry3` 值保留并移到新第 1、2 页；此前 8 份输出的名称、页数、作者和逐页内容流与基线一致 |
| S04 | A+B 合并到新文件，顺序正确 | 通过，共 14 页 |
| S05 | 在“修改 PDF 文档”的设置框勾选删除书签，处理 A | 通过，输出 12 页且无书签 |
| S06 | 从 B 提取图片 | 通过，得到 2 张图片 |
| S07 | 对 A 逐页转换图片；另验图片 PDF 模式及覆盖确认 | 独立目录逐页输出 12 张通过；PDF 输出保护失败，见 F04 |
| S08 | 编辑器中打开 A，查看书签、翻页、缩放 | 单文档通过：3 个书签、翻至第 4 页、缩放至 125% |
| S09 | 修改 A 的书签标题，另存，关闭后重新打开 | 单文档通过：`ReviewTitle` 保留、12 页、保存后 `IsDirty=False`；跨文档见 F06、F07 |
| S10 | 探查器打开 A，显示文档结构树 | 通过，3 个根节点；打开框过滤器问题见 F12 |
| S11 | 耗时任务点击取消；停止后日志显示“已经取消操作”，进度和已完成数量一致 | 部分通过，取消生效但进度被填满，见 F14。直接关闭窗口另测 F08 |
| S12 | 旧配置启动、退出、再启动，检查位置、最近文件、各页设置和禁用保存；操作后再核对 | 原始、定制、最大化配置各连续启动两次，所测值 0 差异，禁用保存有效；转换图片后写错字段，见 F15 |
| S13 | 从资源管理器拖 PDF 至主窗口空白区，在编辑器打开；页面内拖放仍按原用途处理 | 未通过。源码仅设置 `AllowDrop=True`，缺少窗口级处理。真实拖放待 F11 实现后补测 |
| S14 | 已有实例时无参数、单文件、多文件再次启动；仅保留原实例，恢复并激活窗口，逐份打开转发的文件。普通、最大化和最小化均测试 | 部分通过，单文件可转发；最小化不恢复，多文件串档。见 F06、F11 |

`d8bb3d4` 另测了普通复制和移动重命名、自动生成书签 XML、信息文件改标题再导入（12 页、`ImportedTitle`）。F11、F16 和 T3.4 已补部分真实鼠标与拖放场景；剩余范围见第 11.5 节。

**回归定位表。** 下列为现有套件入口，逐项与上表目标核对，缺失的操作、独立进程或输出断言另补。不得按套件名称推定覆盖率。

| 受影响场景 | 优先复跑的套件或脚本 | 需额外确认 |
|---|---|---|
| S01、S02、S13、S14，F09～F12 | `StartupTests`、`NavigationTests`、`RecentExitTests`、`ExplorerDropTests`、`ReleaseNavigation.ps1` | 首次参数与再次转发、最小化恢复、真实鼠标、离开通知和正常退出事件 |
| S03～S07，F01～F05、F13 | `ExtractPageTests`、`MergeDocumentTests`、`PatcherPageTests`、`ExtractImageTests`、`RenderImageTests`、`BatchPathPreflight.ps1` | 独立临时样本、页序、表单、图片、元数据、派生路径、锁定、拒绝覆盖和重试 |
| S08～S10，F06～F08、F12 | `ReaderTests`、`BookmarkTreeTests`、`EditorDocumentTests`、`EditorPageTests`、`UndoBranchTests`、`SaveDocumentTests`、`CloseTests`、`NavigationTests` | 主窗口与独立控件分开；同时有隐藏编辑器和探查器，核对跨文档保护、撤销保存点、重开、未保存退出 |
| T3.5 结构 XML | `InspectorTests`、`InfoExchangeTests` | 树选择、边界页码、重叠去重、命令顺序与字节、隔离设置和覆盖保护 |
| T4.1 密码 | `PasswordTests` | 样本 E 的书签标题、取消、缓存及重试；独立进程验证真实窗口 |
| S11、S12，F08、F10、F14、F15 | `CloseTests`、`TaskExclusionTests`、`ConfigurationTests` 和涉及的业务套件 | 任务中关窗、部分失败、真实提交数量、配置重启两轮、损坏和禁用保存 |
| 14 项之外的业务分支 | `RenamePageTests`、`AutoBookmarkPageTests`、`InfoExchangeTests`、`OcrWorkspaceTests`、`OcrWritebackTests`、`OcrProtocolTests`、`OcrPageTests` | 对照 `05a05fa` 和已批准的行为差异；OCR 另见[接入方案](RapidOCR%20正式接入实施方案.md)第 9 节 |

### 1.5 Windows 10 与 Windows 11 兼容范围

**目标是同一份 `net48`、`x86` 发行包运行于 Windows 10 22H2 x64 和 Windows 11 x64。** Windows 10 开发机有运行记录；两套系统的干净普通用户环境和同一最终包均待验证。

| 环境 | 依据与待办 |
|---|---|
| Windows 10 22H2 x64 | 审查机 `10.0.19045`，.NET Framework `Release=533325`（4.8.1）。完成上述测试。Home/Pro 22H2 的常规支持已于 2025-10-14 结束，产品兼容范围与系统维护期限分开说明 |
| Windows 11 x64 | 初版内置 .NET Framework 4.8，22H2 起内置 4.8.1；WOW64 可运行 x86 桌面程序。待干净实机或虚拟机验证，记录具体系统版本及补丁号 |
| 用户端依赖 | .NET Framework 4.8 或兼容更新；ModernWpfUI `1.0.0-rc.1` 提供 `net462` 资源。开发用 .NET SDK 不是用户端运行要求 |
| 原生依赖 | EXE、`MuPDFLib.dll`、`FreeImage.dll` 均为 x86；MuPDFLib 依赖 `MSVCP140.dll`、`VCRUNTIME140.dll`、Universal CRT。检测或提供兼容的 **VC++ v14 x86** 运行库；仅装 x64 版不足 |
| OCR | 主程序仍为 x86。RapidOCR 是可选的 x64 CPU 离线进程，另核组件运行库、CPU 和许可。MODI 正向识别只在已有合法 32 位 COM 组件及语言的隔离环境验证，不安装旧组件。缺引擎时提示或禁用相应入口，不静默切换；合格 XML 独立写回及其他业务仍可用 |

不将结果外推至更早的 Windows 10、ARM64 或其他系统。微软资料：[框架与 Windows 对应版本](https://learn.microsoft.com/zh-cn/dotnet/framework/install/on-windows-and-server) · [框架系统要求](https://learn.microsoft.com/zh-cn/dotnet/framework/get-started/system-requirements) · [WOW64](https://learn.microsoft.com/en-us/windows/win32/winprog64/running-32-bit-applications) · [VC++ 运行库](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist) · [Windows 10 生命周期](https://learn.microsoft.com/en-us/lifecycle/products/windows-10-home-and-pro)。

---

<a id="limits"></a>

## 2. 硬性约束与 T2.3 后专项修复

### 2.1 硬性约束（红线）

2026-12-31 用户在 T4.5 复审通过后明确批准进入 T4.6，按第 7.4 节以 `c08ca6c` 为基准执行前测、迁出、限定解耦、旧界面与无用项目引用清理及独立后测。保留第三方文件、处理算法和发行限制。

2026-12-31 用户明确批准 [T4.5 第 1 节](T4.5-清理前依赖与兼容性评审.md) A、B、C（评审 `972d9d9`，产品回退 `fdbf411`）。先执行 C：可见主窗导出、退出和单屏恢复，F12、安全关闭当前功能、探查器递归展开与多行编辑复验。复审通过并完成清理前回归后，随清理执行 A（R03：仅 `Options/WindowStatus.cs` 的窗体适配和状态类型、`Options/ToolbarOptions.cs` 的旧按钮工厂，保留配置键值）和 B（仅 `Model/PdfInfoXmlDocument.cs` 及 R05 `Processor/Worker.cs`、`Processor/DocInfoExporter.cs`、`Processor/PdfPageExtractor.cs` 的产品名、版本来源，保留格式版本、处理算法和写入顺序）。逐项验证和回退按清单，不授权立即删除或发行。

所有阶段适用，包括专项修复。下文列出处理层文件用于核对现有行为，**不代表允许修改**。如需例外，先明确文件、最小改动、配置兼容验证和回退办法，取得用户确认并更新本节后再实施。

| 编号 | 约束 | 原因 |
|---|---|---|
| R01 | 保持 C# 和 `.NET Framework 4.8`（`net48`），不得切换运行时或重写处理核心 | `App/Lib/MuPDFLib.dll` 是为 .NET Framework 编译的 C++/CLI 混合程序集；构建所用 SDK 版本与目标运行时分开 |
| R02 | 平台保持 `x86`，不得改为 AnyCPU 或 x64 | MuPDFLib.dll 只有 x86 版本 |
| R03 | 不改已有选项、字段、序列化名称和含义；保持旧 `AppConfig.json` 的读写兼容 | PowerJson 按名称序列化。新增设置需按任务授权，旧配置缺少该值时给出兼容默认值 |
| R04 | 不删除、不替换 `App/Lib/` 下任何文件 | MuPDFLib、iTextSharp、FreeImage 等核心依赖 |
| R05 | 不改动 `App/Processor/` 中的算法逻辑；允许的改动只有 T0.4 与 T4.1 列出的对话框调用替换 | 保证 PDF 处理行为不变 |
| R06 | 不删除 `App/Properties/AssemblyInfo.cs`，不在 csproj 中开启 `GenerateAssemblyInfo` | 否则产生重复的程序集特性，编译失败 |
| R07 | 固定 `ModernWpfUI` **1.0.0-rc.1**，不得自行升级或降级 | 保持已验证的框架、资源键和构建依赖 |
| R08 | 保留 `App/app.config` 和 `App/Common/app.manifest` | 保留运行时声明与 `PerMonitorV2`；T4.6 清理 WinForms 专属配置后重新验证 DPI |
| R09 | 保留程序的单实例互斥逻辑（`Mutex`）与窗口标题格式 `PDF 补丁丁 [版本号]` | 第二个实例靠窗口标题前缀找到第一个实例并转发参数 |
| R10 | 不引入 Avalonia、WinUI、MAUI、Blazor 等其他 UI 框架 | 与本方案冲突 |

**T2.6 限定例外（2026-12-30）：** 用户对 `61b506c` 方案及“批准 A、B、C，D 暂缓”的建议回复“接受建议继续”。以下范围优先于第 0.3 节及上表的一般限制：

- A（R01、R02）：仅允许 `Components/RapidOCR/` 源码、离线构建工具和可选 x64 CPU 私有运行包，依赖限[接入方案](RapidOCR%20正式接入实施方案.md)第 3 节锁定版本。主程序仍为 C# net48 x86，项目引用、`App/Lib/` 不变。
- B（R05）：处理层仅限 `App/Processor/OcrProcessor.cs`、`App/Processor/Worker.cs` 的 `Ocr`、`ImportOcr` 及专用重载、`App/Processor/ContentProcessors/ImportOcrResultProcessor.cs`。限引擎注入、临时文件隔离、状态、写回保护及横排定位。
- C（R03）：引擎仅本次会话有效，不新增持久化字段；保留旧语言编号、配置及 XML，按接入方案第 6 节严格拒绝不可靠写回，保留结果。用旧配置往返、两次重启及旧 XML 验证。按第 10 节回退，保留安全保护，必要时停用写回。
- D 暂缓。不得公开分发、自动安装、联网识别或安装旧版组件。其他红线及原任务顺序不变。

**T2.8 限定例外（2026-12-30）：** 用户对 `9777d65` 后提出的首行标题修复回复“批准”。R05 仅允许在 `App/Processor/AutoBookmarkCreator.cs` 中实现 `FirstLineAsTitle`：开启时按页取第一行有效文本，跳过最小字号限制，保留过滤、页码范围及首页规则，跳过空白页。关闭时维持原算法。不得将此授权扩展至其他处理文件或任务。

**T2.9 限定例外（2026-12-30）：** 用户对 `e026327` 后提出的末页分组修复回复“批准”。R05 仅允许修改 `App/Processor/DocInfoExporter.cs` 的 `ExtractPageSettings` 方法，确保末页尺寸、各页面边框及旋转设置正确分组。保留现有 XML 格式、配置和其他处理逻辑；调用层逐页复读，保留旧 XML 导入提醒。此授权不扩展到其他方法或任务。

**T2.10 限定例外（2026-12-30）：** 用户对 `bf4932e` 后提出的书签修复回复“批准”。R05 仅允许 `App/Processor/PdfDocumentCreator.cs` 构造函数始终初始化合并书签容器，以及 `App/Processor/Worker.cs` 的 `MergeDocuments` 按 `Importer.ImportBookmarks` 决定是否读取信息文件书签。保留列表书签、源 PDF 书签、元数据、页码标签和配置兼容性。此授权不扩展到其他处理逻辑或任务。

**T2.10 JPEG 限定例外：** 用户对 `9a039dd` 后提出的精确裁剪方案回复“批准”。R05 仅允许 `App/Processor/PdfDocumentCreator.cs` 的 `LoadImage` 核对 JPEG 无损裁剪尺寸，正确时保留原结果，尺寸不符时从原图按像素裁剪，以无损 PNG 嵌入并复核尺寸。失败停止，保留源图隔离和旧目标保护。不扩展至其他处理方法、依赖或配置。

**T3.3 撤销保存点限定例外（2026-12-31）：** 用户对 `b10c7f9` 后提出的限定修复回复“批准”。R05 仅允许在 `App/Processor/InfoXmlProcessors/UndoAction.cs` 的 `UndoManager.AddUndo` 确认操作非空后、入栈前，若当前深度低于保存深度，将旧保存深度置为 `-1`。正常撤销到保存点、重新保存和清空语义不变。按 11.4 节专项复验并核对旧配置重启；回退只撤销该修改，保留失败回归并恢复阻塞。不得扩展到其他方法、处理文件、配置或依赖。

**T3.4 页码标签限定例外（2026-12-31）：** 用户对 `75157f3` 后的提案回复“批准”。R05 仅允许 `App/Processor/Worker.cs` 的 `PatchDocument` 增加默认关闭的清空页码标签参数，仅在编辑器明确清空且无替代标签时移除 `pdf.Catalog` 中的 `PdfName.PAGELABELS`。非空写入、其他调用和批处理语义不变。其余修改限编辑器层和测试，不改其他处理文件、旧配置字段或依赖。复验、旧配置重启及回退见 11.4 节 `397e800`。

**T3.5 功能范围决定（`8e5a9b4`）：** [方案 B](#inspector-scope)只批准功能范围，没有新增 R01～R10 例外。T2.9 对 `ExtractPageSettings` 的授权不覆盖 `PdfContentExport`、XML 写入设置或探查器对象模型。

**T3.5 模型层限定授权（2026-12-31）：** 用户对 `a6473bb` 后的[限定提案](#inspector-model)回复“批准”。仅限 `App/Model/DocumentObject.cs` 的 `UpdateDocumentObject` 和 `RemoveChildByName`，不涉及 R05、其他模型方法或配置。

**T3.5 结构 XML 的 R05 限定授权（2026-12-31）：** 用户对 `c4004a7` 后的[限定提案](#inspector-xml-operator)回复“批准”。仅允许修改 `App/Processor/PdfContentExport.cs` 中 `ExportProcessor.InvokeOperator` 选择文字操作数的表达式：双引号取下标 2，`Tj` 和单引号仍取 0。不改共享解析器、异常处理、其他命令、格式、配置或依赖。

**T4.1 加密 PDF 书签限定授权（2026-12-31）：** 用户对 `9ab0052` 后的[限定提案](#encrypted-bookmark)回复“批准”。仅将 `App/Functions/Editor/Controller.cs` 的 `_LoadBookmarkWorker_DoWork` 中 `MuPDF.Document.Open(path)` 替换为 `MuPdfHelper.OpenMuDocument(path)`。不改变书签解析、密码编码、缓存或异常处理，不扩大 `Processor/` 授权。

**T4.1 MuPDF 资源释放 R05 限定授权（2026-12-31）：** 用户对 `809606b` 的[限定提案](#password-release)回复“批准”。仅允许在 `App/Processor/MuPdfHelper.cs` 的 `OpenMuDocument` 中释放打开后未成功返回的文档，保留原异常和成功返回时的所有权约定。

### 2.2 修复阶段的范围与证据

**F01～F16 已逐项完成。** 第 2.3～2.6 节保留原始故障、修复要求和可重复的验收场景，供后续每次改动回归。8 个 P0 对应 F02～F08（F08 含两项）。新旧版本都存在的原件破坏行为同样必须修复。

- **定位基准：** 下列源码路径省略 `App/` 时相对该目录，行号对应 `d8bb3d4`。后续按类名、方法和调用关系查找。`P0-01`～`P0-08` 对应审查报告第 2 节的第 1～8 项，和第 10 节的陷阱编号 `P01`～`P15` 分开记录。
- **证据口径：** “回归”表示对比旧实现或实测结果确认的差异；“沿用”指当时相关旧代码仍在使用。仅注明“新旧实测”的项目有同场景对照。“尚未实测”“待定位”等均指原始审查时点，F07、F08 探查器补测和 F09 异常定位见[第 11.3 节](#fix-results)。
- **改动边界：** 共用规则放在 `Services/`，路径与参数从界面或 ViewModel 收集。过渡期直接在托管页入口接入保护；迁移时由新页面继承。保留 `Worker` 处理算法和正常输出语义，禁止把危险操作留到该页面以后重写时才处理。

**后续任务必须保留的文件与状态保护：**

1. 按实际展开结果整批预检，保护所有输入、其他打开文档及待加载路径；拒绝无法确定实际去向的重解析点。普通导出禁止覆盖源。对明确支持的原位保存逐份单独确认，不能沿用批量“全部覆盖”。编辑器保存书签文件与覆盖 PDF 分别确认。
2. 同卷隔离生成，关闭并复读后复核目标与授权，再新建或替换；禁止先删旧文件。按格式验证内容，保留已完成项，失败或取消保留原件、旧目标及可重试的修改。动态附属输出在暂存区确定清单后须整批复检再提交，见 T2.9。
3. 任务互斥覆盖按钮、快捷键、菜单、文件转发、拖放及后台回调。总进度只计成功和跳过，失败或取消不补满。关窗等待提交和清理完成后逐份处理修改；取消退出不能丢掉尚在窗口中的修改。参考 [BatchPathPreflight](App/Services/BatchPathPreflight.cs)、[DocumentSave](App/Services/DocumentSave.cs)、[主窗口关闭逻辑](App/Views/MainWindow.Closing.cs)。

<details>
<summary>展开第 2.3～2.5 节：F01～F15 的原始故障、复现步骤与回归判据（定位基准 d8bb3d4）</summary>

### 2.3 F01：整批输入输出路径预检

**交付：** 在 `App/Services/` 增加与 WPF、WinForms 控件无关的校验逻辑，以及可重复执行的验证用例或脚本。沿用现有工具链。F01 验证的是输入、输出清单及冲突判定，界面和实际写入由 F02～F05、F07 逐一接入。

1. 输入为整批源文件、展开后的每一个实际输出、所属行或分组和操作类型。返回冲突类别、相关行号、完整路径与可显示的中文原因。预检期间不创建、删除、移动或截断任何文件，不修改用户配置。
2. **由调用方确定实际输出。** 重命名的 `Worker.GetExpandedFileName` 使用 `Path.GetFullPath`；提取的 `PdfPageExtractor.RewriteTargetFileName` 通过 `FileHelper.MakePathRootedAndWithExtension` 以各源文件目录为基准，三个 `SeparateBy...` 方法还会派生文件名。保留各自的基准目录，展开替代符、分组、编号、目录与扩展名后再比较。共用预检统一绝对路径、分隔符、`.`、`..` 和 Windows 大小写比较。不要把含 `<作者>` 的原始模板直接交给 `Path`。
3. 在**第一次写入前**检查全部输入是否存在、每个目标是否合法、目标是否命中任一输入、多个目标是否重复、文件和目录用途是否冲突。预览和执行使用同一规则；编辑、重排或磁盘状态变化后重验。无法确定实际去向时停止并说明理由。不得仅检查第一行或仅比较当前源和目标。
4. 区分“必须阻止的冲突”和“允许用户确认的已有输出”。输入冲突及重复目标不进入普通覆盖确认；仅明确支持的本文件原位保存走单独确认和保护流程。普通已有目标保留覆盖、跳过、取消语义；使用 `FileHelper.CheckOverwrite` 的入口保留 Shift 批量选择，新批次重置选择。`FilePickerBox.BrowseFile` 目前设置 `OverwritePrompt=false`，手填、浏览、拖放、历史记录都应受同一检查。
5. **各接入任务的写入要求：** 保护旧输出和原件；必要时先在目标同卷的独立临时位置生成，关闭句柄并校验结果后再替换。失败或取消只清理本次未完成的临时文件，保留可读的已完成项并报告数量；移动模式仅在该项成功后移除源。禁止先删除旧目标再尝试生成。若现有 `Worker` 无法在界面层保证这些条件，按 2.1 节报告最小例外，禁止静默放宽验收。

| F01 最少用例 | 期望判定 |
|---|---|
| 两个源分别输出到不同的新路径；合并时同一源被有意引用两次 | 合法，不能把复用输入误当成重复输出 |
| A→B、B→C；A→B、B→A；A 和 B 均→D | 整批拒绝，能指出冲突双方；交换顺序结论不变 |
| 目标与源仅大小写、相对路径、分隔符或补齐 `.pdf` 后相同 | 识别同一路径；普通写入拒绝，重命名同名可明确跳过，不能删除原件 |
| 目标 D 已存在且不属于任何输入；输入缺失；输出指向目录；第二行目标非法 | 分别报告待确认或具体错误。任一硬性冲突都应在第一个输出写入前发现 |
| 模板展开重名、拆分编号重名、同名书签、来自不同子目录的同名文件 | 以最终路径判定；不同目录且无交叉的同名输出可通过 |

**F01 验收：** 用例自行在临时目录准备输入和已有输出，直接向服务传入各组清单，断言判定、冲突双方及路径。对比调用前后目录清单及文件哈希，确认没有写入。把可重复运行的命令和结果登记在 11.3 节。此时页面尚未接入，不得把 F02～F05、F07 的问题标为已修复。

### 2.4 F02～F08：数据保护（P0）

**问题归属：** F02～F05 涉及沿用的写入逻辑或旧控件，F02 的新版预览也未发现冲突。多文档串档（F06）和未保存退出（F08）属于迁移回归；F07 中复用编辑器放大了原有保存风险。F08 的写入中关窗已在新外壳复现。F07、F08 另列的探查器风险来自源码核对，不计入已复现的 8 项。

#### F02 批量重命名与预览（P0-03）

- **复现：** 在同一临时目录选 A、B，命名模板填该目录下的 `<作者>.pdf`，勾选“保留原始文件”。点“测试命名模板”，A→B、B→C 的预览均未报错。执行时选择“是”后 A/B/C 均为 12 页且哈希相同，原 B 丢失；选“否”得到 12/2/2 页，选“取消”则 A/B 不变且不生成 C。每种选择单独准备副本。
- **入口：** `Views/Pages/RenamePage.xaml.cs` 的 `Preview_Click`、`Rename_Click`，`ViewModels/RenameViewModel.cs:25–90` 和 `Views/Dialogs/RenamePreviewDialog.xaml`。沿用的 `Processor/Worker.cs:898–974` 逐项展开，确认覆盖后先删除旧目标。
- **验收：** 预览标出所有冲突行；不经预览直接执行也必须拦截，A/B 哈希不变，C 不生成。正常复制、移动、排序、编辑作者后重验；另用无冲突的既有输出验证“是/否/取消”和写入失败保护。

#### F03 提取页面与拆分（P0-04）

- **复现：** A、B 同目录，多选提取 `1-2`，按页码范围拆分，不勾选“第一个文件名也添加编号”，输出填同目录下的 `<作者>.pdf`。同意覆盖后，B 已变成 A 的前两页、作者由 C 变 B，处理第二项才报“输入文件和输出文件不能相同”，C 未生成。
- **入口：** `ViewModels/ExtractPagesViewModel.cs:32–72`；对照 `Processor/PdfPageExtractor.cs:35–153,218–223`。旧逻辑仅比较当前输入与当前输出。
- **验收：** 提前拦截整个批次并保留 A/B。覆盖按范围（含 `;`、`；` 分组）、按页数、按顶层书签三种拆分；验证首份是否编号、后续 `[n]`、书签子目录、同名标题和多选普通路径。多选无替代符时，`ExtractPagesViewModel` 取目标的目录和各源文件名。复跑 S03，核对文件名、页数、内容和表单字段。页码有效性另见 F13。

#### F04 转换页面为图片或图片 PDF（P0-01）

- **复现：** 两次均选 A，页码填 `1-3`。未勾选“合并输出到图片 PDF 文件”，手填 A.pdf 为目标，12 页原件从 4,658 字节缩至 15 字节，无法打开。另一次勾选合并、输出至已有 B.pdf，原 2 页未经额外确认变为 3 页。
- **入口：** 旧 `Functions/RenderImageControl.cs:141–151,181–183,207–217`。扩展名决定写入分支，勾选状态决定是否调用同名保护，两者不一致。
- **验收：** 统一校验界面模式与实际输出类型，逐页图片只接受有效目录；合并 PDF 检查所有输入、实际目标和已有输出，任何模式不得截断输入。复跑 S07，增加单文件、多文件、合并 PDF、拒绝覆盖和中途失败用例。T2.4 沿用保护。

#### F05 合并文件（P0-02）

- **复现：** 将 A+B 合并到输入 B.pdf，发生 `IOException`，B 从 16,525 字节变为 1,526 字节，缺少 `%%EOF`，无法重开。
- **入口：** 旧 `Functions/MergerControl.cs:406–470`，对照 `Processor/Worker.cs:656–713` 中先创建目标、再逐个处理输入的顺序。
- **验收：** 包含分组、子目录和顶层独立输出模式，展开全部来源和目标。目标命中任一输入即阻止，输入哈希不变；无冲突合并通过 S04，验证已有目标选择和失败保护。T2.10 沿用保护。

#### F06 多文档隔离（P0-05）

- **复现：** 已有实例时再用第二实例同时传入 A、B，曾出现 `DocumentPath=A.pdf`、阅读器显示 B 的 2 页、书签树保留 A 的 3 个书签。旧版有多个编辑器，新壳按 `Function` 只缓存一个编辑器。
- **入口：** `Views/MainWindow.xaml.cs:137–187,269–279`、`Functions/Editor/Controller.cs:156–253`、`EditModel.cs`；参考 `MainForm.cs:466–495`。异步完成时 `LoadPdfDocument()` 使用的状态可能已被下一次加载修改。
- **验收：** 每个文档独立持有路径、加载状态、阅读器、书签树、撤销栈、修改标志和另存路径。支持切换、关闭单份文档；同一文件重复打开应定位到已开文档。连续转发 A/B、反序、重复、载入未完即切换，再逐份核对和另存。过期回调不得改写另一文档或已关闭视图。

#### F07 保存路径与覆盖确认（P0-06）

- **复现：** A 另存 `first-output.pdf` 后由第二实例转发 D，默认保存框仍指向前一输出。未勾选“覆盖原始 PDF 文件”，直接确定后原 12 页变为 5 页，无再次确认。
- **入口：** `Functions/Editor/Commands/SaveDocumentCommand.cs:92–107`、`Functions/Editor/SavePdfForm.cs:55–81`、`EditModel.LastSavedPdfPath`；`Processor/Worker.cs:394–416` 在 `suppressWarning=true` 时跳过确认。
- **探查器补测（源码发现，尚未实测）：** `Functions/DocumentInspector/DocumentInspectorControl.cs:788–837` 的 `SaveDocument()` 在同源确认选“否”后仍可能把原路径交给 `Save`；选“是”后先删除原件再移动临时文件。用 A 的独立副本分别验证拒绝、同意、另存和替换失败。拒绝时立即停止；替换失败时原件可读，编辑内容可重试。核对 `Common/FileHelper.cs:212–216`，`Path.GetTempFileName()` 会创建文件并返回绝对路径，不能据方法名假定该临时文件与目标同卷。
- **验收：** 使用真实默认保存框，下一文档不继承前一目标；手填、替代符和浏览选中已有目标时均明确确认。仅经用户明确选择才能覆盖当前源，其他已打开文档的原件须受保护。取消、失败保留旧文件和未保存标志，后台确认成功后才更新另存状态和清除修改标记。复跑 S09。

#### F08 未保存修改和任务中退出（P0-07、P0-08）

- **复现一：** 修改书签加粗，切到提取页，编辑器 `IsDirty=True`，关闭主窗口无提示退出。旧 `MainForm.cs:216–232` 会检查未保存文档；新 `Views/MainWindow.xaml.cs:109–130` 仅同步窗口和配置。
- **复现二：** 将 `1-12` 重复 180 次，以分号分隔拆分 A；生成第一份后正常关窗。独立 Release 一轮只留下 88 份，`out[88].pdf` 为 0 字节，退出码仍为 0。数量随时序变化。`App.xaml` 的 `ShutdownMode` 为 `OnMainWindowClose`。
- **探查器补测（源码发现，尚未实测）：** `DocumentInspectorControl.cs:87` 的 `IsDirty` 恒为 `false`，但第 128～143、549～563、660～674 行支持编辑、删除和添加对象。分别修改后尝试打开另一文件、切走再关窗，验证保存、放弃、取消以及 F07 的失败路径。只有实际修改才触发提示，成功保存后清除修改标志。与上述两项已复现问题分开记录，T3.5 再回归。
- **验收：** 关闭时先阻止新操作，检查所有运行中的任务和所有打开的文档（含隐藏页）。提供等待、请求取消任务或放弃退出的选择；等待后台写入、清理和回调结束，不能阻塞界面线程。逐份处理保存、放弃、取消；保存失败或取消必须保留窗口与修改。确认可退出后再保存配置、释放资源并退出。重复点关闭、任务与未保存文档并存、单文档关闭都要测，所有保留的成品必须可重开。

### 2.5 F09～F15：稳定性和功能修复

| 任务 | 审查时的问题与定位 | 验收要求 |
|---|---|---|
| F09 最近文件导致退出崩溃 | **迁移回归。** “修改 PDF 文档”→“添加文件”下拉→最近的 A，列表 0→1 行，等空闲再正常关窗。两种自动化点击方式下旧版均退出 0，新版独立 Release 均退出 `0xC000041D`，Windows 应用程序事件 1000 记录故障。`Functions/PatcherControl.cs:48–53,126–139` 是入口，崩溃调用栈尚未定位 | 先取得异常及释放顺序证据。正常启动退出、展开再收起、选择后退出三组重复测试。记录列表行数、退出码和对应进程的新事件；三组均正常退出，无未处理异常。不能靠吞异常或强制结束进程通过 |
| F10 后台任务互斥 | 添加 12 份文件时仍可点最近菜单，实际菜单项触发 `InvalidOperationException`（`BackgroundWorker` 正忙）。`PatcherControl` 只禁用隐藏窗体。`MergerControl.cs:380–383`、`InfoExchangerControl.cs:131–137` 有同类代码，后两处待实测 | 启动前统一判断 `OperationRunner`、旧主窗体任务、各页 `_AddDocumentWorker` 等状态，防止按钮、菜单、拖放、命令重入；忙时不得清空列表。成功、取消、异常后恢复可用。复测三页及 F08；与 F09 空闲退出崩溃分别验收 |
| F11 启动、转发、窗口拖放 | `App.xaml.cs:18–33` 首次启动忽略 `e.Args`，新旧实测仅新版首次带 PDF 未打开。`MainWindow.WndProc` 只 `Activate()`。无参数再次启动两版均不能恢复最小化；新版带文件转发后仍最小化。旧版带文件最小化时另有 `SplitterDistance` 异常。新主窗口未实现 S13 | 首次参数、第二实例、窗口拖放共用 F06 的打开逻辑。无参数有可用默认内容；恢复最小化前的普通或最大化状态再激活；测无参数、单/多 PDF、带空格中文路径和无效输入。主窗口处理未被页面消费的拖放，保留各页拖入及行排序。复测 S01、S13、S14 |
| F12 导航、选项与命令桥接 | 新 `MainWindow.Navigation_SelectionChanged` 只调用 `OnSelected`。从编辑器离开，搜索窗仍显示，`Deselected` 为 0 次，提取页源为空、状态栏仍显示 A；字号 9 改为 19 但视图仍为 9；探查器打开框 `Filter` 为空。参考 `MainForm.cs:260–261,516–574`、`Functions/Editor/Commands/ViewerCommand.cs:61–64` | 补离开、选中、活动文档状态、选项应用、默认按钮、打开/重置与过滤器；传递源路径时保留目标页已有输入。复测上述动作，切换多次不能重复订阅，隐藏页回调不覆盖当前状态。复跑 S02、S08～S10 |
| F13 提取页码有效性 | **新旧实测一致。** A 输入 `abc` 导出全部 12 页；`90-95` 或 `1-3` 同时排除 `1-3` 生成 0 页并记录成功。参考 `Model/PageRangeCollection.cs:81–121`、`Processor/PdfPageExtractor.cs:61–83,140–215` | 界面区分允许留空和非法范围，逐文件、逐分组核算排除后的有效页数，无效或结果为空时提前提示且不写文件。保留合法倒序、负页码、分组和排除语义。复跑 S03、F03 |
| F14 取消与进度 | 取消 F08 的 180 份任务，一轮生成 1 份后停止，日志显示已取消，进度却为 `2160/2160`。`Services/ShellServices.cs:98–106` 与 `MainWindow.xaml.cs:309–367` 无条件结束并填满进度，总进度只在重命名页处理 | 当前项和整批进度分开，区分成功、跳过、取消、部分失败和失败。部分 `Worker` 内部捕获异常后正常返回，不能仅凭 `RunWorkerCompleted.Error` 判成功。核对实际输出、日志及状态；复测 WPF 和托管页 S11，取消后能启动下一任务 |
| F15 配置写回与恢复 | 转换图片页码填 `1-3` 后，`导出图像设置.导出路径` 实际写成 `1-3`。旧 `Functions/RenderImageControl.cs:177`、`ExtractImageControl.cs:141` 都有错误赋值，前者已实测。新旧版对损坏配置均可能用默认值覆盖 | 两页分别设置不同路径、范围，执行单/多文件、取消、失败后重启，核对 `ImageRenderer.ExtractImagePath` 与 `ImageExtracter.OutputPath` 各自值。复跑 S12，保留禁用保存、只读设置；遇到损坏配置先保留可恢复副本，避免无提示覆盖 |

</details>

### 2.6 F16：恢复 T2.4 前的回归验收

1. 从待验收提交独立构建，按 0.2、0.3 节记录系统、程序集、构建结果和样本。复跑 **F01～F15** 的验收场景和 **S01～S14**，按编号填写实际结果。所有 P0 均须证明冲突被提前阻止、旧文件可复读、无串档及残缺成品；不得以“基线也失败”豁免。
2. 用独立 Release 验证首次启动、第二实例、空闲退出、最近文件退出、写入中关窗。验证真实窗口拖放、页面拖入和重命名行排序。此时 S01 必须有默认内容且能直接打开文件，S02 必须逐页验证离开和选中通知。仅关于页在 T5.7 前允许显示占位。新增回归先修复再重测。
3. **通过上述两项且第 11 节有验收记录，才能继续 T2.4。** 失败时将对应修复项重新标记为进行中，记录失败条件与版本，修复后重跑 F16。缺少必要环境则标记待验证并列出缺口。Windows 11、MODI 正向识别和签名发行包按对应任务及第 8.1 节另行验收，F16 不代表允许正式发布。

---

## 3. 阶段 0：基线准备与解耦（已提交）

已完成 net48、PerMonitorV2 配置和 `App/Common/Dialogs.cs` 抽象。两种 MSBuild 的资源处理有差异，保留项目中针对 `MSBuildRuntimeType == Core` 的设置。实际基线重建请用 0.2 节；高 DPI 视觉验收仍待补测。

<details>
<summary>展开 T0.1～T0.4 原始实施步骤（仅供追溯，不重复执行）</summary>

### T0.1 建立基线

**操作：**

1. 在当前仓库根目录执行 `git status`，核对已有修改。
2. 创建并切换到新分支：`git checkout -b feature/wpf-ui`。
3. 用 Visual Studio 2022 打开 `PDFPatcher.slnx`，分别以 Debug 和 Release 配置生成解决方案。
4. 把旧版 Release 输出目录（`bin/Release/`）的完整内容复制到仓库根目录下的 `baseline/`，并将 `baseline/` 加入 `.gitignore`。
5. 运行 `baseline/PDFPatcher.exe`，执行 1.4 节冒烟测试 S01～S14，把结果记入本文档末尾"进度记录"表。

**完成标准：** 分支已创建；两种配置编译成功；基线副本已保存；冒烟结果已记录。失败项也要记录，以区分旧版问题和迁移回归。

---

### T0.2 升级目标框架到 net48

**修改文件：** `App/PDFPatcher.csproj`

**操作：** 把第 5 行的 `<TargetFramework>net40</TargetFramework>` 改为 `<TargetFramework>net48</TargetFramework>`。其他内容不动（`DefineConstants` 中的 `NET40` 保留，代码中没有任何 `#if NET40`，无副作用）。

**验收步骤：**

1. Debug 与 Release 均编译通过。
2. 运行程序，确认 `bin/Debug/` 中仍有 `MuPDFLib.dll` 和 `FreeImage.dll`。
3. 执行 S01～S05，行为与基线一致。

**若失败：** 出现"找不到方法"或 `MissingMethodException` 类错误时，停止并报告，不要升级任何第三方 DLL。

---

### T0.3 修复高分屏模糊（Per-Monitor V2）

**修改文件：** `App/Common/app.manifest`、`App/app.config`

**操作：**

1. 在 `App/Common/app.manifest` 中，把 `<dpiAware>true</dpiAware>` 这一行替换为下面两行。注意两个元素的命名空间不同，必须原样照抄：

```xml
			<dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
			<dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
```

2. 把 `App/app.config` 的全部内容替换为：

```xml
<?xml version="1.0"?>
<configuration>
  <startup>
    <supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8" />
  </startup>
  <System.Windows.Forms.ApplicationConfigurationSection>
    <add key="DpiAwareness" value="PerMonitorV2" />
  </System.Windows.Forms.ApplicationConfigurationSection>
</configuration>
```

**验收步骤：**

1. 编译通过；确认输出目录中存在 `PDFPatcher.exe.config`。
2. 若显示器缩放为 100%，在 Windows 设置中临时调到 150% 或 200% 后运行程序：文字应清晰。
3. 执行 S01～S05。

**若失败：** 个别自绘控件（`Common/ImageBox/`、`Common/CustomButton/`）可能尺寸错位。记录现象，**不要在阶段 0 修复**，它们最终都会被替换。只有错位严重到无法操作时，才把 `app.config` 中的 `PerMonitorV2` 改为 `SystemAware`，并在进度记录中注明"T4.6 前需改回"。

---

### T0.4 引入对话框服务抽象

> 目的：让处理层不再直接弹出 WinForms 消息框。这是 WPF 之后能够接管所有提示框的前提。

**第 1 步：新建 `App/Common/Dialogs.cs`**，内容如下：

```csharp
using System;
using System.Text;

namespace PDFPatcher.Common
{
	/// <summary>
	/// 对话框服务的抽象。界面层通过实现此接口提供弹出提示框的能力。
	/// </summary>
	public interface IDialogService
	{
		/// <summary>显示错误提示框。</summary>
		/// <param name="message">提示内容。</param>
		void ShowError(string message);
		/// <summary>显示带异常详情的错误提示框。</summary>
		/// <param name="title">提示框标题。</param>
		/// <param name="exception">要显示的异常。</param>
		void ShowError(string title, Exception exception);
		/// <summary>显示信息提示框。</summary>
		/// <param name="message">提示内容。</param>
		void ShowInfo(string message);
		/// <summary>询问用户"是/否"。</summary>
		/// <param name="message">询问内容。</param>
		/// <returns>用户选择"是"时返回 true。</returns>
		bool ConfirmYesNo(string message);
		/// <summary>询问用户"是/否/取消"。</summary>
		/// <param name="message">询问内容。</param>
		/// <returns>"是"返回 true，"否"返回 false，"取消"返回 null。</returns>
		bool? ConfirmYesNoCancel(string message);
		/// <summary>询问用户"确定/取消"。</summary>
		/// <param name="message">询问内容。</param>
		/// <returns>用户选择"确定"时返回 true。</returns>
		bool ConfirmOkCancel(string message);
	}

	/// <summary>
	/// 对话框服务的全局入口。处理层代码只允许通过此类弹出提示框。
	/// </summary>
	public static class Dialogs
	{
		/// <summary>获取或设置当前使用的对话框服务。</summary>
		public static IDialogService Current { get; set; } = new WinFormsDialogService();

		public static void ShowError(string message) => Current.ShowError(message);
		public static void ShowError(string title, Exception exception) => Current.ShowError(title, exception);
		public static void ShowInfo(string message) => Current.ShowInfo(message);
		public static bool ConfirmYesNo(string message) => Current.ConfirmYesNo(message);
		public static bool? ConfirmYesNoCancel(string message) => Current.ConfirmYesNoCancel(message);
		public static bool ConfirmOkCancel(string message) => Current.ConfirmOkCancel(message);
	}

	/// <summary>
	/// 过渡期使用的 WinForms 对话框服务。提示框的文案与样式沿用 FormHelper 的现有实现。
	/// </summary>
	sealed class WinFormsDialogService : IDialogService
	{
		public void ShowError(string message) {
			System.Windows.Forms.MessageBox.Show(message, Constants.AppName,
				System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
		}

		public void ShowError(string title, Exception exception) {
			var s = new StringBuilder(title);
			s.AppendLine().AppendLine();
			s.AppendLine(exception.Message);
#if DEBUG
			s.AppendLine(exception.StackTrace);
#endif
			while ((exception = exception.InnerException) != null) {
				s.AppendLine();
				s.Append(exception.Message);
			}
			System.Windows.Forms.MessageBox.Show(s.ToString(), Constants.AppName,
				System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
		}

		public void ShowInfo(string message) {
			System.Windows.Forms.MessageBox.Show(message, Constants.AppName,
				System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
		}

		public bool ConfirmYesNo(string message) {
			return FormHelper.YesNoBox(message) == System.Windows.Forms.DialogResult.Yes;
		}

		public bool? ConfirmYesNoCancel(string message) {
			switch (FormHelper.YesNoCancelBox(message)) {
				case System.Windows.Forms.DialogResult.Yes: return true;
				case System.Windows.Forms.DialogResult.No: return false;
				default: return null;
			}
		}

		public bool ConfirmOkCancel(string message) {
			return FormHelper.ConfirmOKBox(message);
		}
	}
}
```

**第 2 步：替换处理层中的弹窗调用。** 范围**严格限定**为下列 4 个文件：

| 文件 | 替换规则 |
|---|---|
| `App/Processor/Worker.cs` | `FormHelper.ErrorBox(x)` → `Dialogs.ShowError(x)`；`AppContext.MainForm.ErrorBox(标题, 异常)` → `Dialogs.ShowError(标题, 异常)`；`FormHelper.YesNoBox(x) == DialogResult.No` → `Dialogs.ConfirmYesNo(x) == false`；`FormHelper.InfoBox(x)` → `Dialogs.ShowInfo(x)` |
| `App/Processor/PdfHelper.cs` | 同上；`FormHelper.ConfirmOKBox(x)` → `Dialogs.ConfirmOkCancel(x)` |
| `App/Processor/SourceItemSerializer.cs` | 同 Worker.cs 的规则 |
| `App/Model/SourceItem.cs` | 同 Worker.cs 的规则 |

操作方法：在每个文件中搜索 `FormHelper.` 与 `AppContext.MainForm.ErrorBox`，逐处替换。替换完成后，从 `Worker.cs` 顶部删除 `using System.Windows.Forms;`。

**当时保留：** `App/Functions/` 下的界面调用；`PdfHelper.cs` 与 `MuPdfHelper.cs` 中的密码框（T4.1 处理）；`Worker.cs` 多处产品名和版本号仍使用完整限定的 `System.Windows.Forms.Application`，须纳入 T4.5 评审。

**验收步骤：**

1. 编译通过。
2. 执行 S03；再在"提取页面"中故意填一个不存在的文件名并执行，确认仍能弹出错误提示。

</details>

---

## 4. 阶段 1：WPF 外壳上线（已提交）

<a id="shell-state"></a>

### 4.1 当前调用关系（`9faea8b`，下列路径相对 `App/`）

| 入口 | 现有实现与后续检查 |
|---|---|
| 启动和转发 | `App.xaml.cs` 的 `OnStartup` 解析参数并区分首实例与转发。`Views/MainWindow.xaml.cs` 的 `OpenStartupFiles` 无有效输入时选主页，有效输入进入编辑器；`OpenFiles`、`WndProc`、窗口拖放复用文档打开路径。保留 `Mutex`、标题前缀、`WM_COPYDATA`、最小化恢复与激活。 |
| 页面与文档 | `Navigation_SelectionChanged` 通过 `_Pages` 缓存普通页和 `InspectorPage`，编辑器按文档创建，`_Documents` 的条目持有 `EditorPage`。`ActivatePage` 仅向空源框或空探查器传递有效单份 PDF，不向批量列表追加，不覆盖已有输入。`ActivePageChanged` 通知实际选中页面。 |
| 命令与路径 | `ExecutePageCommand`、`SelectFunction` 和 `Services/ShellBridge.cs` 连接页面、设置、任务与可见外壳。`OtherDocumentPaths` 同时收集其他编辑器的 `DocumentPath`、`PdfPath` 和探查器的 `DocumentPath`、`PendingPath`；恢复副本 `RecoveryPath` 对探查器自身也保护。隐藏文档与当前文档同等保护。 |
| 忙碌与退出 | `Services/ShellServices.cs` 的 `OperationRunner` 与 `MainWindow.PrepareSaveWorker` 创建的保存线程共用 `Tracker` 和取消状态。`Views/MainWindow.Closing.cs` 还核对文件添加、文档加载、编辑器识别和保存；关窗等回调结束再处理修改、停止渲染、释放。单看后台线程的 `IsBusy` 不足以判断可退出。 |
| 设置与工具栏 | `Views/MainWindow.Settings.cs` 构建 WPF 工具栏、打开配置及自定义窗口、导入导出配置并切换可见主窗全屏。`Function.Options` 复用程序配置窗口。`Views/MainWindow.Update.cs` 和 `Services/UpdateChecker.cs` 处理自动、手动检查及取消。 |
| 配置及系统交互 | `CaptureWindow` 向导出和退出提供可见窗口快照。`AppContext.Shell` 指向 WPF 主窗，`EditorPage.Dialogs` 使用 Microsoft.Win32 文件框和 WPF 剪贴板。`Views/Dialogs/NativeDialogs.cs` 提供系统目录和颜色选择。 |

<details>
<summary>展开原过渡设计及 T1.1～T1.4 示例（历史参考，实际实现与示例有差异）</summary>

最初统计的旧页面对静态属性 `AppContext.MainForm` 的调用如下：

| `AppContext.MainForm` 的成员 | 调用次数 | 过渡期处理方式 |
|---|---:|---|
| `SetTooltip` | 75 | 挂在隐藏的旧 `MainForm` 上，调用仍成功，用户看不到提示 |
| `ErrorBox` / `ConfirmYesBox` | 32 | 沿用，仍弹出 WinForms 消息框 |
| `GetWorker` / `ResetWorker` / `IsWorkerBusy` | 25 | 沿用，旧页面继续使用旧 `MainForm` 的后台任务 |
| `SelectFunctionList` / `OpenFileWithEditor` / `ExecuteCommand` | 18 | `SelectFunctionList` 与 `OpenFileWithEditor` 需要桥接到 WPF 外壳（T1.4） |
| `Enabled` / `FullScreen` / `StatusText` / `FunctionControlChanged` | 14 | `StatusText` 在 T1.4 已桥接；任务互斥、页面切换和全屏仍需 F10、F12、T5.6 |

因此过渡期的关键做法是：**WPF 主窗口启动时创建一个永不显示的旧 `MainForm` 实例并赋给 `AppContext.MainForm`**。由于它从不显示，其 `OnLoad` 不会执行，旧 `MainForm.OnLoad` 中承担的启动逻辑必须在 WPF 主窗口中重新实现（T1.3 第 6 步）。

### T1.1 启用 WPF 并引入 ModernWpf

**修改文件：** `App/PDFPatcher.csproj`

**操作：**

1. 在 `<UseWindowsForms>true</UseWindowsForms>` 的下一行加入：

```xml
    <UseWPF>true</UseWPF>
```

2. 在包含 `ObjectListView.Official` 的 `<ItemGroup>` 中加入：

```xml
    <PackageReference Include="ModernWpfUI" Version="1.0.0-rc.1" />
```

3. 在 NuGet 管理器中还原包。若还原失败，停止并报告。

**验收步骤：** 编译通过；运行程序，外观与 T0.4 结束时完全相同（尚未使用 WPF 窗口）。

---

### T1.2 新建应用入口与最小主窗口

**新建文件：** `App/App.xaml`、`App/App.xaml.cs`、`App/Views/MainWindow.xaml`、`App/Views/MainWindow.xaml.cs`
**删除文件：** `App/Program.cs`（本任务允许删除）

**第 1 步：阅读 `App/Program.cs`**（28 行）。它做三件事：用 `Mutex` 保证单实例；若已有实例则用 `WM_COPYDATA` 把命令行参数发给它；否则运行主窗体。新入口必须完整保留这三件事。

**第 2 步：新建 `App/App.xaml`：**

```xml
<Application x:Class="PDFPatcher.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:ui="http://schemas.modernwpf.com/2019"
             ShutdownMode="OnMainWindowClose">
	<Application.Resources>
		<ResourceDictionary>
			<ResourceDictionary.MergedDictionaries>
				<ui:ThemeResources />
				<ui:FluentControlsResources UseCompactResources="False" />
			</ResourceDictionary.MergedDictionaries>
		</ResourceDictionary>
	</Application.Resources>
</Application>
```

**第 3 步：新建 `App/App.xaml.cs`：**

```csharp
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using PDFPatcher.Common;
using PDFPatcher.Views;

namespace PDFPatcher
{
	/// <summary>
	/// 应用程序入口。保留原有的单实例与参数转发逻辑。
	/// </summary>
	public partial class App : Application
	{
		Mutex _Mutex;

		protected override void OnStartup(StartupEventArgs e) {
			base.OnStartup(e);
			// 与原 Program.Main 一致：用互斥体保证只运行一个实例
			_Mutex = new Mutex(true, Constants.AppEngName);
			if (FormHelper.IsCtrlKeyDown || _Mutex.WaitOne(100)) {
				var window = new MainWindow();
				MainWindow = window;
				window.Show();
			}
			else {
				// 已有实例在运行：找到它，把命令行参数转发过去，然后退出
				Process.GetProcesses()
					.FirstOrDefault(p => p.MainWindowTitle.HasPrefix($"{Constants.AppName} ["))
					?.SendCopyDataMessage(String.Join("\n", e.Args));
				Shutdown();
			}
		}

		protected override void OnExit(ExitEventArgs e) {
			_Mutex?.Dispose();
			base.OnExit(e);
		}
	}
}
```

**第 4 步：新建最小化的 `App/Views/MainWindow.xaml`**（本任务只需要空壳，T1.3 再补全）：

```xml
<Window x:Class="PDFPatcher.Views.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:ui="http://schemas.modernwpf.com/2019"
        ui:WindowHelper.UseModernWindowStyle="True"
        Title="PDF 补丁丁" Height="720" Width="1180"
        MinHeight="480" MinWidth="820"
        WindowStartupLocation="CenterScreen">
	<Grid>
		<Grid.ColumnDefinitions>
			<ColumnDefinition Width="200" />
			<ColumnDefinition Width="*" />
		</Grid.ColumnDefinitions>
		<ListBox x:Name="_Navigation" />
		<ContentControl x:Name="_ContentHost" Grid.Column="1" />
	</Grid>
</Window>
```

**第 5 步：新建 `App/Views/MainWindow.xaml.cs`**，实现以下内容：

```csharp
using System;
using System.Windows;
using System.Windows.Interop;
using PDFPatcher.Common;

namespace PDFPatcher.Views
{
	/// <summary>
	/// WPF 主窗口。
	/// </summary>
	public partial class MainWindow : Window
	{
		/// <summary>旧 WinForms 主窗体。从不显示，仅作为未迁移页面的服务宿主。</summary>
		readonly MainForm _LegacyMainForm;

		public MainWindow() {
			InitializeComponent();
			// 创建不显示的旧 MainForm：未迁移的页面通过 AppContext.MainForm 调用它提供的后台任务、对话框等服务
			_LegacyMainForm = new MainForm();
			AppContext.MainForm = _LegacyMainForm;
			Title = Constants.AppName + " [" + Version + "]";
			SourceInitialized += MainWindow_SourceInitialized;
		}

		/// <summary>获取程序版本号，用于窗口标题。</summary>
		static string Version => System.Windows.Forms.Application.ProductVersion;

		/// <summary>接收其他实例通过 WM_COPYDATA 发来的文件路径。</summary>
		void MainWindow_SourceInitialized(object sender, EventArgs e) {
			var source = (HwndSource)PresentationSource.FromVisual(this);
			source.AddHook(WndProc);
		}

		IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
			if (msg == FormHelper.ProcMsg) {
				var m = System.Windows.Forms.Message.Create(hwnd, msg, wParam, lParam);
				var files = FormHelper.GetCopyDataContent(ref m).Split('\n');
				foreach (var item in files) {
					var p = new FilePath(item);
					if (p.ExistsFile) {
						// T1.4 实现编辑器打开文件后，在此处调用
					}
				}
				handled = true;
				Activate();
			}
			return IntPtr.Zero;
		}
	}
}
```

若 `FormHelper.ProcMsg` 的可访问性导致编译失败，阅读 `App/Common/FormHelper.cs` 中 `ProcMsg` 的声明，在 `App/Views/MainWindow.xaml.cs` 中改用等价的常量 `0x004A`（`WM_COPYDATA` 的消息编号）。

**第 6 步：修改 csproj**：把 `<StartupObject>PDFPatcher.Program</StartupObject>` 改为 `<StartupObject>PDFPatcher.App</StartupObject>`。

**第 7 步：删除 `App/Program.cs`。**

**已知陷阱：**

- 同时启用 WPF 与 WinForms 后，`Application` 在两个命名空间中同名。新文件中一律写全名：WPF 用 `System.Windows.Application`，WinForms 用 `System.Windows.Forms.Application`。
- `FilePath` 的 `ExistsFile` 与 `HasExtension` 用法参照旧 `MainForm.cs` 第 295～302 行的 `OpenFiles` 方法。

**验收步骤：**

1. 编译通过。
2. 运行程序：出现一个带 ModernWpf 样式的空窗口，左侧有一个空列表框。此时还没有任何功能页面，这是预期结果。
3. S14 当时只验证无重复窗口。转发、最小化恢复和多文档以第 1.4 节为准。

---

### T1.3 完整外壳：导航、页面承载、后台任务与日志

**新建文件：** `App/ViewModels/NavigationItem.cs`、`App/Services/ShellServices.cs`、`App/Functions/FunctionControlFactory.cs`、`App/Views/Controls/LegacyPageHost.cs`、`App/Views/Controls/LogView.xaml(.cs)`
**修改文件：** `App/Views/MainWindow.xaml(.cs)`

**第 1 步：新建 `App/ViewModels/NavigationItem.cs`：**

```csharp
namespace PDFPatcher.ViewModels
{
	/// <summary>左侧导航栏中的一个条目。</summary>
	public sealed class NavigationItem
	{
		/// <summary>显示文字。</summary>
		public string Title { get; }
		/// <summary>对应的功能。</summary>
		public Function Function { get; }
		/// <summary>Segoe Fluent Icons 字体的字形代码。</summary>
		public string IconGlyph { get; }
		/// <summary>所属分组的名称。</summary>
		public string Group { get; }

		public NavigationItem(string group, string title, Function function, string iconGlyph) {
			Group = group;
			Title = title;
			Function = function;
			IconGlyph = iconGlyph;
		}
	}
}
```

**第 2 步：新建 `App/Services/ShellServices.cs`：**

```csharp
using System;
using System.ComponentModel;
using PDFPatcher.Common;

namespace PDFPatcher.Services
{
	/// <summary>外壳从后台任务收到的事件类型。</summary>
	internal enum ShellEventKind
	{
		/// <summary>任务开始。</summary>
		Started,
		/// <summary>任务结束。</summary>
		Finished,
		/// <summary>设置当前进度值。</summary>
		Progress,
		/// <summary>当前进度增量。</summary>
		ProgressDelta,
		/// <summary>设置当前进度目标值。</summary>
		ProgressGoal,
		/// <summary>总进度增量。</summary>
		TotalDelta,
		/// <summary>设置总进度目标值。</summary>
		TotalGoal,
		/// <summary>一条日志消息。</summary>
		Message
	}

	/// <summary>外壳事件的参数。</summary>
	sealed class ShellEventArgs : EventArgs
	{
		public ShellEventKind Kind { get; }
		public int Value { get; }
		public Tracker.Category Category { get; }
		public string Message { get; }

		public ShellEventArgs(ShellEventKind kind, int value, Tracker.Category category, string message) {
			Kind = kind;
			Value = value;
			Category = category;
			Message = message;
		}
	}

	/// <summary>
	/// 后台任务运行器。把 Tracker 报告的进度和日志转换为外壳事件。
	/// 新的 WPF 页面通过它启动后台任务。
	/// </summary>
	sealed class OperationRunner
	{
		/// <summary>收到进度或日志事件时触发。在界面线程上触发。</summary>
		public event EventHandler<ShellEventArgs> Reported;

		/// <summary>是否有任务正在运行。</summary>
		public bool IsBusy => _Worker?.IsBusy == true;

		BackgroundWorker _Worker;

		/// <summary>运行一个后台操作。</summary>
		/// <param name="doWork">在工作线程上执行的方法。</param>
		public void Run(Action doWork) {
			if (IsBusy) {
				throw new InvalidOperationException("已有任务正在运行。");
			}
			var w = new BackgroundWorker {
				WorkerReportsProgress = true,
				WorkerSupportsCancellation = true
			};
			// 与旧 MainForm.Worker_DoWork 的顺序一致：先报告 0 表示任务开始
			w.DoWork += (s, e) => {
				w.ReportProgress(0);
				FileHelper.ResetOverwriteMode();
				AppContext.Abort = false;
				doWork();
			};
			// 与旧 MainForm.Worker_ProgressChanged 的约定一致：UserState 为 INC/GOAL/TINC/TGOAL 时是进度事件，
			// 否则负的 ProgressPercentage 是 Tracker.Category，表示一条日志消息
			w.ProgressChanged += (s, e) => {
				var state = e.UserState as string;
				var value = e.ProgressPercentage;
				switch (state) {
					case "INC": _Report(ShellEventKind.ProgressDelta, value); break;
					case "GOAL": _Report(ShellEventKind.ProgressGoal, value); break;
					case "TINC": _Report(ShellEventKind.TotalDelta, value); break;
					case "TGOAL": _Report(ShellEventKind.TotalGoal, value); break;
					default:
						if (value > 0) {
							_Report(ShellEventKind.Progress, value);
						}
						else if (value < 0 && state != null) {
							Reported?.Invoke(this, new ShellEventArgs(ShellEventKind.Message, 0, (Tracker.Category)value, state));
						}
						break;
				}
			};
			w.RunWorkerCompleted += (s, e) => {
				_Report(ShellEventKind.Finished, 0);
			};
			_Worker = w;
			Tracker.SetWorker(w);
			w.RunWorkerAsync();
		}

		/// <summary>请求取消当前任务。</summary>
		public void Cancel() {
			_Worker?.CancelAsync();
		}

		void _Report(ShellEventKind kind, int value) {
			Reported?.Invoke(this, new ShellEventArgs(kind, value, Tracker.Category.Message, null));
		}
	}
}
```

`ProgressChanged` 与 `RunWorkerCompleted` 事件本身就在界面线程上触发，因此 `Reported` 的订阅方可以直接操作界面。

**第 3 步：新建 `App/Functions/FunctionControlFactory.cs`。** 以下为参照旧 `MainForm.GetFunctionControl` 的初版工厂。`EditorControl` 实际位于 `PDFPatcher.Functions`。T2.2、T2.3 已移除 `Rename` 和 `ExtractPages` 分支，勿按示例重新添加。

```csharp
using System;
using PDFPatcher.Functions.Editor;

namespace PDFPatcher.Functions
{
	/// <summary>
	/// 旧 WinForms 功能页的创建工厂。过渡期由 WPF 外壳调用。
	/// 某个页面迁移到 WPF 后，从此处删除对应的分支即可。
	/// </summary>
	internal static class FunctionControlFactory
	{
		/// <summary>编辑器类页面中的文档路径变化时触发。</summary>
		public static event EventHandler<DocumentChangedEventArgs> DocumentChanged;

		/// <summary>创建指定的旧 WinForms 功能页。没有旧页面的功能返回 null。</summary>
		/// <param name="function">功能枚举值。</param>
		/// <returns>旧功能页控件；没有对应旧页面时为 null。</returns>
		public static FunctionControl Create(Function function) {
			switch (function) {
				case Function.Patcher: return new PatcherControl();
				case Function.Merger: return new MergerControl();
				case Function.BookmarkGenerator: return new AutoBookmarkControl();
				case Function.InfoExchanger: return new InfoExchangerControl();
				case Function.ExtractPages: return new ExtractPageControl();
				case Function.ExtractImages: return new ExtractImageControl();
				case Function.Ocr: return new OcrControl();
				case Function.RenderPages: return new RenderImageControl();
				case Function.Rename: return new RenameControl();
				case Function.Editor:
					var editor = new EditorControl();
					editor.DocumentChanged += DocumentChanged;
					return editor;
				case Function.Inspector:
					var inspector = new DocumentInspectorControl();
					inspector.DocumentChanged += DocumentChanged;
					return inspector;
				// FrontPage、About、Options 以及各类 *Options 对话框没有旧页面，由 WPF 外壳直接处理
				default: return null;
			}
		}
	}
}
```

**第 4 步：新建 `App/Views/Controls/LegacyPageHost.cs`：**

```csharp
using System.Windows.Forms.Integration;

namespace PDFPatcher.Views.Controls
{
	/// <summary>
	/// 在 WPF 中承载一个尚未迁移的旧 WinForms 功能页。
	/// </summary>
	sealed class LegacyPageHost : WindowsFormsHost
	{
		/// <summary>获取所承载的旧页面。</summary>
		public FunctionControl Page { get; }

		public LegacyPageHost(FunctionControl page) {
			Page = page;
			Child = page;
		}
	}
}
```

**第 5 步：替换 `App/Views/MainWindow.xaml`** 为完整版本：

```xml
<Window x:Class="PDFPatcher.Views.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:ui="http://schemas.modernwpf.com/2019"
        ui:WindowHelper.UseModernWindowStyle="True"
        Title="PDF 补丁丁" Height="720" Width="1180"
        MinHeight="480" MinWidth="820"
        WindowStartupLocation="CenterScreen"
        AllowDrop="True">
	<Grid>
		<Grid.ColumnDefinitions>
			<ColumnDefinition Width="200" />
			<ColumnDefinition Width="*" />
		</Grid.ColumnDefinitions>
		<Grid.RowDefinitions>
			<RowDefinition Height="Auto" />
			<RowDefinition Height="*" />
			<RowDefinition Height="Auto" />
			<RowDefinition Height="Auto" />
		</Grid.RowDefinitions>

		<!-- 左侧导航栏 -->
		<ListBox x:Name="_Navigation" Grid.RowSpan="4" SelectedValuePath="Function"
		         SelectionChanged="Navigation_SelectionChanged">
			<ListBox.GroupStyle>
				<GroupStyle>
					<GroupStyle.HeaderTemplate>
						<DataTemplate>
							<TextBlock Text="{Binding Name}" Margin="12,12,0,4" />
						</DataTemplate>
					</GroupStyle.HeaderTemplate>
				</GroupStyle>
			</ListBox.GroupStyle>
			<ListBox.ItemTemplate>
				<DataTemplate>
					<StackPanel Orientation="Horizontal" Margin="8,6">
						<ui:FontIcon Glyph="{Binding IconGlyph}" FontSize="16" Margin="0,0,12,0" />
						<TextBlock Text="{Binding Title}" VerticalAlignment="Center" />
					</StackPanel>
				</DataTemplate>
			</ListBox.ItemTemplate>
		</ListBox>

		<!-- 顶部：当前页面名称与通用操作 -->
		<DockPanel Grid.Column="1" Grid.Row="0" Margin="16,12,16,8">
			<StackPanel DockPanel.Dock="Right" Orientation="Horizontal">
				<Button Content="打开文件" Padding="12,4" Margin="0,0,8,0" Click="OpenFileButton_Click" />
				<Button Content="重置本页设置" Padding="12,4" Click="ResetPageButton_Click" />
			</StackPanel>
			<TextBlock x:Name="_HeaderTitle" Text="主页" VerticalAlignment="Center"
			           Style="{StaticResource SubtitleTextBlockStyle}" />
		</DockPanel>

		<!-- 内容区：WPF 页面或旧页面 -->
		<ContentControl x:Name="_ContentHost" Grid.Column="1" Grid.Row="1" Margin="16,0,16,0" />

		<!-- 底部日志面板：高度在 0 与 160 之间切换 -->
		<Border x:Name="_LogPanel" Grid.Column="1" Grid.Row="2" Height="0" Visibility="Collapsed" />

		<!-- 底部状态栏 -->
		<StatusBar Grid.Column="1" Grid.Row="3">
			<StatusBarItem>
				<TextBlock x:Name="_StatusText" Text="就绪" />
			</StatusBarItem>
			<StatusBarItem>
				<ProgressBar x:Name="_Progress" Width="160" Height="6" Minimum="0" Maximum="100" Visibility="Collapsed" />
			</StatusBarItem>
			<StatusBarItem>
				<Button x:Name="_CancelButton" Content="取消" Padding="10,2" Visibility="Collapsed" Click="CancelButton_Click" />
			</StatusBarItem>
			<StatusBarItem>
				<Button x:Name="_LogToggleButton" Content="日志" Padding="10,2" Click="LogToggleButton_Click" />
			</StatusBarItem>
		</StatusBar>
	</Grid>
</Window>
```

**已知陷阱：** XAML 中只允许使用本文档出现的资源键（`SubtitleTextBlockStyle`、`AccentButtonStyle`、`HeaderTextBlockStyle`）。若运行时窗口空白并在输出窗口看到"找不到资源"的提示，删掉对应的 `Style` 属性，改用控件默认外观，并在进度记录中注明。

**第 6 步：在 `MainWindow.xaml.cs` 中实现以下职责**（在 T1.2 的代码基础上扩充）：

1. **导航数据。** 在构造函数中建立 `List<NavigationItem>` 并赋给 `_Navigation.ItemsSource`，然后启用分组：

```csharp
var items = new List<NavigationItem> {
	new NavigationItem("文档处理", "修改 PDF 文档", Function.Patcher, "\uE8B7"),
	new NavigationItem("文档处理", "合并文件", Function.Merger, "\uE8C6"),
	new NavigationItem("文档处理", "识别图片文本", Function.Ocr, "\uE722"),
	new NavigationItem("文档处理", "自动生成书签", Function.BookmarkGenerator, "\uE734"),
	new NavigationItem("提取与转换", "提取页面", Function.ExtractPages, "\uE8C8"),
	new NavigationItem("提取与转换", "提取图片", Function.ExtractImages, "\uEB9F"),
	new NavigationItem("提取与转换", "转换页面为图片", Function.RenderPages, "\uEB9F"),
	new NavigationItem("提取与转换", "批量重命名", Function.Rename, "\uE8AC"),
	new NavigationItem("高级工具", "书签编辑器", Function.Editor, "\uE734"),
	new NavigationItem("高级工具", "导出/导入信息文件", Function.InfoExchanger, "\uE8B5"),
	new NavigationItem("高级工具", "文档结构探查器", Function.Inspector, "\uE721"),
	new NavigationItem("其他", "关于", Function.About, "\uE946"),
};
_Navigation.ItemsSource = items;
var view = (System.Windows.Data.CollectionView)System.Windows.Data.CollectionViewSource.GetDefaultView(items);
view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(NavigationItem.Group)));
```

   上面代码中的字形代码是**占位值**，取自 Segoe Fluent Icons / Segoe MDL2 Assets 字体，未经逐一核对（其中有两对条目用了相同的代码）。执行本任务时必须逐个核对：运行后若有图标显示为方框、两条目图标相同、或图标与页面含义不符，从该字体的字形表中更换一个，并把最终采用的代码填入进度记录。

2. **页面缓存与切换。** 最初用 `Dictionary<Function, object> _Pages` 缓存 `LegacyPageHost`，由 `Navigation_SelectionChanged` 更换 `_ContentHost.Content` 和 `_HeaderTitle.Text`。该设计只适合单实例工具页；编辑器隔离与活动文档状态见 F06、F12。

3. **通用按钮。** "打开文件"按钮：对当前显示的旧页面调用 `ExecuteCommand(Commands.Open)`（`Commands` 类在 `PDFPatcher` 命名空间）。"重置本页设置"按钮：若当前页面实现 `IResettableControl`，先用 `Dialogs.ConfirmYesNo("是否将当前功能恢复为默认设置？")` 询问，确认后调用其 `Reset()` 方法（参照旧 `MainForm.cs` 第 351～356 行）。

4. **启动逻辑。** 在构造函数末尾执行（这些原本在旧 `MainForm.OnLoad` 中，因旧窗体不再显示而必须搬到这里）：

```csharp
Processor.PdfHelper.ToggleReaderDebugMode(true);    // 打开容错模式
Processor.PdfHelper.ToggleUnethicalMode(true);      // 打开强制读取加密文档模式
bool firstLoad;
try {
	firstLoad = !AppContext.Load(null);
}
catch (Exception) {
	firstLoad = true;    // 配置文件损坏时使用默认配置
}
// 恢复窗口位置（参照旧 MainForm.OnLoad 中的 AppContext.WindowStatus.Position(this)）
var ws = AppContext.WindowStatus;
if (ws.Width > 0 && ws.Height > 0) {
	Width = ws.Width;
	Height = ws.Height;
	WindowState = ws.State == System.Windows.Forms.FormWindowState.Maximized
		? System.Windows.WindowState.Maximized
		: System.Windows.WindowState.Normal;
}
// 通知启动画面关闭（与旧 MainForm.OnLoad 第 272～275 行一致）
using (var closeSplashEvent = new System.Threading.EventWaitHandle(false,
	System.Threading.EventResetMode.ManualReset, "CloseSplashScreenEvent" + Constants.AppEngName)) {
	closeSplashEvent.Set();
}
```

   `AppContext.Load` 的返回值含义请以 `App/AppContext.cs` 中的实现为准。检查更新功能在 T5.7 中实现，本任务不做。

5. **关闭逻辑。** 已接入窗口位置与 `AppContext.Save`，实际保存依赖隐藏窗体。原步骤缺少任务与未保存文档检查，按 F08 补齐。

6. **日志面板。** 新建 `App/Views/Controls/LogView.xaml(.cs)`：一个 `ListBox`，每行显示"时间 + 消息"，按消息类别使用不同前景色：`Error` 用红色，`Alert` 用绿色，`InputFile` 与 `OutputFile` 用蓝色，其余默认色。提供三个方法：`Clear()`、`Append(Tracker.Category category, string message)`、`Complete()`（参照旧 `Functions/ReportControl.cs` 的行为）。把 `LogView` 放入 XAML 中的 `_LogPanel`；`_LogToggleButton` 点击时在"`_LogPanel.Height = 160` 且 `Visibility = Visible`"与"`Height = 0` 且 `Visibility = Collapsed`"之间切换。

7. **取消按钮。** 当前 `CancelButton_Click` 设置 `AppContext.Abort`，再向正在运行的 `_Runner` 或旧主窗体任务请求取消。任务结束的状态判定须按 F14 完善。

**验收步骤：**

1. 编译通过。
2. 执行 S01、S02：每个导航项都能显示旧页面。
3. 执行 S03～S07、S11：在旧页面中执行任务时，进度条与日志面板有显示，"取消"按钮可用。
4. 执行 S12：重启后窗口位置保留。

**已知陷阱：**

- `WindowsFormsHost` 有"空域"限制：WPF 元素不能覆盖在它上面。WPF 的 `ToolTip`、右键菜单在旧页面区域内不起作用。这是过渡期的正常现象，不要尝试绕过。
- 旧 `MainForm` 的 `BackgroundWorker` 会被重建，保留 `WorkerCreated` 接入方式，仅在构造时订阅一次会丢失后续任务事件。
- 只设置隐藏的 `AppContext.MainForm.Enabled=false` 无法阻止可见菜单和控件重复启动任务，见 F10。
- 旧主菜单中才有的命令（例如"文件 → 保存书签文件"、"文档属性"、"导出配置"）在过渡期无法使用，这是已知限制。受影响的只有旧页面，页面迁移到 WPF 后由新页面提供对应按钮。在进度记录中注明即可。

---

### T1.4 桥接旧页面对外壳的调用

旧页面通过 `AppContext.MainForm.SelectFunctionList(...)` 和 `OpenFileWithEditor(...)` 请求切换页面或打开文件。由于 `MainForm` 不再显示，这两个方法需要转交给 WPF 外壳。

**修改文件：** `App/MainForm.cs`、`App/Views/MainWindow.xaml.cs`

**操作：**

1. 新建 `App/Services/ShellBridge.cs`：

```csharp
using PDFPatcher.Common;

namespace PDFPatcher.Services
{
	/// <summary>
	/// WPF 外壳向旧页面提供的桥接服务。
	/// </summary>
	internal interface IShellBridge
	{
		/// <summary>切换到指定功能页。</summary>
		/// <param name="function">目标功能。</param>
		void NavigateTo(Function function);
		/// <summary>在书签编辑器中打开 PDF 文件。</summary>
		/// <param name="path">文件路径。</param>
		void OpenFileInEditor(FilePath path);
		/// <summary>设置状态栏文字。</summary>
		/// <param name="text">文字内容。</param>
		void SetStatusText(string text);
	}
}
```

2. 在 `MainForm.cs` 中增加一个字段与一个内部属性：

```csharp
		/// <summary>WPF 外壳的桥接服务。为 null 时表示正在以旧界面运行。</summary>
		internal IShellBridge ShellBridge { get; set; }
```

3. 修改 `MainForm.cs` 中三个成员，在方法开头加入"桥接"分支（保留原有逻辑作为后备）：

| 成员（行号供参考） | 在方法开头加入的代码 |
|---|---|
| `SelectFunctionList(Function func)`（约第 476 行） | `if (ShellBridge != null && func != Function.PatcherOptions && func != Function.MergerOptions && func != Function.InfoFileOptions && func != Function.Options) { ShellBridge.NavigateTo(func); return null; }` |
| `OpenFileWithEditor(FilePath path)`（约第 449 行） | `if (ShellBridge != null) { ShellBridge.OpenFileInEditor(path.ToFullPath()); return; }` |
| `StatusText` 属性的 setter（约第 44 行） | `if (ShellBridge != null) { ShellBridge.SetStatusText(value); return; }` |

   `*Options` 与 `Options` 这几个值在旧代码中会弹出设置对话框，不涉及页面切换，因此保持原有行为。

4. 让 `MainWindow` 实现 `IShellBridge`：
   - `NavigateTo`：把 `_Navigation.SelectedValue` 设为指定的 `Function`（`ListBox` 的 `SelectedValuePath` 已设为 `Function`）。
   - `OpenFileInEditor`：先 `NavigateTo(Function.Editor)`，然后对编辑器页面调用 `ExecuteCommand(Commands.OpenFile, path)`（参照旧 `MainForm.cs` 第 459～465 行）。
   - `SetStatusText`：设置 `_StatusText.Text`。
   - 在 `MainWindow` 构造函数中，创建 `_LegacyMainForm` 之后加入 `AppContext.MainForm.ShellBridge = this;`。
   - 把 T1.2 中 `WndProc` 内的 `// T1.4 实现编辑器打开文件后，在此处调用` 这行注释替换为 `OpenFileInEditor(p.ToFullPath());`。

**验收步骤：**

1. 编译通过。
2. 当时仅覆盖部分冒烟场景。后续复核见第 1.4 节，窗口级拖放提前到 F11，完整补验在 F16。

</details>

---

## 5. 阶段 2：迁移普通功能页

> **T2.1 公共控件和 T2.2～T2.10 九个页面均已接入。** T2.6 仅通过开发验收。下列流程用于追溯和回归；批处理阶段复核 `71c160e`。页面在 `App/Views/Pages/`，状态在 `App/ViewModels/`，共用的 `PdfListPage` 由重命名、修改 PDF 和信息交换页面复用。

### 5.1 页面迁移的统一流程

每个页面的迁移都由以下 6 步组成，**不得省略任何一步**：

1. **阅读。** 完整阅读该页面的 `.cs`、`.Designer.cs`、相关选项框及使用的命令。列出控件、`AppContext` 读写字段、全部后台分支、预检和失败路径；核对旧主菜单独有的入口。
2. **设计。** 用 XAML 重写布局，保留中文文案、默认值、选中顺序、快捷操作、拖放、历史与重置行为。保留已实施的专项修复，避免重新引入旧界面的错误。
3. **接入。** 在 `App/ViewModels/` 管理页面状态。界面线程读取选项和文件列表，为后台准备独立参数。通过 `OperationRunner` 和对应批处理服务校验完整批次，调用下表的实际处理入口，保留正常模式、参数、顺序和输出语义。复用 F01、F08、F10、F14 的检查和任务状态，提示框走 `Dialogs`。后台不得直接读写 UI 控件或把临时输出路径写回用户设置。
4. **切换。** 在 `MainWindow` 接入对应 `Function`，从 `FunctionControlFactory.Create` 移除该分支，旧文件保留。复验通用打开、重置、选中/离开、状态栏和文档路径传递；页面内拖放不应同时触发主窗口打开。
5. **验证。** 运行下表相应用例，另测适用的多文件、覆盖、取消、失败、任务中关窗、最近文件和配置往返。普通结果与 `05a05fa` 对照；复制/移动用哈希核对，重新生成的 PDF 对比可读性、页数、逐页内容、书签、元数据与表单，图片核对数量、尺寸及方向。危险场景必须符合第 2 节。
6. **提交。** 按 0.3 节单独提交并登记。记录迁移后仍依赖的旧窗体、选项和命令，供 T4.5 核查。

ViewModel 使用普通 C# 类，需要通知绑定值变化时实现 `INotifyPropertyChanged`。焦点、拖放和选区等界面事件可在 XAML 对应的 `.xaml.cs` 中处理。不要添加 MVVM 工具包。

### 5.2 迁移顺序与任务编号

#### T2.1 公共控件：文件选择框（已接入）

旧控件 `App/Functions/SourceFileControl.cs` 与 `App/Functions/TargetFileControl.cs` 提供文件浏览、最近文件和文件名替代符等功能。

**现有实现：** `App/Views/Controls/FilePickerBox.xaml(.cs)`

要求：

- 一行布局：可编辑的 `ComboBox`（`IsEditable="True"`，展开时加载历史记录）、“浏览…”按钮和“替代符”下拉按钮（仅 `IsTarget` 为 `true` 时显示）。
- 公开依赖属性：`Text`（`string`）、`IsTarget`（`bool`）、`FileFilter`（`string`）。
- “浏览…”按钮：`IsTarget` 为 `false` 时显示 `Microsoft.Win32.OpenFileDialog`，为 `true` 时显示 `Microsoft.Win32.SaveFileDialog`。`FileFilter` 默认为 `Constants.FileExtensions.PdfFilter`；各页对照旧对话框的实际 `Filter`，包括运行时赋值。保存框未开启覆盖提示，执行前按第 2.3 节检查。
- “替代符”使用 `App/Constants.cs` 的 `FileNameMacros`：`<源文件名>`、`<源目录名>`、`<源目录路径>`、`<标题>`、`<作者>`、`<主题>`、`<关键字>`、`<页数>`。插入光标处或替换选区，保持处理核心识别的尖括号格式。
- 多选时从 `Files` 获取真实路径列表；`Text` 可能只是多选提示。`Multiselect`、`BrowseSelectedFiles`、`SuggestFileName` 按页面用途接入。手改文字后旧选择须失效。
- 源文件、目标文件历史分别使用 `AppContext.Recent.SourcePdfFiles`、`TargetPdfFiles`，通过 `RecentItems.AddHistoryItem` 去重，最多 16 项。目录、图片、信息文件按各自旧配置接入，不向 PDF 历史写入多选提示、模板展开中间值或临时路径。

**验收：** T2.2 迁移的页面中能弹出文件对话框、能选择最近文件；T2.3 迁移的页面中目标文件框能插入替代符。

#### T2.2 ～ T2.10 功能页

| 任务 | WPF 页面（导航序号从 0 开始） | 旧文件（相对 `App/Functions/`） | 主要状态（`AppContext`） | 当前处理入口 | 重点验收 |
|---|---|---|---|---|---|
| T2.2 | 7 批量重命名 `RenamePage` | `RenameControl.cs`、`RenamePreviewForm.cs` | `Recent`、`Encodings`、`TargetFile` | `Worker.GetExpandedFileName`、`RenameFileWriter`，不调用 `RenameFiles` | S02、F02；复制/移动、预览、排序 |
| T2.3 | 4 提取页面 `ExtractPagesPage` | `ExtractPageControl.cs` | `ExtractPage`、`Exporter` | `ExtractPageBatch` → `PdfPageExtractor.ExtractPages` | S03、F03、F13；三种拆分、排除、表单 |
| T2.4 | 6 转换页面为图片 `RenderImagePage` | `RenderImageControl.cs` | `ImageRenderer` | `RenderImageBatch` → `Worker.RenderPages`、`RenderPagesToPdf` | S07、F04、F15；逐页图片与合并图片 PDF |
| T2.5 | 5 提取图片 `ExtractImagePage` | `ExtractImageControl.cs` | `ImageExtracter` | `ExtractImageBatch` → `Worker.ExtractImages` | S06、F15；多文件子目录、路径恢复 |
| T2.6 | 2 识别图片文本 `OcrPage` | `OcrControl.cs` | `Ocr`、`BookmarkFile`、`TargetFile` | `Worker.Ocr`、`Worker.ImportOcr` 批处理重载 | 明确选择引擎、识别导出、无引擎写回、取消 |
| T2.7 | 0 修改 PDF 文档 `PatcherPage` | `PatcherControl.cs`、`PatcherOptionsControl.cs`、`PatcherOptionForm.cs` | `Importer`、`Patcher` | `PatchDocumentBatch` → `Worker.PatchDocument` | S05、F09、F10；多文件、设置及原位保存保护 |
| T2.8 | 3 自动生成书签 `AutoBookmarkPage` | `AutoBookmarkControl.cs`、`AutoBookmark/` | `AutoBookmarker`、`BookmarkFile` | `AutoBookmarkBatch` → `Worker.CreateBookmark` | 字号、条件、层级、首行标题、XML 和简易文本书签 |
| T2.9 | 9 导出/导入信息文件 `InfoExchangePage` | `InfoExchangerControl.cs`、`InfoFileOptionControl.cs` | `Exporter`、`Importer`、`Patcher` | `InfoExportBatch` → `Worker.ExportInfo`，导入走 `PatchDocumentBatch` | F10；单/多文件、编码、改标题后导入、末页及附属文件回退 |
| T2.10 | 1 合并文件 `MergerPage` | `MergerControl.cs`、`MergerOptionForm.cs` | `Merger`、`Importer` | `MergeDocumentBatch` → `Worker.MergeDocuments` | S04、F05、F10；层级、分组、书签组合与 JPEG 裁剪 |

**T2.4～T2.5：** 先读 F04、F15 修复后的入口。T2.4 复用 `RenderImageBatch` 的路径检查、临时输出、PDF 文档和写入器管理及日志筛选，合并时多份输入依次写入同一文档。验收页码范围、文件名格式、分辨率、宽度/缩放、旋转、色彩、图片格式、注释及重置。T2.5 核对注释图片、合并图片等选项。两个页面不得共用输出路径字段。

**T2.6：** `Ocr` 与 `ImportOcr` 分开验收；TXT 只读，合格 XML 可在无引擎环境独立写回。RapidOCR 首版限清晰横排简中、英文及混排，检测长边 1280，单边 10000 像素、总计 2000 万像素上限。保持显式会话选择、可见性检查、预览及写回复读；不能可靠定位时按[接入方案第 6 节](RapidOCR%20正式接入实施方案.md)拒绝写回。性能研究后置，不降低保护或静默拆批。

**T2.7～T2.9：** `PatcherOptionForm` 随 T2.7 迁移，可用折叠选项区或对话框。T2.8 输出须可再次读取。T2.9 对照 `InfoExchangerControl.cs:156–235`，实际导入使用 `PatchDocument`；`ConvertBookmark` 不能代替导入。以 A 导出、改标题、导入后复读为最低验收。

**T2.10：** 用 WPF `DataGrid` 或分层视图保留 ObjectListView 的多选、目录层级、拖入、排序、页数与大小，核对合并顺序、书签及页码标签。`App/Common/FileListHelper.cs` 只复用与界面无关的方法，避免引入 WinForms 依赖。

---

## 6. 阶段 3：迁移书签编辑器与文档结构探查器

> T3.1～T3.3 已完整验收，T3.4 主窗口已使用 WPF `EditorPage`。保留 `Controller`、`EditModel` 的文档语义、命令标识和 `IPdfInfoXmlProcessor` 处理逻辑。每项单独编译、验证和提交。T3.1～T3.3 的独立控件和旧宿主结果仅对应当时阶段，后续回归须实际操作新页面。

**编辑器回归要点：** 按[命令清单](T3.1-编辑器命令清单.md)核对 24 组命令。逐文档保留选择、撤销和保存点；TXT 仅导出，完整 XML 或 PDF 保存成功才更新保存点。保留显式清空页码标签与旧空节点的区别。用裁切、四方向旋转样本复读书签定位。RapidOCR 按文档显式选择，切换、缩放、关闭时丢弃过期结果并等待回收。全屏命令的验证边界见 T5.6。

<details>
<summary>展开 T3.1～T3.4 原始实施要求和独立验收场景（已接入，供回归对照）</summary>

### T3.1 分离编辑器视图接口与旧控件

1. 先梳理 `App/Functions/Editor/` 的 `IEditView.cs`、`EditorControl.cs`、`Controller.cs`、`EditModel.cs`、`EditorCommands.InitCommands()` 和 `Commands/` 下 24 个 `.cs` 文件。按命令记录入口、选中对象、读写状态、弹窗与回调。单个文件可注册多个命令。
2. 提取与界面框架无关的操作接口，先让现有控件通过适配器实现。下表为职责划分建议；允许新旧接口并存，逐步替换调用方。每次迁移同步调整相关命令，避免让旧控件直接依赖尚未实现的 WPF 类型。

| 现有依赖 | 接口应表达的行为 |
|---|---|
| `UndoButton.Enabled`、`ViewerToolbar`、`BookmarkToolbar`、`MainPanel.Panel1Collapsed` | 能否撤销、命令可用状态、书签栏显示与隐藏。布局与控件留在视图内 |
| `BookmarkEditorView`、`ViewerControl` | 聚焦项、多选、编辑、刷新节点，当前页、缩放、坐标换算、渲染及文档关闭与重开 |
| `AutoBookmarkForm`、其他弹窗、剪贴板、`AppContext.MainForm` | 窗口和服务操作；T4 之前仍需旧对话框时，明确所有者、线程和释放顺序 |
| `DocumentPath`、`AffectsDescendantBookmarks`、修改状态与事件 | 每份文档独立持有，沿用 F06～F08 的身份、保存和退出规则 |

**验收：** 主程序内复测旧托管编辑器 S08、S09、F06～F08、F12。对照命令表，验证切换文档后选中、撤销、应用选项和保存仍作用于正确对象。列出留给 T3.2～T4.4 的界面依赖。

### T3.2 新建 WPF 阅读器

**新建：** `App/Views/Editor/ViewerControl.xaml(.cs)`，命名空间 `PDFPatcher.Views.Editor`

**必须实现的行为**（对照 `App/Functions/Editor/ViewerControl.cs`、`ViewerStructures.cs` 和 `Commands/ViewerCommand.cs`）：

- 显示当前页的位图；鼠标滚轮缩放；拖动平移；快捷键翻页；显示当前页码与缩放比例；鼠标点击页面时向 `Controller` 报告页面坐标（书签定位依赖它）。
- 复用 `App/Functions/Editor/Parts/PageLayoutProvider.cs` 的纵向、从左到右、从右到左排版。保留选区、复制、页面图像保存、整页滚动、批注、反色、灰度、护眼色、文字边界及相关 OCR 入口。注意 PDF 坐标、设备像素与 WPF 逻辑单位的转换。
- 按文档管理缓存、加载和渲染。保持旧渲染的同步和释放约束；快速翻页、缩放、切换或关闭时丢弃过期结果，约束 x86 内存占用。

**位图转换。** 现有 `RenderPage` 通过 `App/Processor/Mupdf/MuPDFExtensions.cs` 的 `RenderBitmapPage` 取得 `System.Drawing.Bitmap`。下例只释放临时 HBITMAP；原位图由其所有者释放，缓存中的位图不得提前释放。工作线程创建的 `BitmapSource` 在交给界面前须冻结。

```csharp
/// <summary>把 GDI+ 位图转换为 WPF 位图。调用后，原 GDI+ 位图仍由调用方负责释放。</summary>
static System.Windows.Media.Imaging.BitmapSource ToBitmapSource(System.Drawing.Bitmap bitmap) {
	var hBitmap = bitmap.GetHbitmap();
	try {
		var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
			hBitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty,
			System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
		source.Freeze();
		return source;
	}
	finally {
		_DeleteObject(hBitmap);
	}
}

[System.Runtime.InteropServices.DllImport("gdi32.dll", EntryPoint = "DeleteObject", ExactSpelling = true)]
static extern bool _DeleteObject(IntPtr hObject);
```

**验收：** 单独用 WPF 测试窗口加载 A、B，核对 S08 的阅读器操作、三个方向、150% 缩放清晰度及书签坐标。重复打开、翻页、缩放、关闭，记录内存和 GDI 对象是否持续增长。主程序复跑 S08；主程序中的旧控件通过不能代替新控件测试。

### T3.3 新建 WPF 书签树

**新建：** `App/Views/Editor/BookmarkEditorView.xaml(.cs)`

WPF 没有内置的"树形表格"控件。按以下方案实现，**不要引入第三方库**：

- 外层是 `TreeView`，`ItemsSource` 绑定书签根节点集合；`ItemContainerStyle` 中把 `HorizontalContentAlignment` 设为 `Stretch`，并在 `ItemsPanel` 中启用虚拟化（`VirtualizingStackPanel`，`VirtualizationMode="Recycling"`）。
- 节点用 `HierarchicalDataTemplate`，内部是一个 `Grid`，三列：标题（宽度 `*`）、页码（60）、缩放（50）。
- 表头和行共用页码、缩放列宽；标题列吸收剩余宽度与层级缩进。验证长标题、深层节点和滚动条出现时的对齐。
- 双击标题行内编辑：显示 `TextBox`，逻辑参照旧 `App/Functions/Editor/Parts/BookmarkTitleEditHandler.cs`。
- 右键菜单、工具栏和键盘沿用 `App/Commands.cs` 与 `EditorCommands.cs` 的命令标识。保留插入、删除、拖动层级、批量样式与页码、动作编辑、复制粘贴、搜索替换、快速选择和是否影响子书签。
- WPF `TreeView` 默认单选，需单独维护多选、焦点、范围选择及虚拟化后节点状态。沿用 `Controller.Undo` 和 `App/Processor/InfoXmlProcessors/UndoAction.cs` 的撤销与修改标记；当前 `UndoManager` 未提供重做接口。

**验收：** 单独用 WPF 测试窗口核对刷新的树节点、编辑提交与取消、撤销、选择和上述批量操作。至少用 500 个书签反复滚动、展开、折叠，核对虚拟化后选择和样式。主程序回归 S08、S09；新树与阅读器联动在 T3.4 验收。

### T3.4 迁移编辑器主页面

**新建：** `App/Views/Editor/EditorPage.xaml(.cs)`

- 在 F06 建立的文档管理逻辑中逐文档创建 `EditorPage`，接入 T3.1 接口及 `App/Functions/IDocumentEditor.cs`。保留多文档切换、独立关闭、未保存提示和状态通知。移除 `FunctionControlFactory.Create` 的 `Editor` 分支，禁止恢复按 `Function.Editor` 共用一份状态的做法。
- 参照 `App/Functions/Editor/EditorControl.Designer.cs`，工具栏下用 `Grid`、`GridSplitter` 分隔左侧书签、右侧阅读器。迁移 `Parts/` 下的书签跟随、当前页码、鼠标位置及标题编辑逻辑。切换文档时同步菜单、状态栏和浮动面板。
- 对照 T3.1 命令表，区分保存书签 XML、简易文本、另存 PDF 和覆盖原件。保留导入书签、文档属性、动作编辑、插入页码标签等入口。未到 T4 的弹窗继续经适配器使用，记录待替换项。

**验收：** 在实际主窗口复跑 S08、S09、S11～S14、F06～F08、F12，核对跨页联动、另存后重开、切换文档时的撤销隔离及关闭期间的回调。逐项记录命令表验证结果。

</details>

<a id="inspector-scope"></a>

### T3.5 迁移文档结构探查器

**方案 B（已接入）：** 迁移旧版有效功能，新增按树选择导出结构 XML。见[范围决定](#inspector-decision)和[开发验收](#inspector-result)。

**范围边界：** 不保留无输出的 ToUnicode 映射表菜单；ToUnicode 流仍可按普通流查看、导出。语义解析和映射表导出留待独立评估，不增加本轮任务。本次不做结构 XML 导入或回写、字体修复、对象撤销系统，也不新增第三方依赖或持久化设置。只调用已有处理接口；若需改 `Model/`、`Options/` 或触及 R05，先停下并按第 1.2、2.1 节单独评审。本次 B 与 RapidOCR 的 B 授权相互独立。

#### 页面、命令与文档生命周期

旧入口在 T4.6 清理前的 `c08ca6c`：用 `git show c08ca6c:App/Functions/DocumentInspector/DocumentInspectorControl.cs` 查看主控件，同目录含 Designer、`AddPdfObjectForm`、`TextViewerForm`、`ImageViewerForm`；另见 `git show c08ca6c:App/Functions/PdfContentBox.cs`。现入口见 [InspectorPage](App/Views/Inspector/InspectorPage.xaml.cs) 和配套 WPF 对话框。

| 部分 | 行为与约束 |
|---|---|
| 打开和浏览 | 保留打开、最近文件、拖入、复制、保存及相应快捷键。用 `TreeView` + `HierarchicalDataTemplate` 按需展开 [PdfPathDocument](App/Model/PdfPathDocument.cs) 的 Trailer、页面组和隐藏对象根。保留展开、收拢、多选、全选、取消、反选、焦点、对象路径、类型和说明。区分选中集合与焦点项。 |
| 属性编辑 | 右侧 `DataGrid` 显示名称、值、说明。按 [DocumentObject](App/Model/DocumentObject.cs) 的 `UpdateDocumentObject` 限制字符串、名称、数值、布尔值编辑；按原入口插入列表、字典、布尔、字符串、数值、名称，区分直接对象与间接引用。按 `PdfStructInfo` 和原类型限制删除，保护必需项。核对 `RemoveChildByName` 后数组索引和共享引用刷新。仅实际写入成功才标记修改；同值、取消、非法输入不得留下虚假值。 |
| 流与图像 | 复用 `PdfContentTextBuilder` 格式化、分段着色，大内容按可见区域处理。保留文本只读查看、936 / 1252 / UTF-8 / 十六进制、适用内容流的重新排版，以及图片原图比例、适合窗口、缩放与保存。保留原始、解码各自的二进制与十六进制导出；图像分支按旧 `DecodeStreamBytes` 的压缩缓冲区核对，不把显示位图当作流字节。 |
| 外壳接入 | 导航 10 改用新页，移除 `FunctionControlFactory.Create` 的 `Inspector` 分支。同步检查 `MainWindow.xaml.cs` 的 `ActivatePage`、打开按钮、命令路由、选中与离开通知、`DocumentChanged`、`OtherDocumentPaths`，以及 `MainWindow.Closing.cs` 的互斥、等待、逐份确认和释放。隐藏探查器也须参与，不能再只枚举 `LegacyPageHost`。 |
| 保存与关闭 | 接入 `IDocumentEditor`、`Dialogs`、`DocumentChanges`、`DocumentSave`。先完成或取消单元格编辑，换文档、关窗前按 F07、F08 处理。只有 PDF 保存允许单独确认原位替换。源句柄释放后提交失败，保留已校验副本及重试能力，核对 `TakeTemporary()` 和恢复路径；不可重载时告知恢复文件位置。 |

#### 结构 XML 输出约定

1. **确定选择。** 仅处理明确选中的 Trailer、Page、Pages。只选 Trailer 时不附加页面；只选页面时不自动附加 Trailer。单页节点 `ExpandPageNodes` 存 `p - 1`，传给 iTextSharp 前转为从 1 开始的页码；页面组范围本来就从 1 开始，不再加一。未分组的总 Pages 节点代表全部页。重叠去重，按文档页序输出。空选、无效范围及含不支持节点的混合选择应明确提示，禁止回退到全书。
2. **确认来源。** 探查器持有 MuPDF 文档，导出器使用 `PdfReader`。先提交当前编辑；有修改时提示先由用户保存 PDF，不自动覆盖原件。保存取消、失败、重载未完成或无法确认文档版本与选择一致时不导出。另存后以实际成功重载的路径、总页数和重新核对的选择为准，禁止沿用失效节点。导出本身不改变 PDF、修改标记或保存点。
3. **生成单个 UTF-8 XML。** 沿用 `Constants.PdfInfo`（`PDF信息`）、`xmlns:pdf="pdf:ContentXml"` 及 `DocInfoExporter.WriteDocumentInfoAttributes` 的文档属性，根的“页数”为全书页数。按选择在根下调用 [PdfContentExport](App/Processor/PdfContentExport.cs) 的 `ExportTrailer`（含文档编录）及 `ExportPage`（页面、页码、资源编号、页面字典和命令）。独立设置 `ExtractPageDictionary`、`ExportContentOperators` 和 UTF-8；`GetWriterSettings()` 默认取全局编码且关闭字符检查，不可直接照搬。不得改变 T2.9 配置、生成附属图片或数据流文件。提示 XML 可能包含路径、隐藏内容和关联资源，仅供结构分析。
4. **保护输出。** XML、图片、二进制和十六进制文件均走最终路径预检，保护源、恢复副本及所有打开和待加载文档。已有普通目标单独确认，拒绝即停止。同卷独占暂存，关闭写入后按格式复读，提交前复核目标和授权，新建用 `File.Move`、覆盖用 `File.Replace`。取消或失败保留原件和已有目标，仅清理本次临时文件；提交成功后才报告成功。

#### 专项验收与回归判据

| 场景 | 样本与判据 |
|---|---|
| S10、导航与隔离 | A 的 3 个根节点、状态栏路径和打开过滤器正确。导航自动传递只向空探查器传入实际存在的单份 PDF，不替换已有输入。主动打开或拖入只处理一次，换文件前确认修改。切走、重入、打开失败、加载中关闭与转发均不串档。 |
| 对象与保存 | 对可丢弃样本增删改，覆盖字典、数组、页面直属属性和两个位置引用同一对象；检查必需项、同值及非法输入。另存重开，独立复读对象值、引用关系、数组顺序和页数，原件摘要不变。行内显示变化不能替代底层对象验证。 |
| 文档与导出保护 | 拒绝覆盖、已有目标锁定、原位同意与拒绝、替换失败后另存重试、隐藏文档和待加载路径冲突；换文件与关窗分别测保存、放弃、取消，等待清理后退出。逐项核对摘要、状态、恢复副本、临时文件和成功日志。 |
| 流与图片 | 用原始与解码字节不同的流、图片及 Form 验证；四种流导出逐字节比对，十六进制须还原后比较。保存图片复读尺寸及内容。参照旧阈值 512×1024 字符、10000 行，分别测阈值内外滚动、着色、切换和关闭，记录响应、内存及句柄变化。 |
| XML 选择与内容 | A 分别单选第 1、12 页，多选第 1、5、12 页，单选 Trailer，Trailer 与页面混选。301 页为单一 Pages 根，302 页按 100 页分组，选末组及第 302 页应只出现 301、302 各一次。用含中文、特殊字符、已知字典项和绘制指令的样本，复读根、命名空间、总页数、实际页序、对象和命令，不输出未选的页面节点。 |
| XML 一致性与失败 | 修改后取消保存、保存失败均不写 XML；另存重载后导出须含新值。T2.9 设非 UTF-8 和附属文件选项，确认探查器仍只输出 UTF-8 XML，原选项不变。无效选择、复读失败、取消、路径冲突均不得产生虚假成功。 |

**前置验证：** 页面直属属性未写入、数组删除后再次编辑错位均已复现。[模型层限定提案](#inspector-model)已批准，修复后用同一样本复验。

按第 0.3 节独立构建并复跑 S01、S02、S10 和上述专项。`NavigationTests`、`SaveDocumentTests`、`CloseTests` 已适配新页面；`RecentExitTests` 的 `inspect` 分支通过 UI Automation 核对 WPF 树根节点和独立进程正常退出。连同 `InspectorTests` 和 `UndoBranchTests` 的隐藏退出场景复测。相关回归包括 F01、F06～F12、F14、T2.9 与编辑器保存、关闭。

---

<a id="dialogs"></a>

## 7. 阶段 4：迁移对话框与收尾清理

**进入条件：** T3.5 按方案 B 开发验收通过并登记。T4.1～T4.4 逐项替换或复验入口，T4.5 只评审和记录，T4.6 获准后才移除旧文件和依赖。不得将已随页面迁移的窗口重复实现，也不得用“入口已接入”代替返回值与副作用验收。

### 7.1 对话框迁移清单

按调用点核对窗口、控件和菜单的去向。先检查对应功能是否已随页面完成迁移；已迁移的只补验收。应用自有弹窗采用 WPF `Window`，保留标题、文案、默认值、确定/取消、键盘、窗口所有者和结果语义；简单输入框可以复用。下表省略 `.cs` 后缀。

| 任务 | 类别 | 旧文件（相对 `App/Functions/`） | 说明 |
|---|---|---|---|
| T4.1 | 密码输入与通用提示 | `PasswordEntryForm` | 见 7.2，两种 PDF 读取路径都要测 |
| T4.2 | 输入、搜索及条件 | `Editor/ZoomRateEntryForm`、`Editor/NewCoordinateEntryForm`、`Editor/ShiftPageNumberEntryForm`、`Editor/CustomPatternForm`、`Editor/SearchBookmarkForm`、`AutoBookmark/EditAdjustmentForm`、`AutoBookmark/FontFilterForm`、`DocumentOption/FontCharSubstitutionForm` | 测边界、取消、搜索替换及撤销。离开文档时搜索窗口不能继续修改其他文档 |
| T4.3 | 编辑器浮动面板 | `Editor/AutoBookmarkForm`、`Editor/InsertBookmarkForm`、`Editor/InsertPageLabelForm`、`Editor/PagePropertyForm` | 参照 `DraggableForm`，保留拖动、定位和焦点行为。验证文档切换、关闭；跨屏 DPI 可选 |
| T4.4 | 设置、文档与更新 | `AppOptionForm`、`Editor/ReaderOptionForm`、`Editor/DocumentInfoForm`、`Editor/ActionEditorForm`、`Editor/SavePdfForm`、`DocumentOption/DocumentFontListForm`、`UpdateForm` | `BookmarkEditorView.ShowBookmarkProperties` 实际调用动作编辑框，须保留撤销。设置确认后刷新，取消不写回。保存框复跑 F07、F08；更新提示在 T5.7 接入 |
| T4.4 | 已随页面处理或需补齐 | `RenamePreviewForm`（T2.2）、`PatcherOptionForm`（T2.7）、`InfoFileOptionControl`（T2.9）、`MergerOptionForm`、`SourceImageOptionForm`、`SourcePdfOptionForm`（T2.10）、`DocumentInspector/` 的 `AddPdfObjectForm`、`TextViewerForm`、`ImageViewerForm`（T3.5） | 逐个核对实际入口和返回值。`InfoFileOptionControl` 继承 `Form`。T2.2 已有 `Views/Dialogs/RenamePreviewDialog`，不重复创建 |

- `BookmarkControl`、`SourceFileControl`、`TargetFileControl`、`PatcherOptionsControl`、`ViewerPreferenceEditor`、`ReportControl`、`DocumentOption/` 各编辑器和 `AutoBookmark/` 条件编辑器随使用它们的页面或窗口迁移。检查 `Designer.cs` 内的事件绑定、默认值和控件嵌套关系。
- 原计划不单独移植 `CustomizeToolbarForm`。旧版实际支持显示工具栏、调整顺序、可见性和文字。T4.4 对照 `Toolkit.cs` 和 `ToolbarOptions`，列出新界面的等效入口，保留旧配置。若拟取消任何能力，须先确认范围并记录，不能随清理静默删除。
- T4.2～T4.4 各按任务独立验收、提交。以 `Views/Editor/EditorPage.Dialogs.cs`、`EditorPage.xaml.cs`、`BookmarkEditorView.xaml.cs` 和各业务页的实际调用点为起点。每个窗口记录旧入口、新入口、所有者、输入、确定后变化、取消及关闭后状态、复开和异常结果；无等效入口时列出缺口，不得只按类名判断完成。

**当前已有替代及复核重点（产品 `5f64e9e`）：**

| 所属任务 | 已有入口或依赖 | 通过条件 |
|---|---|---|
| T4.2 | `AutoBookmarkPage` 已使用 `BookmarkRuleDialog`、`BookmarkFontsDialog`；`PatcherOptionsDialog` 以表格编辑替换字符。编辑器缩放、坐标、页码、搜索和自定义模式仍按调用链检查 | 核对旧条件、范围、空值与边界；搜索替换可撤销，切换 A/B 不串文档，取消不污染设置。回归 `AutoBookmarkPageTests`、`PatcherPageTests`、`EditorPageTests`、`NavigationTests`。 |
| T4.3 | `EditorPage.Dialogs.cs` 持有自动书签、插入书签、页码标签及页面属性窗口；核对嵌套窗口和 `DraggableForm` 行为 | 真实拖动、定位、键盘和焦点返回、切换或关闭文档、插入与撤销、标签增改删及重开。回归 `EditorPageTests`、`UndoBranchTests`、`CloseTests`。 |
| T4.4 | `RenamePreviewDialog`、`PatcherOptionsDialog`、`DocumentFontsDialog`、`InfoOptionsDialog`、`MergerOptionsPanel`、`MergeSourceDialog` 已接入；另查 T3.5 配套窗。`BookmarkEditorView` 仍调用 `ActionEditorForm.Edit` | 核对确认、取消、重置、重开、设置应用与撤销。验证文件和目录选择、颜色、历史、替代符、保存路径及工具栏配置往返。复跑对应页面、`ConfigurationTests`、`SaveDocumentTests`、`CloseTests`；把仍需迁出的依赖交给 T4.5。 |

T5.2 的双系统等必测项若缺实测条件，须在相应任务登记受阻并单独评审，不能借用 V01～V06 或自动移到发行环节。

### 7.2 T4.1 密码框与对话框服务

**操作：**

1. 新建 `App/Views/Dialogs/PasswordEntryDialog.xaml(.cs)`，功能与旧 `App/Functions/PasswordEntryForm.cs` 一致：显示文件名、密码输入框、“确定”与“取消”按钮；提供只读属性 `Password`，不要将密码写入历史、配置或日志。
2. 在 `App/Common/Dialogs.cs` 的 `IDialogService` 中新增以下方法，给 `Dialogs` 增加转发入口，`WinFormsDialogService` 在清理前仍须实现接口，可沿用旧框：

   ```csharp
   /// <summary>询问用户输入打开 PDF 文件所需的密码。</summary>
   /// <param name="filePath">需要密码的文件路径。</param>
   /// <param name="password">用户输入的密码；用户取消时为 null。</param>
   /// <returns>用户点击“确定”时返回 true。</returns>
   bool TryGetPassword(string filePath, out string password);
   ```

3. 只替换 `App/Processor/PdfHelper.cs` 的 `OpenPdfFile` 和 `App/Processor/MuPdfHelper.cs` 的 `OpenMuDocument` 中的密码弹窗。使用 `Dialogs.TryGetPassword(sourceFile, out var enteredPassword)`，避免与已有的 `byte[] password` 重名。保留原编码、内存缓存、校验循环、取消与异常语义。
4. 新建 `App/Services/WpfDialogService.cs`，实现全部 `IDialogService` 方法。后台请求通过 WPF `Dispatcher` 在界面线程显示，设置正确的所有者。用局部变量接收对话框结果再赋给 `out` 参数。关窗等待任务时不阻塞界面线程，避免与弹窗互相等待。
5. 在 `App/App.xaml.cs` 的 `OnStartup` 中、首次可能弹窗前设置 `Dialogs.Current`。核对 `Common/FileHelper.cs` 的 `CheckOverwrite` 与 `ResetOverwriteMode`；保留“是/否/取消”、Shift 仅作用于本批普通覆盖的语义，原位确认仍逐份执行。
6. 搜索 `App/` 和 `Tests/` 中所有 `IDialogService` 实现及显式接口方法。特别检查 `ExtractPageTests` 及其派生套件、独立实现的 `RenamePageTests`、`OcrWritebackTests`。同步适配测试服务、对话框自动化和独立进程断言，不能默认同意或用模拟输入替代真实窗口验收。

**验收：** 分别用新测试进程在提取页面（iTextSharp）、转换页面为图片（MuPDF）打开 E，覆盖正确、错误后重试、取消及同进程缓存复用。另测阅读器、书签导入及探查器：`244623c` 起 `Controller._LoadBookmarkWorker_DoWork`、`LoadPdfDocument` 和 `PdfPathDocument` 均使用 `MuPdfHelper.OpenMuDocument`，分别记录实际到达的调用路径和提示。后台错误及确认框可见、所有者正确；弹窗中关窗不死锁，取消后输入和旧目标不变，能够重试，日志、配置与历史不含密码。若涉及两处弹窗及第 2.1 节已批准入口以外的处理逻辑，按 R05 停止并报审。

### 7.3 T4.5 清理前依赖与兼容性评审

本项独立提交核查记录，**不删除旧文件**。在 T4.4 的实际提交上重新搜索，覆盖 `.cs`、`.xaml`、`.resx`、配置、项目与合并脚本。同步核对脚本、反射、资源名和按导航序号访问的测试。可在仓库根目录用下列命令初筛：

```powershell
git grep -n -E 'System\.Windows\.Forms|WindowsFormsHost|WindowsFormsIntegration|UseWindowsForms|AppContext\.MainForm|LegacyPageHost' -- App ':!App/Lib/**'
git grep -n -E 'PDFPatcher\.Functions|BrightIdeasSoftware|Cyotek|JacksonSoft|HtmlRenderer|ColorPicker|ObjectListView' -- App ':!App/Lib/**'
git grep -n -E 'Application\.Product(Name|Version)|IWin32Window|FolderBrowserDialog|ColorDialog|Clipboard|FormWindowState|ToolStrip|WM_COPYDATA' -- App ':!App/Lib/**'
git grep -n -E 'LegacyPageHost|DocumentInspectorControl|IDialogService|SelectedIndex|_Navigation|syslistview32' -- Tests
```

| 已知依赖（相对 `App/`，以 `5f64e9e` 初筛，届时重查） | 需要确认的替代与验证 |
|---|---|
| `Options/WindowStatus.cs`、`AppContext.cs`、`Views/MainWindow.xaml.cs` | `FormWindowState`、`Form`、`Screen`、`new WindowStatus(MainForm)` 仍绑定旧窗体。拟迁移几何读写和显示器判断，保持序列化状态值、坐标含义、最小化启动和最大化还原行为。旧像素坐标与 WPF 逻辑单位须在不同 DPI 下验证 |
| `Options/ToolbarOptions.cs`、`Toolkit.cs`、`ConfigurationSerialization.cs` | `ToolStripButton` 创建移到界面层。保留按钮标识、顺序、显示状态、默认值和旧配置读写。核对配置导入导出以及已打开页面的设置刷新 |
| `Model/PdfInfoXmlDocument.cs`、`Processor/Worker.cs`、`Processor/DocInfoExporter.cs`、`Processor/PdfPageExtractor.cs`、`Services/RenderImageBatch.cs`、`Views/MainWindow.xaml.cs` | 按 `Application.ProductName` 和 `ProductVersion` 搜索，含命名空间别名。比对 `Properties/AssemblyInfo.cs` 的产品名、标题、程序集版本和文件版本，核对窗口标题、PDF 元数据、版本提示和导出 XML，不能仅按旧行号替换 |
| `Views/Pages/RenderImagePage.xaml.cs`、`ExtractImagePage.xaml.cs`、`MergerPage.xaml.cs`，`Views/Editor/EditorPage` 各分部 | 目录选择、颜色选择、WinForms 文件框、剪贴板多格式与占用重试、`IWin32Window`、默认字号、鼠标位置。记录 T4.1～T4.4 已替代项，逐项复查真实调用和取消路径 |
| `AppContext.cs`、`ShellHelper.cs`、`Common/FileHelper.cs`、`Common/FormHelper.cs`、`Common/Dialogs.cs` | 程序目录、快捷方式、错误提示、覆盖选择、单实例消息收发。核对 `App.xaml.cs`、`Processor/PdfHelper.cs:86` 仍使用的 `FormHelper.IsCtrlKeyDown`。保留 `Mutex`、`WM_COPYDATA`、中文路径、窗口激活和全套退出保护 |
| `Functions/`、`MainForm.cs`、`Services/ShellBridge.cs`、`Views/Controls/LegacyPageHost.cs` | 建立仍使用的接口、模型、命令及资源清单。核对旧菜单、首页、配置导入导出、工具栏、更新检查、全屏和快捷方式的去向；列出交给 T5 的项目和可追溯提交。特别核对 `IEditView.ToggleFullScreen` 的可见窗口接收者，删除旧宿主后命令不能悬空 |
| `PDFPatcher.csproj`、`ILRepack.targets`、资源及部署清单 | 逐项对应项目引用、嵌入资源、合并输入、运行时加载和最终输出。测试宿主自身使用的 WinForms 自动化与产品依赖分列，复验脚本能在清理后运行，不能用测试宿主额外引用掩盖产品缺件 |

**通过条件：** 对每项依赖记录“文件与使用方 → 保留、迁出或删除 → 替代入口 → 验证用例与结果 → 授权依据 → 回退提交”。`Options/`、`Model/` 和超出 R05 的 `Processor/` 改动须按 2.1 节取得确认。未获批准、替代不完整或无法安全回退时，列出具体文件并阻止 T4.6。初筛清单不能代替届时独立评审。

### 7.4 T4.6 清理 WinForms 依赖

**前提：** T4.5 已通过且必要的例外有记录。各业务页、对话框和命令已接入替代实现，明确 T5 已排定项目的承接方式。记录清理前可回退提交，在该版本复跑 S01～S14、F16 要求和迁移后的专项；清理后从独立源码和全新输出目录再跑同一组场景。按现有页面复现原行为，不能以旧控件已移除为由删掉断言。

1. 先迁出 `Functions/IResettableControl.cs`、`IDocumentEditor.cs` 中的 `IDocumentSource`、`IDocumentEditor`、`DocumentChangedEventArgs`，以及仍在使用的 `Editor/EditModel.cs`、`Controller`、命令、`ViewerStructures`、`PageLayoutProvider` 等。按职责放入 `Common/`、`ViewModels/`、`Services/` 或 `Views/`，修正引用和资源路径。每个类型只保留一份实现。
2. 落实已批准的解耦项。替换 `AppContext.MainForm`、隐藏窗体、旧任务回调、`WinFormsDialogService` 和消息处理中的 WinForms 类型；保留 `Dialogs` 的可用初始化路径。复核应用启动、文档管理、配置和任务状态不依赖旧窗体。
3. 依据引用清单逐项删除已无用途的 `MainForm` 及配套文件、旧页面、设计器、资源、工厂、托管控件和 `Common/` 中废弃的界面辅助类。`Functions/` 只有在全部使用方迁出后才能移除。同步检查项目中的 `FrontPage.html`、`AboutPage.html` 和资源引用。不得删除 `Lib/` 文件、授权协议和更新历史。
4. 从 `PDFPatcher.csproj` 移除 `UseWindowsForms`，按实际引用清理 `ObjectListView.Official`、`Cyotek.Windows.Forms.ImageBox`、`HtmlRenderer`、`HtmlRenderer.WinForms`、`JacksonSoft.CustomTabControl`、`ColorPicker`。保留 PDF、图像和配置依赖、原生 DLL 复制、程序集信息和资源编译设置，核对 `System.Drawing` 的显式引用需求。
5. 同步清理 `ILRepack.targets` 的失效输入，`ModernWpf.dll`、`ModernWpf.Controls.dll` 独立随包部署。合并或复制失败须记录和排查，不能禁用 `ILRepacker` 来通过验收。保留 `app.config`，仅清除失效的 WinForms 配置，保持清单的 `PerMonitorV2`。

**验收：** 独立还原，Debug、Release x86 干净构建成功；检查源码、项目、资源、配置及应用程序集引用，无 WinForms 直接依赖，核对第三方间接依赖。复跑上列用例、旧配置往返、元数据及 150% 缩放检查。记录两次构建、引用、输出清单、用例与差异；失败时停止推进，在独立目录按清理前提交复核，不覆盖现有工作区或用户配置。完整发行另见 8.1 节。

---

<a id="finish"></a>

## 8. 阶段 5：界面完善与发行验收

T4.6 后通过 `git show 05a05fa:App/MainForm.cs` 等命令核对旧版，或查看 T4.5 记录的清理前提交。T5.1～T5.7 逐项执行 0.3 节。新增或调整导航时，按功能标识核对默认页及每项实际内容，同步维护测试中的数量、位置、打开和转发断言。保留已有 F11、F12 的交互和退出保护。

| 任务 | 实施范围 | 验收重点 |
|---|---|---|
| T5.1 设置与主题 | 复用已有 `Function.Options` 和 T4.4 的设置逻辑，提供浅色、深色、跟随系统。按已安装的 ModernWpf 版本调用 `ThemeManager`。仅新增主题设置，同步 `App/ConfigurationSerialization.cs` 和 `App/AppContext.cs` 的 `LoadJson`、`SaveJson` | 旧配置缺少主题时默认跟随系统；切换立即生效，重启一致。检查已打开页面、列表、弹窗、日志对比度以及 S12。阅读器的反色和护眼色独立保留 |
| T5.2 图标 | 沿用 `ui:FontIcon`。清理位图前查 `App/Properties/Resources.resx`、资源访问器、XAML、项目及按名称加载的引用 | 两系统和两种主题中无缺字、含义可辨。保留应用图标、文件图标及仍在使用的资源 |
| T5.3 布局与字号 | 页面内边距 16、区块间距 12、区块标题 `SubtitleTextBlockStyle`、正文 14，按 WPF 逻辑单位布局 | 检查最小窗口、最大化、长中文路径、文本缩放、键盘焦点、滚动区域及高 DPI；用户可设的书签字号仍能应用 |
| T5.4 空状态提示 | 无文件时给出当前页可执行的操作，例如“将 PDF 文件拖到此处，或点击‘添加文件’” | 空列表、加载、清空、失败、首次启动分别核对。提示不能遮挡拖放或把加载中显示成无结果 |
| T5.5 完善拖放与快捷键 | 复用任务 F11 的窗口级拖放。统一 `Ctrl+O` 与当前页“打开文件”，`Esc` 优先取消当前弹窗或行内编辑，无弹窗或编辑时按任务 F14 的规则请求取消。全屏快捷键随 T5.6 接入 | 复跑 S11、S13，实测资源管理器向窗口、页面拖入单个及多个文件，鼠标拖排行和书签节点；每次只响应一次，忙时遵守 F10 |
| T5.6 全屏 | 参照旧 `MainForm.FullScreen` 和 `Functions/FormState.cs`，将编辑器 `_FullScreen` 和键盘 `F11` 接入可见 WPF 主窗口的同一操作。隐藏外壳导航和状态栏，保留可用的退出方式 | 普通和最大化状态分别进入、退出，实测窗口边界、导航及状态栏可见性、焦点和还原位置。全屏时切换显示器（可选）、接收第二实例、关窗后重启，复跑 S12、S14 |
| T5.7 主页、关于与更新 | 对照旧 `App/Functions/` 下的 `FrontPageControl.cs`、`AboutControl.cs`、`UpdateForm.cs` 和 `App/MainForm.cs` 的 `CheckUpdate`。完善 F11 默认页，恢复常用入口、文件打开与拖放、最近文件及清理失效记录；替换关于占位，展示版本、作者、主页、仓库链接及授权信息。接入 T4.4 的更新窗口 | 复测 S01、S02、S13、S14、F09。保留 `CheckUpdateDate` 和 `CheckUpdateInterval`（7、14、30 天，`Int32.MaxValue` 禁用）。禁用且日期已过时也不得自动请求，手动检查仍可用。以受控响应验证无更新、有更新、离线、错误响应及关窗，不擅自联网；失败不影响启动、打开或退出 |

**全屏证据边界：** `5f64e9e` 中 `EditorPage.Dialogs.cs` 将命令转给隐藏的 `MainForm.FullScreen`；`EditorPageTests` 连续调两次并检查错误，未断言可见 WPF 窗口进入或退出全屏。T3.4 记录只支持命令调度结论。T4.5 核对迁出路径，T5.6 按上表完成可见效果验收。

**T5.7 后单独复核：** 建立最终功能与旧入口对照表，逐项核对第 1.3 节、S01～S14、F01～F16、各页与窗口的专项、命令清单、实际延期状态和回退方案。列明未测、失败及待授权事项，再进入正式发行验收；不得以 T5.7 提交代替发行批准。

<a id="release-checks"></a>

### 8.1 正式发行验收

执行清单、候选包实测矩阵和决定模板见 [T6.1～T6.16](PDF补丁丁正式发行准备与验收方案.md#tasks)。T6 独立计数，沿用本节验收条件及[第 11.5 节](#release-gaps)延期记录。

2027-01-02 [内部包 `797AE7BD` 补测](PDF补丁丁正式发行准备与验收方案.md#internal-build)：同包常规回归 26/27，另通过真实 RapidOCR 页面加测。`df3220f` 的编辑器部分模式不计完整通过，剪贴板及编辑器真实交互仍待测。

同日完成[无组件内部包回退演练](PDF补丁丁正式发行准备与验收方案.md#decision)：`C3A24BC0` → `797AE7BD` → `C3A24BC0`，三个阶段合成配置与备份摘要一致，恢复包保存复读及 XML 写回通过。正式包及上一实际发行包仍待确认，T6.14 不计通过。

2027-01-02 [T6.2 更新核查方法更正](PDF补丁丁正式发行准备与验收方案.md#updates)：旧临时宿主会受 WPF 启动队列影响。隔离产品启动逻辑后，`797AE7BD` 两轮离线用例通过，四次禁用设置往返零请求。实际渠道仍待确认。

2027-01-02 [编辑器专项补测](PDF补丁丁正式发行准备与验收方案.md#internal-build)：跨文档旧窗口操作、独立撤销及无组件禁用通过；`-EditorOcrBookmarks` 两轮真实识别、选区缓存、插入撤销、取消和清理通过。完整交互仍待独立剪贴板及无遮挡桌面。

**普通 Release 构建不能证明发行流程完成。** [项目文件](App/PDFPatcher.csproj) 在 Release 且有 `App/wmjordan.snk` 时指定强名称密钥；[ILRepack.targets](App/ILRepack.targets) 的 `ILRepacker` 在同样条件下合并程序集，并用 `cscript.exe` 执行仓库根目录的 `CopyReleasedFiles.js`。本次核查仍缺这两个文件，签名、合并、复制和最终包运行均未验证。

1. **生成并确认发行包。** 在具备授权密钥和发布脚本的发行环境，从记录的提交干净还原、构建 Release x86。查日志确认 `ILRepacker` 及复制脚本实际执行并成功，核对最终 EXE 的强名称、位数和版本。记录包名、SHA-256、文件清单和生成条件。不得把私钥、开发配置、用户历史或测试材料放入仓库或发行包。
2. **核对部署依赖。** 清点 `PDFPatcher.exe.config`、独立部署的 `ModernWpf.dll`、`ModernWpf.Controls.dll`、`MuPDFLib.dll`、`FreeImage.dll`、未合并的托管依赖、资源、授权协议和更新历史。按实际构建工具核对 `System.Resources.Extensions` 及其依赖。检查合并后 XAML、图标、字体和中文资源是否能加载。
3. **两套系统测试同一份包。** 使用第 1.5 节的两套干净 x64 系统，核对包哈希，以普通用户从含中文和空格的目录运行。记录 Windows 版本、.NET Framework `Release` 值、VC++ v14 x86、Universal CRT 和 OCR 组件状态。验证缺依赖时的提示或安装说明，运行时不依赖开发机 SDK、源码目录或本地 NuGet 缓存。
4. **每套系统分别验收。** 按最终实现复跑 S01～S14、F01～F15 对应场景及各迁移页的特殊模式。补测大文件、长批次、取消重试、写入失败、退出与重开。分别检查 100%、150%、200% 缩放，覆盖主窗、弹窗、阅读器坐标、最大化和重启还原。跨屏 DPI 拖动与恢复可选。保留输入输出核对结果、退出码、异常事件、配置差异和关键截图。
5. **核对 OCR 与许可。** 逐项关闭[第 11.5 节 V01～V06](#release-gaps)，分别保存无引擎、已有合法 MODI、真实 RapidOCR 和共存结果。同一主包和同一可选组件包分别记哈希，验证有包、无包、升级、移除与断网首启。按[RapidOCR 方案第 10 节](RapidOCR%20正式接入实施方案.md)核对各依赖、模型、字典、许可、NOTICE、源码提供及替换要求。D 未单独批准不得公开分发组件。
6. **演练回退。** 使用隔离副本记录上一可用包、组件和配置的版本及摘要；等待写入与子进程结束后回退。核对旧配置和受保护文件、可用入口、XML 写回、启动与退出；故障时可禁用识别，不自动切换引擎。记录实际回退步骤及结果。
7. **记录结论。** 按系统和包哈希登记通过、失败、未测、授权及证据位置。任一发行必测项缺失或失败、许可未核清、存在数据损失或崩溃风险时维持暂缓发布。换包后按新哈希重新验收，不沿用其他包的通过结论。

---

## 9. 目录与职责（目标状态）

以下为 T4.6 后的主要职责划分。现有调用关系见第 4.1 节，原 `Functions/` 中保留的类型去向见[清理记录](T4.6-清理与回归.md)。

```
App/
├─ App.xaml / App.xaml.cs            应用入口（单实例、参数转发）
├─ Views/
│  ├─ MainWindow.xaml                主窗口外壳
│  ├─ Pages/                         各功能页（重命名、提取页面、合并文件……）
│  ├─ Editor/                        书签编辑器（ViewerControl、BookmarkEditorView、EditorPage）
│  ├─ Inspector/                     文档结构探查器
│  ├─ Dialogs/                       对话框
│  └─ Controls/                      公共控件（FilePickerBox、LogView）
├─ ViewModels/                       页面状态、NavigationItem、编辑状态
├─ Services/                         批次路径预检、文档管理、任务管理、WpfDialogService
├─ Common/                           Dialogs、文件路径与通用接口
├─ AppContext.cs / ConfigurationSerialization.cs  配置读写与兼容
├─ Processor/  Model/  Options/       保留算法和数据语义，界面解耦需遵守第 2.1 节
└─ Lib/                              保留原有第三方二进制文件
```

---

## 10. 已知陷阱汇总

| 编号 | 陷阱 | 应对 |
|---|---|---|
| P01 | `Application` 类在 WPF 与 WinForms 中同名 | 同时出现两个命名空间时写全名 |
| P02 | `System.Drawing.Color` 与 `System.Windows.Media.Color` 同名 | `ImageRendererOptions.TintColor` 等旧属性使用 GDI 颜色，不要改类型；WPF 界面需要转换时用 `System.Windows.Media.Color.FromArgb` 从 A/R/G/B 四个分量构造 |
| P03 | `WindowsFormsHost` 空域限制 | 避免用 WPF 浮层遮挡托管区域；实测焦点、菜单、拖放和对话框所有者 |
| P04 | ModernWpf 资源键或合并后资源路径错误 | 核对固定版本的资源字典、XAML 加载异常、依赖和绑定日志；用最终发行包再测 |
| P05 | 旧 `MainForm` 从不显示，`OnLoad` 不执行 | 在 WPF 启动流程明确安排配置、初始内容、首次参数、窗口恢复及更新检查。见 F11、T5.7 |
| P06 | 隐藏窗体兼任任务、消息和配置宿主 | 先核对 `WorkerCreated`、`Tracker`、对话框、单实例和窗口几何信息；按 T4.5 清单替换后再删除 |
| P07 | 位图缓存、原生句柄和异步回调生命周期不同 | 见 T3.2。显式指定 `DeleteObject` 入口；关闭文档时等待相关渲染结束，防止访问已释放对象 |
| P08 | 禁用隐藏窗体挡不住可见控件重复操作 | 忙时重入与空闲退出崩溃已分别在 F10、F09 修复；改造菜单、命令和对话框后分开回归 |
| P09 | 旧菜单独有命令会随页面或窗体删除而丢失 | 按 F12、T3.1、T4.4、T4.5 核对入口、快捷键、可用状态与实际执行结果 |
| P10 | 基线缺失或与新版互相转发启动参数 | 按 0.2 节重建 `05a05fa`，逐个运行。旧版也会损坏文件，始终使用可丢弃副本 |
| P11 | 可见文本、模板和实际目标不同 | 多选读 `Files`，按真实命名规则展开全部输出；确认覆盖不能代替 F01 |
| P12 | 一个编辑器或全局状态被多个文档复用 | 固定异步操作所属文档，切换时核对路径、正文、书签、撤销与保存状态，见 F06～F08 |
| P13 | 日志、进度条和退出码可能显示成功 | 复读文件并检查失败、跳过、取消和结束数量。任务开始后正常关窗也要验证，见 F08、F14 |
| P14 | 配置可启动但执行操作后写错字段 | 按 F15、S12 对比每次操作前后和重启后的值，覆盖禁用保存、只读、损坏配置及窗口恢复；跨屏恢复可选 |
| P15 | 本机构建成功掩盖缺失的本机运行库或跳过的发行步骤 | 按 8.1 节在两套干净系统验证同一发行包，记录每个可选组件的实际测试范围 |

---

<a id="task-status"></a>

## 11. 进度记录与交接

**当前交接：** 原 52 项见第 11.1、11.3、11.4 节和[迁移后复核](T5.7-迁移后功能与发行复核.md)。正式验收按第 8.1 节执行，在[第 11.5 节](#release-gaps)登记发行缺口。历史证据按被测提交保留，若出现失败和后续复验，以相应场景最后一次有效结论为准。

- 2027-01-01 用户确定 [T6.1 内部验证优先](PDF补丁丁正式发行准备与验收方案.md#identity)。两版同名同版本，按提交、摘要及实际进程路径区分。使用配置副本前见 [T6.2 离线核查及旧版过期日期风险](PDF补丁丁正式发行准备与验收方案.md#updates)。更新渠道待确认，[T6.3 本地盘点完成、许可待审](T6.3-第三方依赖与许可核查.md)。
- [T6.4 内部清单](T6.4-内部包文件清单.md) `b064758` 及 [T6.5 成品检查工具](T6.5-成品专项测试.md) `77a4892` 已通过内部验证，两轮各 35 例；独立重建双配置各 0 错误、4 个既有警告，S01、S02 及独立导航通过。
- [T6.6 快速入门与两项练习](PDF补丁丁正式发行准备与验收方案.md#quick-start) `5e3ab77` 已复验。[T6.7 发行说明审核稿](T6.7-发行说明与已知问题审核稿.md) `223722e` 待授权。[T6.8 配置迁移与卸载](PDF补丁丁正式发行准备与验收方案.md#migration) `641c9f6` 的旧版合成配置两轮复读零差异，上一实际发行包待确认。[T6.9 隐私与清理](PDF补丁丁正式发行准备与验收方案.md#privacy) `caa4ba7` 已用合成样本复核。
- [T6.10 建包前置核查](PDF补丁丁正式发行准备与验收方案.md#build-gate) `70e4fd6` 受阻，未启动签名、合并或复制。[T6.15 归档模板与源码恢复试验](T6.15-归档与恢复记录.md)已完成内部部分，正式归档和回退待验。

**维护规则：** 每项按第 0.3 节更新文首、对应任务行和本节交接。状态区分待做、暂不实施、进行中、待验证、受阻、开发验收通过、开发验收通过（存在延期项）、完整验收通过。历史“☑”“通过”沿用当时口径。未实施的范围批准和前置验证不计入完成数。代码任务填代码提交号，纯验证填被测提交号，授权或复验另列，避免混淆。

**新增验收记录模板：** 任务及日期 → 被测提交、环境、Debug/Release x86 结果和 Release SHA-256（64 位十六进制）→ 变更与授权边界 → 可重建样本、命令和步骤 → 预期、实际、独立复读与保护证据 → 失败及复验、未测、阻塞和恢复条件 → 结论与下一项。纯文档更新只记静态核验依据，不能补写为运行测试。证据使用仓库相对路径或复现方法。

### 11.1 已提交的迁移任务

以下保留各任务提交时的记录。`☑` 表示当时已提交，后续补测与复验见第 11.2～11.4 节。T1.4 当时计划在 T5.5 处理的窗口拖放已提前至 F11。

| 任务 | 状态 | 完成日期 | 提交哈希 | 备注（偏差、未解决问题） |
|---|---|---|---|---|
| T0.1 | ☑ | 2026-12-29 | 071f42c | 环境无 VS2022/.NET SDK：已安装 .NET 10.0.405 SDK 到用户目录并用 `dotnet build` 替代；net40 无法被 dotnet CLI 编译（resx 非字符串资源限制），基线临时按 net48 编译出 `baseline/`。基线冒烟：S01、S14 通过（S02～S13 暂未自动化执行） |
| T0.2 | ☑ | 2026-12-29 | 05a05fa | 已改为 net48，Debug/Release 编译通过，输出包含 MuPDFLib.dll/FreeImage.dll，S01 启动通过。为在无 VS 的 dotnet CLI 下编译，csproj 增加仅在 `MSBuildRuntimeType == Core` 时生效的 `System.Resources.Extensions` 引用与 `GenerateResourceUsePreserializedResources`（VS 构建不受影响） |
| T0.3 | ☑ | 2026-12-29 | ae26f7d | manifest 与 app.config 已按方案修改，`PDFPatcher.exe.config` 已生成。本环境无法切换显示器缩放做视觉核验；DPI 是否回退：否 |
| T0.4 | ☑ | 2026-12-29 | d09211f | 新增 `App/Common/Dialogs.cs`，已替换 Worker.cs、PdfHelper.cs（密码框保留）、SourceItemSerializer.cs、SourceItem.cs 中的弹窗调用并删除 Worker.cs 的 WinForms using；Debug/Release 编译通过。Worker.cs 中 4 处 `Application.ProductName/ProductVersion` 均已写全名（文档只提到 613 行一处） |
| T1.1 | ☑ | 2026-12-29 | 28dbc79 | 已启用 UseWPF 并引入 ModernWpfUI 1.0.0-rc.1，Debug/Release 编译通过，输出含 ModernWpf.dll / ModernWpf.Controls.dll，程序启动正常（外观未变） |
| T1.2 | ☑ | 2026-12-29 | 6800ee1 | 新建 App.xaml/App.xaml.cs、Views/MainWindow.xaml(.cs)，删除 Program.cs，StartupObject 改为 PDFPatcher.App。文档示例中的 `Prefix` 无此扩展方法，按原 Program.cs 改为 `HasPrefix`。运行：WPF 窗口标题 `PDF 补丁丁 [1.1.0.4657]` 正常显示，S14 单实例通过 |
| T1.3 | ☑ | 2026-12-29 | 0f64bd0 | 新建 NavigationItem、ShellServices、FunctionControlFactory、LegacyPageHost、LogView，重写 MainWindow。偏差：①MainForm 新增 `WorkerCreated` 事件（旧页面每次执行前调用 `ResetWorker` 会重建 worker，一次性订阅会失效；且隐藏窗体 `_LogControl` 为 null，任务一报告进度就会空引用），外壳订阅该事件接管进度/日志；②OperationRunner 补发 `Started`（原示例对 ReportProgress(0,null) 不产生任何事件）；③恢复窗口位置时同时恢复 Left/Top 并做屏幕范围判断；关闭时同步隐藏旧窗体的几何信息（`AppContext.Save` 内部用 `new WindowStatus(MainForm)`），否则位置不会保存；④关于页暂无旧页面，显示占位文本避免空白；⑤导航项图标已逐个核对并更换：Patcher=E8A5、Merger=E8B6、Ocr=E8FE、BookmarkGenerator=E728、ExtractPages=E8C8、ExtractImages=E8B9、RenderPages=EB9F、Rename=E8AC、Editor=E8A4、InfoExchanger=E8B5、Inspector=E721、About=E946。验证：Debug/Release 编译通过；导航 12 项逐一切换均正常；S12 窗口位置保存与恢复已用脚本验证；S03～S07/S11 的界面按钮自动化点击在本环境未成功，待补测 |
| T1.4 | ☑ | 2026-12-29 | e2ae11f | 新建 Services/ShellBridge.cs；MainForm 增加 ShellBridge 属性及 StatusText setter、OpenFileWithEditor、SelectFunctionList 三处桥接分支；MainWindow 实现 IShellBridge。验证：Debug/Release 编译通过；以第二实例携带 PDF 参数启动，通过 WM_COPYDATA 触发 OpenFileInEditor，界面自动切到书签编辑器且状态栏显示文件路径。S13 的窗口拖放事件按方案在 T5.5 实现；阶段 1 冒烟结果：S01、S02（12 个导航项）、S12、S14 已验证，S03～S11 页面内操作未自动化验证 |
| T2.1 | ☑ | 2026-12-29 | 21f3acf | 新增 FilePickerBox。沿用核心识别的 `<源文件名>` 等 8 个替代符。Debug/Release x86 编译通过，Release 启动及 12 项导航选择通过。独立 WPF 窗口验证了双向绑定、历史分组与去重（16 项）、选区替换、打开与保存对话框取消、多选和手动改写路径。T2.2、T2.3 接入后仍需在页面复验。当前电脑从 05a05fa 重建 net48 WinForms 对照版本至 baseline/。 |
| T2.2 | ☑ | 2026-12-29 | f1ffe4b | 批量重命名及结果预览已接入 WPF，复用 FilePickerBox、Worker 和原有历史记录；默认保留原文件。Debug/Release x86 编译通过，Release 启动及 12 项导航选择通过。使用两个临时 PDF 验证自然排序、行重排逻辑、反选、刷新及编辑作者、预览、复制与移动、历史和移除；输出文件名及哈希与 05a05fa 的 Worker 一致。未实测资源管理器拖放、鼠标拖排行、覆盖提示和取消。 |
| T2.3 | ☑ | 2026-12-29 | c6d767e | 提取页面迁移至 WPF，保留三种拆分方式、排除范围、文档选项和重置。Debug/Release x86 构建、Release 启动及 12 项导航通过。S03 用 5 页临时 PDF 提取 1-3，生成 3 页且日志显示成功；另测按页数、顶层书签、多文件排除页码和目标框插入替代符。8 份输出的文件名、页数、作者和逐页内容流与 05a05fa 的 Worker 一致。未实测资源管理器拖放、覆盖提示和取消。 |

T2.1、T2.2、T2.3 对应的进度提交分别为 `5d69fbe`、`47f4ecc`、`d8bb3d4`。若另一台电脑只到 `9e9d949`，上述三项的代码与记录均未包含，须先按 0.1 节核对分支。

### 11.2 审查补测（2026-12-29）

| 项目 | 版本与结果 | 后续处理 |
|---|---|---|
| 全量审查 | `fd1c35c..d8bb3d4`；独立 Debug、Release x86 各 0 错误、8 个既有警告。运行环境见 1.5 节 | 保留 WPF + ModernWpf 逐页迁移路线 |
| 功能对照 | `05a05fa` 为 WinForms 对照。S03～S06、S07 逐页图片、S08～S10 单文档及普通重命名等正常场景通过 | 见 1.4 节各项边界，补齐 S01、S02、S07、S11～S14 及异常场景 |
| 文件与文档 | `d8bb3d4` 已复现 8 项 P0。实际观察和样本见 1.4、2.4 节 | F01～F08 逐项修复；F16 整体复测 |
| 稳定性与配置 | 最近文件退出崩溃、忙时重复执行、首次参数、最小化、桥接、页码、进度和配置问题见 2.5 节 | F09～F15；退出崩溃的具体调用栈待定位 |
| 新版方案 | 1.2 版整合审查结论、验收要求和任务顺序。此次仅更新文档 | 未修复业务缺陷，未新增运行测试结果 |

<a id="fix-results"></a>

### 11.3 专项修复与恢复迁移

| 任务 | 内容 | 状态 | 日期 / 提交 | 实测结果与遗留项 |
|---|---|---|---|---|
| F01 | 整批输入输出路径预检 | 通过 | 2026-12-29 / `856e9a9` | 29 例通过，目录清单及 SHA-256 不变；构建和分阶段 S01、S02 结果见表后 |
| F02 | 重命名与预览 | 通过 | 2026-12-29 / `cf9679c` | P0-03；WPF 页面 13 例通过，预览标出双方，直接执行拦截，锁定目标时保留原件和旧输出 |
| F03 | 提取与拆分 | 通过 | 2026-12-29 / `da6295c` | P0-04；18 例通过，交叉覆盖和同名书签提前阻止，三种拆分及 S03 正常，详见表后 |
| F04 | 转换图片与图片 PDF | 通过 | 2026-12-29 / `fcdbb5b` | P0-01；20 例通过，S07、覆盖与取消、锁定目标见表后 |
| F05 | 合并文件 | 通过 | 2026-12-29 / `ccd8750` | P0-02；24 例通过，S04、分组、独立输出与图片临时文件保护见表后 |
| F06 | 多文档隔离 | 通过 | 2026-12-30 / `fbb5fcb` | P0-05；正反序转发、重复定位、加载中关闭、S08、S09 见表后 |
| F07 | 保存目标与覆盖保护 | 通过 | 2026-12-30 / `1d409fb` | 路径及覆盖保护原记录保留，页码标签复验见 11.4 节 `8dc7711` |
| F08 | 未保存关闭、写入中关闭 | 通过 | 2026-12-30 / `2e73c2d` | 书签撤销分支 `0596ec3`、标签及 TXT 复验见 11.4 节 `8dc7711` |
| F09 | 最近文件操作后退出崩溃 | 通过 | 2026-12-30 / `9fd8469` | 独立 Release 11 次退出码均为 0，无新增对应故障事件；异常栈与解除钩子证据见表后 |
| F10 | 后台任务互斥 | 通过 | 2026-12-30 / `932949d` | 三页重入、保留已有行、取消和异常恢复、任务期间转发见表后 |
| F11 | 首次启动、转发、窗口拖放 | 通过 | 2026-12-30 / `28473d0` | S01、S13、S14；独立进程启动、窗口恢复、资源管理器拖放和鼠标拖排行见表后 |
| F12 | 导航、选项及命令 | 通过 | 2026-12-30 / `d57d06b` | S01、S02、S08～S10；两轮导航、搜索窗、字号、路径与命令见表后 |
| F13 | 提取页码有效性 | 通过 | 2026-12-30 / `2b7e8e7` | S03、F03；44 例通过，三种模式逐组核算，见表后 |
| F14 | 取消、进度与完成状态 | 通过 | 2026-12-30 / `28312fa` | S11、F08、F10；拆分取消后两条进度与 8 份可读输出一致，托管页取消、内部失败及重试通过，见表后 |
| F15 | 配置写回与恢复 | 通过 | 2026-12-30 / `803567c` | S12、F04；旧版配置连续两轮 19 项一致，图片任务及损坏恢复见表后 |
| F16 | 恢复迁移前验收 | 通过 | 2026-12-30 / `e489304` | 原验收与恢复 T2.4 记录见表后；相关保存与关闭复验见 11.4 节 `8dc7711` |

<details>
<summary>展开 F01～F15 各次复验、补测和接入说明（历史记录）</summary>

**F01 复验与接入说明**

- 仓库根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/BatchPathPreflight.ps1`。脚本用本机 SDK 编译服务和 `Tests/BatchPathTests.cs`，以 x86 运行，在独立临时目录创建路径样本（文件内容为标记文本，不解析 PDF），结束后清理。29 例通过：覆盖第 2.3 节清单、正反序交叉覆盖、原位与跨行保存、计划目录冲突、保留名等，逐例核对类别、行号、路径、关联项及调用前后的清单和哈希。
- Debug、Release x86 均为 0 错误、8 个既有警告。独立 Release 副本无参数启动，UI 自动化逐项选中 12 项，关闭退出码 0。临时宿主核对初始 `SelectedIndex=-1`、内容为空；依次载入 9 个托管页、提取与重命名两个 WPF 页、关于占位。默认内容与打开入口、完整切换通知、关于页仍分别待 F11、F12、T5.7。
- `App/Services/BatchPathPreflight.cs`：调用 `BatchPathPreflight.Check` 时传入操作类型、整批输入和所有实际输出（`BatchPath` 行号与文件路径）。调用方负责展开模板、扩展名、基准目录及拆分名称，无法展开时停止。先检查全部 `Blocking`，有阻断则整批停止；否则分别处理 `SkipRename`、`ConfirmOverwrite`、`ConfirmInPlace`。执行前重验。无法解析的路径保留原文；重解析点保守拒绝。路径比较不保证识别硬链接等文件别名，也不能防止检查后磁盘变化。页面接入、覆盖确认、临时写入和安全替换仍待后续任务，尚未解决 P0。

**F02 复验与接入说明**

- WPF 的 `RenameViewModel.Preview` 按界面顺序调用 `Worker.GetExpandedFileName`，预览和执行分别生成清单并调用 F01。执行使用此次检查的路径快照。`App/Services/RenameFileWriter.cs` 将副本放在目标目录，核对长度和 SHA-256，关闭副本后用 `File.Move` 新建或经确认用 `File.Replace` 替换；移动仅在提交成功后删除源。原 `Worker.RenameFiles` 和旧 WinForms 页面未改。
- 构建 Release x86，确认没有其他实例后在仓库根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RenamePageTests.ps1`。脚本复制完整 Release（排除用户配置），以 x86 宿主加载 WPF 页面和预览框，通过 `IDialogService` 模拟覆盖选择。每例新建 12 页作者 B、2 页作者 C 的文本 PDF，用于验证路径与文件内容；未测试图片提取。13 例通过，F01 的 29 例复跑通过。
- `<作者>.pdf` 交叉覆盖：预览两行均报错，直接执行或预览后执行均未进入覆盖确认，A/B 哈希不变，未生成 C。另测降序排序、修改作者后预览合法再改回冲突、重复目标、同名跳过、同一源重复移动、正常复制和移动、预览后新增已有目标的“是/否/取消”、首项成功后取消、移动时独占锁定已有目标。锁定项保留源及旧目标，下一项成功，未遗留临时文件。覆盖选项用服务替身验证；未模拟磁盘耗尽、断电、外部并发改名或真实鼠标拖排行。
- Debug、Release x86 均为 0 错误、8 个既有警告。独立 Release 无参数启动，UI 自动化选中 12 项，关闭退出码 0；临时宿主核对 9 个托管页、2 个 WPF 页及关于占位。初始仍未选中且内容为空，默认入口、切换通知和关于页仍待 F11、F12、T5.7。

**F03 复验与接入说明**

- `App/Services/ExtractPageBatch.cs` 在后台读取各源文件，用原有元数据与命名辅助方法计算目标，按三种拆分规则列出全部实际路径，整批通过 F01 后再保存提取设置并写入。每份源文件调用原 `PdfPageExtractor.ExtractPages` 生成到目标目录下的独立临时目录，核对文件清单、逐份复读并检查非空和结构，使用 `FileHelper.CheckOverwrite` 及 `File.Move` / `File.Replace` 提交。`OperationRunner` 按本次临时目录名过滤中间日志，成功消息只指向正式文件。未修改 `App/Processor/`。
- 构建 Release x86，关闭其他实例，在仓库根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ExtractPageTests`。在独立副本中由 x86 宿主驱动 WPF 页面，错误由对话框服务收集，覆盖选择通过本进程实际三按钮提示框完成。18 例通过；另复跑 F01 的 29 例及 F02 的 13 例，全部通过。
- A（12 页、作者 B）与 B（2 页图片、作者 C）提取 `1-2`，`<作者>.pdf` 不编号：未弹覆盖确认，A/B 哈希不变，未生成 C。另验第二组 `[2]` 与输入冲突、同名书签拒绝与加编号后成功、英文及中文分号、排除页、按 5 页拆分的两种首份编号选择、书签子目录、多选普通路径与相对模板。S03 核对输出名称、页数、作者、逐页内容流和成功日志；表单提取 `2-3` 后 `Entry2`、`Entry3` 值保留，位于新第 1、2 页。
- 已有输出分别选是、否、取消；第二份取消时保留首份和旧目标。目标独占锁定或结果为零页时旧文件未变，未遗留临时目录。每次需容纳单份源文件的全部拆分结果；未模拟空间耗尽、进程强杀、并发改名或实际按住 Shift。非法页码提前校验仍待 F13。
- Debug、Release x86 均为 0 错误、8 个既有警告。独立 Release 无参数启动、12 项逐项选中、正常关闭退出码 0；临时宿主确认初始空白、9 个托管页、2 个 WPF 页及关于占位，F11、F12、T5.7 缺口不变。另将 `1-12` 重复 180 组，提交期间点击取消，日志显示取消，保留的 13 份均可复读为 12 页，临时目录已清理。进度仍为 `2160/2160`（F14）；运行中外壳未否决关窗，由测试宿主阻止关闭（F08）。

**F04 复验与接入说明**

- 托管的 `RenderImageControl` 使用外壳 `OperationRunner` 和 `App/Services/RenderImageBatch.cs`。复选框决定模式；逐页输出拒绝 PDF 路径，按原页码与格式展开图片名，多文件分子目录。合并时可指定 PDF 或选目录派生首份源文件同名 PDF，命中任一输入直接拒绝。F01 整批通过后才保存转换路径。移除转换完成时误写 `ImageExtracter.OutputPath` 的回调；已验证内存字段隔离，重启及另一页面仍归 F15。
- 原 `Worker` 会捕获异常；逐页模式按源文件暂存、核对数量并逐张解码，合并模式在同目录暂存，关闭后复读结构、总页数及每页图片资源。沿用 `FileHelper.CheckOverwrite`，按份 `File.Move` / `File.Replace`，过滤临时路径日志。未修改 `App/Processor/`。需额外临时空间；未模拟断电、磁盘耗尽、外部并发修改或按住 Shift。
- 构建 Release x86 后关闭其他实例，执行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 RenderImageTests`。独立副本驱动 WPF 托管页，20 例通过。A（12 页）逐页输出 12 张 PNG；A、B（2 页图片）各取 `1-2` 输出两组 JPEG 或合并为 4 页 PDF，另测 TIFF。A 逐页手填 A.pdf、合并到源目录或后续输入、文件冒充目录、缺失输入、重名及越界模板均拦截。A/B 哈希不变。
- 实际覆盖提示选择是、否、取消；旧 PDF 同意覆盖后为 3 页，拒绝、锁定及写入临时 PDF 期间取消均保留旧文件。第二张图片锁定时第一张已提交，第二张旧内容保留，第三张未写入；无临时文件残留。另复跑 F01 29 例、F02 13 例、F03 18 例，全部通过。
- Debug、Release x86 均为 0 错误、8 个既有警告。独立 Release 无参数启动、12 项导航逐项选中、关闭退出码 0；宿主核对初始空白、9 个托管页、2 个 WPF 页及关于占位，F11、F12、T5.7 缺口不变。

**F05 复验与接入说明**

- `App/Functions/MergerControl.cs` 取得合并树快照，托管页经 `OperationRunner` 调用 `App/Services/MergeDocumentBatch.cs`。T2.10 继续复用。逐层检查 PDF、图片和使用中的信息文件，单一输出沿用 `EnsureExtension`，独立输出沿用首层项文件名加 `.pdf`（文件 `A.pdf` 生成 `A.pdf.pdf`，目录 `A` 生成 `A.pdf`）。整批预检后才记录历史和询问覆盖。未改 `App/Processor/`，图片选项仅增加内部复制方法，序列化字段未变。
- 每份输出使用同目录下的独立临时目录。`PdfDocumentCreator` 会删除 JPEG 裁剪文件及“仅导入图片”中间文件，因此裁剪使用 `.jpeg` 副本，提图重定向至临时子目录。原 `Worker` 会自行捕获异常，且关闭写入器前报告成功；用 `Tracker` 工作线程事件核对合并阶段、错误及跳过提示，再复读 PDF、检查最低页数及逐页内容流，最后移动或替换。若处理器调整日志文案或级别，须复核 `Generate`。多帧及仅导入图片模式的最终页数不固定。
- 构建 Release x86、关闭其他实例，在仓库根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 MergeDocumentTests`。独立副本驱动 WPF 托管页和实际覆盖提示，24 例通过。A（12 页）+ B（2 页图片）写回 B 或省略扩展名指向 A 均提前拦截，未询问覆盖，哈希不变。S04 输出 14 页，逐页对比内容流和顺序。另测重复输入、子节点、嵌套目录、首层独立输出、派生重名和后续输入冲突、信息文件冲突及缺失输入。
- 覆盖选择是、否、取消及第二份取消符合预期；锁定目标、坏图片、无效 XML 和 500 页样本写入临时 PDF 期间点击取消均保留旧目标，无临时文件残留。128 像素宽 JPEG 左裁 16 后嵌入宽 112，原图哈希不变，子节点保留；仅导入图片得到 1 页，源目录已有 `0001.jpg` 未变。未模拟断电、磁盘耗尽、并发替换、按住 Shift 或不同权限的加密输入。
- Debug、Release x86 均为 0 错误、8 个既有警告。F01～F04 分别复跑 29、13、18、20 例通过。`powershell -NoProfile -ExecutionPolicy Bypass -File Tests/ReleaseNavigation.ps1` 从独立 Release 副本无参数启动，分组内 12 项导航逐项选中、关闭退出码 0。临时宿主另核对初始空白、9 个托管页、2 个 WPF 页及关于占位，F11、F12、T5.7 缺口不变。

**F06 复验与接入说明**

- `MainWindow` 通过文档下拉框切换独立的 `LegacyPageHost` 与 `EditorControl`。第二实例、编辑器打开命令、最近文件和编辑器内文件拖放共用打开入口；书签导入仍作用于当前文档。按完整路径忽略大小写定位。关闭单份文档时解绑加载回调，渲染结束后释放控件。未修改 `App/Processor/`。
- 构建 Release x86，关闭其他实例，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 EditorDocumentTests`。真实第二实例转发 A/B、B/A、重复和大小写不同的路径。A 为 12 页、3 个书签，B 为 2 页、无书签。逐份核对路径、阅读器文件及页数、书签数，验证 A 第 4 页、125% 缩放、编辑、拒绝关闭、切换、撤销与修改标志隔离。实际保存框分别另存新文件，关闭后反序重开，页数、修改后标题和原件哈希符合预期。另测放弃单份修改、500 页文件加载中切换并关闭，原两份仍正确。
- Debug、Release x86 均为 0 错误、8 个既有警告。`Tests/ReleaseNavigation.ps1` 独立副本启动，12 项导航与退出码 0 通过。未实测鼠标拖放、最近文件菜单和最小化恢复；默认内容、完整切换通知和关于占位仍待 F11、F12、T5.7。已有目标覆盖、失败后保存状态归 F07，单份关闭的保存选项和整窗退出归 F08。

**F07 复验与接入说明**

- `App/Services/DocumentSave.cs` 调用 F01，核对源文件、其他编辑器路径及阅读器 PDF、探查器当前和待加载路径。已有目标单独确认；编辑器写回源还须勾选覆盖。按源目录、文档属性替代符和 PDF 扩展名解析最终路径。确认后和提交前重验。目标目录创建独占临时文件，复读检查结构、页数与逐页内容流，再用 `File.Move` 新建或 `File.Replace` 替换。未改 `App/Processor/` 或配置格式。
- `SavePdfForm` 收集参数与书签副本，`SaveDocumentCommand` 后台生成和验证，界面线程提交成功后才更新 `LastSavedPdfPath`、历史及清除修改标记。临时输出消息不进入界面成功日志。探查器拒绝覆盖立即返回；原位替换失败时用校验过的副本继续编辑，重试成功换文档或释放时清理。若副本无法重新载入，提示恢复路径并保留文件。
- 修复前在 `fbb5fcb` 用临时 A 修改作者为 `Edited`，系统保存框同意覆盖、应用确认选否，原件哈希不变，但重新载入后作者回到 `A`，未保存的修改丢失。修复后实际保存框选原件并拒绝，作者仍为 `Edited`。锁定原件使替换失败，原件哈希不变，随后另存 `retry.pdf` 复读为 12 页、作者 `Edited`；解锁后另测同意原位保存成功。该风险与 P0-06 分开记录。
- 构建 Release x86，关闭其他实例，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 SaveDocumentTests`。驱动真实编辑器保存框、浏览框和探查器系统保存框，应用确认由测试对话框服务记录并应答。手填、`<作者>` 和浏览均命中已有目标；拒绝、锁定、取消保留文件和修改；检查未勾选同源、原位拒绝、锁定及同意、跨编辑器和探查器双向冲突、成功日志与清理。12 页文档另存后由第二实例转发 5 页 D，默认目标为空，D 另存后前一输出仍为 12 页。
- Debug、Release x86 均 0 错误、8 个既有警告。F01～F06 回归通过，含 S09 另存关闭重开；`Tests/ReleaseNavigation.ps1` 独立启动、12 项导航、退出码 0 通过。默认入口、完整切换通知、关于占位仍待 F11、F12、T5.7。未模拟断电、磁盘耗尽、外部并发替换、加密输入和恢复副本也打不开的情形。探查器 `IsDirty`、切换文件前提示和关窗等待仍待 F08。调试原版系统覆盖框自动化期间，测试宿主强制超时退出时出现过 `MuPDF.Document.Finalize` 访问冲突；正常完成的复验未见，F09 另核退出路径。

**F08 复验与接入说明**

- 构建 Release x86，关闭其他实例，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 CloseTests`。在独立副本生成临时 PDF。`Tests/ReleaseClose.cs` 用 UI Automation 驱动独立 `PDFPatcher.exe` 和真实三选一提示，`Tests/CloseTests.cs` 用 WPF 宿主、真实保存框和可记录应答的对话框服务补测各分支。
- **P0-07：** 独立 Release 由第二实例转发 12 页 `release.pdf`，插入书签，切到提取页关窗，提示包含原文件名；取消退出后可继续提取。宿主另测两份编辑器及探查器共存、单份关闭取消、取消保存框、锁定目标保存失败、保存后仅关闭当前文档、先放弃再取消后仍保留修改。编辑器正在保存时关窗请求取消，窗口和修改保留，未留下输出或临时文件。
- **P0-08：** 输入 `1-12` 重复 180 次，用分号分隔。独立 Release 检测到开始写入即关窗，选择等待，随后放弃隐藏编辑器的修改；退出码 0，源文件哈希不变，180 份成品全部可重开、各 12 页，无暂存目录。宿主在首份正式输出出现后重复关窗，等待或请求取消，任务结束后才询问隐藏文档；另测放弃退出。等待得到 180 份，最后一轮取消保留 24 份（数量随时序变化），逐份检查无结构修复且 12 页均有内容流。
- **探查器补测：** 修复前 F07 Release 修改 A 的作者后 `IsDirty=False`，打开 B 无提示即切换。修复后原值不触发提示；编辑、添加 Subject、删除 Author 分别触发修改标记。换文档取消、同源替换失败均保留修改；另存后打开 B，复读副本作者为 `Edited`。新增后切走关窗可取消，放弃换文档后原件哈希不变；删除后取消切换，最终从隐藏页保存并退出，复读副本已无 Author。
- `App/Views/MainWindow.Closing.cs` 拦截重复关闭和新操作，异步等待 WPF、旧主窗体、页面私有加载任务以及保存提交回调。不可取消的加载等待完成。逐份处理修改后停止渲染，整窗退出时才保存窗口配置并释放托管页。未改 `App/Processor/`、第三方库和配置格式。
- Debug、Release x86 均 0 错误、8 个既有警告。F01～F07 回归通过；`Tests/ReleaseNavigation.ps1` 独立启动、12 项导航、退出码 0 通过。未验证断电、强制终止或系统关机。最近文件退出异常、页面任务重入、默认打开入口、完整切换通知、取消后进度填满、关于占位分别留给 F09、F10、F11、F12、F14、T5.7。

**F09 复验与接入说明**

- 修复前 `1d409fb`、`2e73c2d` 独立 Release 均复现：修改 PDF 页直接退出、展开再收起为 0；选择最近的 A 后列表 0→1，空闲后正常关窗返回 `0xC000041D`。后者 PID 29316 的两条应用程序事件 1000 依次为 `0xC0020001`、`0xC000041D`。
- 在临时副本用 x86 DbgEng 跟踪关窗，首个异常为 `0xC0020001`（参数 `0x8007042B`），同线程随后出现二次机会异常 `0xC000041D`。原生栈可见 `CoWaitForMultipleHandles` → `PeekMessageW` → 用户回调 → `USER32` 钩子 → CLR → `RaiseException`。另在 F07 临时构建记录 `ToolStripManager.ModalMenuFilter` 状态：提前 `Hide()` 的关闭原因为 `AppFocusChange`，加载完成、关窗、调度器退出及页面释放时 `isHooked` 仍为真、句柄非零。只移除该调用后为 `ItemClicked`，加载完成前已解除钩子、句柄归零，退出码 0。调试和反射代码未进入产品。
- 修改 PDF、合并、信息导入导出和探查器交由 WinForms 正常关闭最近文件菜单。未改变文件处理算法或吞掉异常。该结论限于最近文件菜单路径，不能据此认定 F07 测试宿主超时退出时的 MuPDF 终结器异常已解决。
- 构建 Release x86，关闭其他实例，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 RecentExitTests`。用独立临时配置和 12 页 A，记录进程、行数、退出码及新增事件 1000、1026。最终复验修改 PDF 页直接退出、展开收起各两次均 0→0；UI Automation 调用、鼠标消息点击各两次均 0→1。合并和信息导入导出各 0→1，探查器 0→3。11 次正常关窗退出码均为 0，未发现对应新增故障事件，A 的 SHA-256 不变。
- Debug、Release x86 均 0 错误、8 个既有警告。`CloseTests`、`SaveDocumentTests`、`EditorDocumentTests`、`MergeDocumentTests` 通过；独立拆分 180 份后退出码 0，宿主取消一轮保留 15 份均可重开。`Tests/ReleaseNavigation.ps1` 独立启动、12 项导航及退出码 0 通过。任务重入、默认入口、切换通知和关于占位仍待 F10、F11、F12、T5.7。

**F10 复验与接入说明**

- 修复前 `9fd8469`：修改 PDF、合并、信息导入导出三页各先放 1 行，展开最近文件菜单，再开始添加 12 份临时 PDF。加载中调用真实菜单项的 `PerformClick()`，三页均抛出 `InvalidOperationException`。修改 PDF 和信息导入导出在第二次请求前勾选自动清空，异常时已有行从 1 变 0，最终只有 12 行；合并页保留 13 行。
- `MainForm.IsTaskBusy` 经 `IShellBridge` 查询 WPF 任务、旧主窗体工作器、各页加载和文档忙状态。三页在 `App/Common/FileListHelper.cs` 共用添加流程，先检查再排序、清空或启动，逐个投递到界面线程，保留密码框行为。加载期间禁用导航、页面和通用操作，取消在文件之间生效，完成回调释放占用。重命名页也接入取消。第二实例在文件任务中转发的路径排队，任务结束后交给 F06 编辑器打开。
- 构建 Release x86，关闭其他实例，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 TaskExclusionTests`。三页逐一触发最近菜单、添加按钮、打开命令、处理入口和列表拖放回调；重复请求未清空或追加，原行和新增 12 行路径全部匹配。另测跨页、`OperationRunner`、旧主窗体任务互斥，取消及注入 `IOException` 后可重试到 14 行。验证重命名页取消、真实第二实例延后打开、加载中关窗请求取消。拖放测试使用文件数据对象驱动列表事件，未覆盖资源管理器真实拖动。
- Debug、Release x86 均 0 错误、8 个既有警告。F01～F09 回归通过：路径预检 29 例，独立 Release 拆分 180 份后退出码 0，宿主取消一轮保留 24 份均可读，最近文件 11 次退出码均为 0 且无新增对应故障事件。`Tests/ReleaseNavigation.ps1` 独立启动、12 项导航、退出码 0 通过。默认入口、切换通知、取消后进度和关于占位分别待 F11、F12、F14、T5.7；未实测 MODI 识别、加密文件密码框或强制中断单个文件读取。未改处理算法、依赖或配置格式。

**F11 复验与接入说明**

- `App/App.xaml.cs` 保留原互斥体和窗口标题，按发送进程的工作目录展开路径；首次并发启动时最多等待 3 秒查找主窗口。`App/Common/FormHelper.cs` 转发消息的 BSTR 改用匹配的 `FreeBSTR` 释放。首次参数、已有实例转发及窗口 PDF 拖放走 `OpenFileInEditor`，保留 F06 的重复定位和 F10 的忙时排队。未改处理算法、配置格式或第三方库。
- **S01：** 关闭其他实例，构建 Release x86，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 StartupTests`。独立 Release 无参数启动默认选中书签编辑器，显示“未打开文档”；WPF 宿主点击顶部“打开文件”，通过真实文件框打开 `临时 测试/样本 A.pdf`。独立进程另外验证中文空格相对路径、大小写扩展名、多文件混入缺失路径后按 A、C、B 顺序打开。目录、非法路径、缺失文件和不支持的扩展名未创建文档。损坏 PDF 经窗口拖入后显示错误，替换为有效副本可原路径重试；该例会输出 MuPDF 格式错误及修复警告。
- **S14：** 独立 Release 普通、最大化、从普通最小化、从最大化最小化四种状态各测无参数、单文件、多文件转发，检查子进程退出码 0、原窗口前台句柄、恢复状态及当前路径。另测无效输入、不同工作目录转发相对路径、近同时启动两个进程后同一窗口保留两份文件，均通过。
- **S13：** `StartupTests` 驱动窗口和页面拖放事件，检查多文件、重复定位、无效文件和页面优先处理。另运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ExplorerDropTests`，需可交互且工作区宽度至少 1700 像素的桌面，运行时不要操作鼠标。实测从专用资源管理器窗口拖临时 PDF 到主窗口顶部空白区，编辑器选中该文件；拖到提取页源文件框后路径正确；两份拖入重命名页显示两行，鼠标拖动文件名列后行顺序交换。原件哈希核对通过，退出码 0。未覆盖所有托管页或跨屏 DPI。
- Debug、Release x86 均 0 错误、8 个既有警告。F01～F10 回归通过，含独立拆分 180 份后退出、最近文件 11 次正常退出、任务中转发及多文档隔离。`Tests/ReleaseNavigation.ps1` 新增默认编辑器断言，12 项导航和退出码 0 通过。S02 完整通知待 F12，关于页占位至 T5.7。

**F12 复验与接入说明**

- 关闭其他实例，构建 Release x86，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 NavigationTests`。同一测试在 F11 副本复现：打开 12 页 A，将书签字号改为 19 后仍为 9；开搜索窗切至提取页，`Deselected` 为 0、搜索窗可见、源为空、状态栏仍显示 A，探查器 `Filter` 为空。修复后字号 19，离开 1 次、搜索窗关闭、源为 A、状态为“就绪”，打开框沿用旧版 PDF/XML 过滤器和 PDF 默认扩展名。
- **S02：** `App/Views/MainWindow.xaml.cs` 的 `ActivatePage` 统一导航与文档切换。测试宿主两轮逐项切换 12 项，核对旧托管页先离开、当前页变更事件一次、活动控件、默认按钮及打开和重置可用性。WPF 页与关于占位对应的旧控件为 `null`。切换文档后再次选择同一项无额外通知。反复开搜索窗、切页后无残留订阅；隐藏编辑器路径通知和隐藏页状态消息均未覆盖活动状态。阅读器选项实窗再改字号为 15，两份打开的文档均生效。
- 只把存在的单个 PDF 传给空的源文件框或空探查器，不向批量列表自动加文件，不替换编辑器文档。实测保留提取页已选 B、输出 `keep.pdf` 和自动书签页已选 A。提取页拒绝重置保留原模型，确认后更换模型；自动书签和 OCR 页实际打开框均可选文件。托管转换页直接调用按键处理方法，回车和 `Ctrl+S` 各触发一次默认按钮并报缺少源文件，`Ctrl+D` 打开文件框并选中 B。未用物理键盘遍历所有焦点组合，统一 `Ctrl+O` 仍归 T5.5；未验证 MODI 识别。
- **S08～S10：** `EditorDocumentTests` 验证 A 的 3 个书签、第 4 页、125% 缩放、两份另存及重开后 `SavedTitle`；`NavigationTests` 通过顶部打开框在探查器加载 A，结构树 3 个根节点。`ExplorerDropTests` 先验证提取页继承首份 PDF，再从资源管理器拖入另一份并核对路径变更，重命名行交换通过。
- Debug、Release x86 均 0 错误、8 个既有警告。F01～F11 回归通过，含 `StartupTests` 的 S01 真实打开框、保存和退出保护、任务互斥及最近文件正常退出。`powershell -NoProfile -ExecutionPolicy Bypass -File Tests/ReleaseNavigation.ps1` 独立启动默认编辑器、12 项导航、退出码 0 通过。关于页占位至 T5.7，取消进度待 F14。未改处理算法、配置格式及第三方库。

**F13 复验与接入说明**

- 在 F12 的 Release 副本复测 12 页 A：`abc` 导出全部 12 页；`90-95`、`1-3` 同时排除 `1-3` 已由 F03 阻止提交，但均已创建输出目录，在校验临时结果时才报错。第 1.4 节保留历史审查结果。
- `App/Services/ExtractPageBatch.cs` 在接受整批任务之前按文件检查页码。范围模式整栏留空选全部；分号之间不允许空组。各端点须落在每份输入的有效正负页码范围内，部分越界也拒绝，不再静默裁剪。按书签和固定页数拆分仍忽略提取范围框。三种模式均按实际分组核算排除后的页数，空组阻止整批写入。保留原处理算法、F03 隔离输出和提交校验。
- 关闭其他实例，构建 Release x86，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ExtractPageTests`。临时样本 44 例通过（原 18、新增 26）。非法文本、混合坏项、空组、非法排除、书签第二章或固定页数尾组全部排除、第二份 2 页 B 越界或排除后为空，均无输出目录。第二组为空时已有第一份目标未弹覆盖框、哈希不变。合法倒序、负页码、中英文分号和部分排除逐页核对内容流。S03 的 A 提取 `1-3` 成功日志及 C 表单 `Entry2`、`Entry3` 值和位置通过。
- Debug、Release x86 均 0 错误、8 个既有警告。`BatchPathPreflight.ps1` 29 例、`StartupTests`（S01）、`NavigationTests`（S02）、`CloseTests`、`TaskExclusionTests`、`ReleaseNavigation.ps1` 均通过。独立 Release 完成 180 份后退出码 0，导航 12/12；宿主取消保留 19 份可读输出，进度显示待 F14 专项验证。

**F14 复验与接入说明**

- F13 Release 副本复现：临时 12 页 PDF 拆分 180 组 `1-12`，取消后保留 11 份，界面仍为 `2160/2160`、就绪。F14 的 `CloseTests` 最终一轮等待完成为 `180/180`，取消后当前和整批均为 `8/180`，状态为“已取消：成功 8，跳过 0”。逐份复读 12 页并检查内容流；取消时机影响数量，断言按实际文件数比对。独立 Release 等待写完 180 份后退出码 0。
- `ShellEventArgs` 统一解释两种后台任务的进度和异常。当前进度按处理阶段报告，拆分和逐页转换进入校验提交阶段后按本文件的目标数计数。整批进度为成功及跳过的项数 / 计划项数，失败和取消不补齐。批处理按正式提交的目标报告成功，旧处理页按输入项计，列表加载按添加或跳过计；编辑器由界面提交回调报告保存结果。`App/Services/LegacyOperation.cs` 通过 `Tracker.MessageObserver` 逐项观察旧 `Worker` 结束消息，缺少成功或跳过证据时按失败处理。旧消息文案变化时须同步核对适配及测试。未改 `App/Processor/`；本机仍缺 MODI，未验证 OCR 正向识别及写回。
- 关闭其他实例，构建 Release x86，运行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ExtractPageTests`，依次替换套件名复测。`ExtractPageTests` 47 例，含两份源文件各两组（当前 2/2、整批 4/4）、全部和部分跳过、提交第一份后取消及重试、第二份锁定导致部分失败、首份锁定失败。`RenamePageTests` 13 例、`RenderImageTests` 20 例、`MergeDocumentTests` 24 例均通过，核对状态及实际输出。`TaskExclusionTests` 通过：托管信息导出锁定一个旧目标，旧处理器内部捕获异常，单文件显示失败，批量显示部分失败（12/13），旧内容保留。启动后立即点击取消产生 0 份 XML，重试 13 份均可解析。三页添加文件和 WPF 重命名加载的取消、重试及延后转发通过。
- Debug、Release x86 均 0 错误、8 个既有警告。`BatchPathPreflight.ps1` 29 例、`StartupTests`（S01）、`NavigationTests`（S02）、`EditorDocumentTests`、`SaveDocumentTests`、`CloseTests`、`RecentExitTests`、`ExplorerDropTests` 和 `ReleaseNavigation.ps1` 均通过，独立导航 12/12、退出码 0。S11 采用实际 WPF 按钮事件和托管页后台任务，关窗取消另由 F08 路径触发。第 1.4 节保留历史审查结果。

**F15 复验与接入说明**

- F14 临时副本实测：提取 B 的 `1-2` 页，转换第 `1` 页，均成功，退出后 `导出图像设置.导出路径` 为 `1-2`。F04 已隔离转换任务，F15 删除提取页错误的完成回调，后台使用独立选项副本。两页恢复各自路径，转换目标以 `.pdf` 结尾时恢复合并模式；范围按原序列化约定仅供当次使用，不尝试猜测旧版已写错的路径。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ConfigurationTests`：独立进程测试 B 和副本 C。单文件提取 2 张、转换 1 张，多文件分别提取第 2 页和转换第 1 页，各子目录 1 张，图片可解码，源哈希不变。每轮退出检查 JSON、重启检查两页目标和空范围。提取页立即取消、同名文件阻挡建目录时保留启动时填写的目录；转换页预检前取消、逐页模式误填 PDF 时保留上次通过预检的目录。失败均有提示，阻挡文件内容未变。
- S12：用 `baseline/` 的 `05a05fa` 独立副本启动退出生成配置，再用完整 Release 副本连续启动退出两次，逐项比较 19 个顶层值均无差异。另测定制窗口 `(64,48,1100,720)`、最大化各两轮，最近文件、检查间隔及两页设置保留。禁用保存、只读、独占锁定原文件哈希不变；无法备份时提示并禁止退出写回。截断、`null`、空文件、`{}`、尾随垃圾五例提示备份位置，`AppConfig.json.<唯一标识>.bak` 与原件哈希一致，再写入默认配置。保存采用同目录临时文件后替换或移动；断电、并发替换及跨屏未测。
- Debug、Release x86 各 0 错误、8 个既有警告。`RenderImageTests`、`MergeDocumentTests`、`StartupTests`、`NavigationTests`、`TaskExclusionTests`、`CloseTests`、`RecentExitTests`、`ReleaseNavigation.ps1` 均通过。等待 180 份完成，取消一轮 4/180 与实际可读文件一致；独立导航 12/12，退出码 0。

</details>

<a id="f16-evidence"></a>

**F16 独立验收（2026-12-30，记录 `3be5104`）**

结论：第 2.6 节两组要求均通过，**恢复 T2.4**。本次仅验收迁移前的开发构建。Windows 11、跨屏 DPI、MODI 正向识别、签名及正式发行包仍待测，稳定版继续暂缓。

- Windows 10 家庭中文版 22H2 x64（10.0.19045），SDK 10.0.405，`git archive --format=zip` 导出 `e489304`（代码 `803567c`），UTF-8 解压到空目录，按 0.2 节还原及编译。系统 tar 解包曾误解码两个中文文件名，改用 ZIP 后授权协议及更新历史齐全。net48 x86 Debug、Release 各 0 错误、8 个既有警告。Release `PDFPatcher.exe` 程序集版本 1.1.0.0，文件版本 1.1.0.4657，1,923,584 字节。
- **文档 1.4 版核验注：** `3be5104` 原记为 SHA-256 的 `F5AD930762F97D5A83ADC9C8F52CAB39D6036AEBB333D627` 只有 48 位十六进制，不能用于核验原二进制身份。未找到可核实的完整值，保留原值和当时的场景证据；不能用重建产物或当前 Release 的摘要补写。后续独立复跑须另记被测提交和完整摘要。
- 关闭其他实例。在独立源码目录依次运行 `Tests/BatchPathPreflight.ps1`、`Tests/RunPageTests.ps1` 注册的全部 13 个套件（每次一个套件名）、`Tests/ReleaseNavigation.ps1`，均退出 0。另用临时宿主执行 S05，单独执行 S12 旧版对照。样本按 1.4 节在隔离目录重建，套件另用副本、同名书签、损坏文件及 500 页长文档。无真实原件。
- 补跑 F02～F08：用测试脚本临时副本在清理前枚举目录中全部 PDF，记录相对路径、长度和 SHA-256，用 x86 iTextSharp 逐份检查未重建、页数大于零、逐页内容流非空。按套件顺序分别复读 37、52、4、16、5、6、374 份，共 494 份（包括源、旧目标与成品）。冲突前后哈希、预期页数、书签与字段另由各套件断言。日志与清单仅存在测试机临时目录。

| 专项 | 实测结果（均通过） |
|---|---|
| F01 预检 | 29 例，交叉、交换、重复、路径别名和目录冲突判定符合预期，目录清单和哈希未变。 |
| F02 重命名 | 13 例，预览标出两行，直接执行也阻止 A→B、B→C，C 未生成。复制、移动、排序编辑、跳过、覆盖、取消和锁定均符合预期。 |
| F03 提取 | 与 F13 共 47 例。交叉和派生目标冲突整批拦截，A/B 未变。编号、同名书签、多文件、旧目标取消和部分失败均通过。 |
| F04 转换 | 20 例。逐页误填 PDF、合并命中后续输入均提前阻止。拒绝、取消和锁定保留旧目标，确认覆盖生成 3 页。 |
| F05 合并 | 24 例。A+B→B、嵌套输入及分组冲突被拦截。独立输出、重复引用、图片裁剪正常，坏图、坏 XML 和取消写入未破坏旧文件。 |
| F06 隔离 | A/B 正反序转发、重复定位、撤销、500 页加载中切换关闭通过。逐份另存并重开，分别为 12 页 3 书签、2 页 0 书签。 |
| F07 保存 | 编辑器 13 次保存检查及探查器测试通过。D 未继承目标，手填、浏览和替代符均确认；跨文档禁止覆盖，拒绝、取消、锁定保留原件及修改，重试与原位保存成功。 |
| F08 关闭 | 独立 Release 隐藏编辑器取消退出仍可用；拆分开始写入后关窗，等待 180 份完成，退出 0。重复关窗、任务与未保存文档并存、单文档关闭、探查器增删改及失败重试通过。 |
| F09 最近文件 | 11 次独立进程退出 0，相关新增故障事件 0。普通与收起 0→0 行，选择后 0→1 行，探查器 0→3。 |
| F10 互斥 | 修改、合并、信息交换三页忙时按钮、菜单、拖入和命令未重入，列表保留。取消、异常后可重试，重命名忙时互斥及延后转发通过。 |
| F11 入口 | 首次无参、中文空格路径、多文件、无效输入、并发启动和窗口恢复通过，损坏 PDF 负例触发预期修复警告。见 S13、S14。 |
| F12 通知 | 搜索窗随离页关闭，离开一次，字号 9→19，再同步两文档到 15。保留已有 B 与 `keep.pdf`；打开、过滤、重置、默认按钮、快捷键和隐藏状态隔离通过。 |
| F13 页码 | 非法、越界、空组、空章节、空尾组和多文件短源阻止写入。留空、倒序、负页码及部分排除复读一致。 |
| F14 结果 | 正常拆分 180/180，两轮取消分别 2/180、6/180，两条进度均与可读文件数相符。托管导出取消 0 份，锁定一份显示部分失败 12/13，重试 13 份 XML 可解析。 |
| F15 配置 | `ConfigurationTests` 两页各单份成功 1、多份成功 2、取消及失败成功数 0。退出 JSON 和重启界面路径独立；禁用、只读、锁定、五类损坏及备份哈希通过。 |

| 冒烟 | 实测结果（均通过） |
|---|---|
| S01 启动 | 独立 Release 默认选中书签编辑器，打开按钮可用；真实文件框选入 A，空闲退出 0。 |
| S02 导航 | 独立导航 12/12，宿主两轮逐页检查离开、选中及活动按钮，文档切换无重复通知。关于按计划占位。 |
| S03 提取 | A 前 3 页和成功日志一致，三种拆分、排除、多文件正确；C 的 Entry2/3 值保留，位置移至 1/2 页。 |
| S04 合并 | A+B 共 14 页，逐页内容流顺序一致。 |
| S05 修改 | 临时宿主在修改页添加 A，点击设置并勾选“删除导航书签”，关闭设置后执行到新文件。输出 2,533 字节，书签已移除，12 页内容流逐页一致，源哈希未变。 |
| S06 提取图片 | B 选 1-2，导出 2 张可解码图片。 |
| S07 转换图片 | A 输出 12 张图片，多文件 JPEG、TIFF 及 A+B 各前两页合成 4 页图片 PDF 可读，覆盖确认见 F04。 |
| S08 阅读 | A 书签 3 个，翻至第 4 页，缩放 125%。 |
| S09 编辑 | 首书签改为 `SavedTitle`，另存后清除修改标志，切换、关闭并重开标题仍正确。 |
| S10 探查器 | 真实打开框选 A，状态路径一致，结构树 3 个根节点。 |
| S11 取消 | WPF 与托管任务均有取消日志，未强制补足进度，可重试，计数见 F14。 |
| S12 配置 | `05a05fa` 副本生成配置后用独立 Release 连续两轮启动退出，19 个顶层值各 0 差异。定制、最大化各两轮，最近文件及操作后设置保留。 |
| S13 拖放 | 真实资源管理器拖至窗口打开 PDF、拖至提取源框改选、拖两份至重命名列表并鼠标交换行顺序，结果均已核对。 |
| S14 转发 | 第二实例无参、单份及多份均转发并退出，普通、最大化、最小化后恢复激活，原实例路径及文档顺序正确。 |

<a id="later-tasks"></a>

### 11.4 后续迁移任务

| 任务 | 内容 | 状态 | 日期 / 提交 | 实测结果与遗留项 |
|---|---|---|---|---|
| T2.4 | 转换页面为图片 | 通过 | 2026-12-30 / `4836438` | S01、S02、S07、F04、F15，转换 28 例及旧版对照见表后 |
| T2.5 | 提取图片 | 通过 | 2026-12-30 / `4c3367e` | S01、S02、S06、F15，专项 17 例及旧版对照见表后 |
| T2.6 | 识别图片文本与写回 | 开发验收通过（存在延期项） | 2026-12-30 / `bcbe778` | 测试 `8e6a41b`，[独立结论第 21 节](OCR验证/产品验收/本机验收记录.md)；V01～V06 按 11.5 节复核，D 暂缓 |
| T2.7 | 修改 PDF 文档 | 完整验收通过 | 2026-12-30 / `dd625cf` | 本任务范围 S01、S02、S05、F09、F10、31 例执行及旧版对照见表后 |
| T2.8 | 自动生成书签 | 完整验收通过 | 2026-12-30 / `fabb54e`、`77f68f5` | 首行限定修复、34 次执行、旧版对照、复读及关窗见表后 |
| T2.9 | 导出/导入信息文件 | 完整验收通过 | 2026-12-30 / `f0fb946`、`c9bb558` | 59 次执行、三种编码、F10、末页分组及逐页复读见表后 |
| T2.10 | 合并文件 | 完整验收通过 | 2026-12-31 / `84f5d0e`、`53d02a4`、`04e9293`、`04bfae5` | WPF 接入、书签及 JPEG 修复、60 次专项和回归见表后 |
| T3.1 | 编辑器视图接口与适配 | 完整验收通过 | 2026-12-31 / `8c0fb0c` | [命令清单](T3.1-编辑器命令清单.md)及原验收见表后；保存与关闭复验见 `8dc7711` |
| T3.2 | WPF 阅读器 | 完整验收通过 | 2026-12-31 / `a467112` | 独立窗口三向坐标、150% 位图、旋转与 20 轮释放，主程序 S08 见表后 |
| T3.3 | WPF 书签树 | 完整验收通过 | 2026-12-31 / `fac2d26` | 撤销保存点 `0596ec3`，独立窗口 608 节点、六轮虚拟化及主程序 S08、S09 见表后 |
| T3.4 | 编辑器主页面 | 开发验收通过 | 2026-12-31 / `5f64e9e` | 标签修复 `8dc7711`，主窗口联动、离线识别、保存与关闭见本节末 |
| T3.5 | 结构探查器 | 开发验收通过 | 2026-12-31 / `e670810` | 方案 B，XML 服务 `55aff46`、模型层 `6e6e053`、文字命令 `bc2995b`，ToUnicode 映射表后置 |
| T4.1 | 密码框与对话框服务 | 开发验收通过 | 2026-12-31 / `244623c`、`37006cd`、`f3c2fe3` | WPF 密码框、通用提示、缓存/重试/取消及 MuPDF 资源释放通过；四入口专项与相关回归通过 |
| T4.2 | 输入、搜索与条件窗口 | 开发验收通过 | 2026-12-31 / `d5481fb` | [八个入口](#bookmark-input)、输入边界、搜索撤销、A/B 隔离、规则与字体替换复验 |
| T4.3 | 浮动面板 | 开发验收通过 | 2026-12-31 / `9ca4d36` | [四窗迁移、实拖及回归](#editor-tools)通过；跨屏 DPI 可选，未实测 |
| T4.4 | 其余窗口与控件 | 开发验收通过，局部已复验 | 2026-12-31 / `fdbf411` | [原记录](#remaining-dialogs)；导出窗口状态及旧命令复验见[T4.5](#cleanup-review) |
| T4.5 | 清理前依赖与兼容性评审 | 复审通过 | 2026-12-31 / `c08ca6c` | [依赖清单、授权和复验](#cleanup-review) |
| T4.6 | 清理 WinForms | 开发验收通过 | 2026-12-31 / `ee895fd` | [独立构建、清理前后对照](#cleanup-done)，回退 `c08ca6c` |
| T5.1 | 设置页与主题 | 开发验收通过 | 2027-01-01 / `c7242e6` | [预览、重启、对比度与浮窗复验](#app-theme) |
| T5.2 | 图标 | 开发验收通过（存在延期项） | 2027-01-01 / `c8790fc` | [Windows 10 两主题通过，Windows 11 发行前补验](#icons-review) |
| T5.3 | 布局与字号 | 开发验收通过 | 2027-01-01 / `0ca0add` | [最小窗口与最大化各 12 项、焦点、长路径](#page-layout) |
| T5.4 | 空状态 | 开发验收通过 | 2027-01-01 / `39e33e2` | [四列表、五源文件框、编辑器及探查器](#empty-hints) |
| T5.5 | 拖放完善与快捷键 | 开发验收通过 | 2027-01-01 / `8124db1` | [S11、S13、Ctrl+O、Esc 与忙时保护](#drop-keys) |
| T5.6 | 全屏 | 开发验收通过 | 2027-01-01 / `09d83c3` | [边界、恢复、焦点、转发、重启；显示器切换可选未测](#fullscreen-check) |
| T5.7 | 主页、关于与更新 | 开发验收通过 | 2027-01-01 / `9faea8b` | [默认主页、导航、最近记录、关于资源及离线受控更新](#home-update) |

<details>
<summary>展开 T2.4～T2.10 各页实施、故障及复验记录（T2.6 专项详见 11.5 节）</summary>

**T2.4 转换页面为图片（2026-12-30）**

- `RenderImagePage`、`RenderImageViewModel` 接入外壳打开、默认动作、重置、路径传递及 `OperationRunner`。沿用 `RenderImageBatch` 整批预检、隔离、校验提交与日志筛选。保留旧 `RenderImageControl`、`MainForm` 旧分支和选项；未改 `Processor/`。T4.5 核查 `FolderBrowserDialog`、`MainForm.IsTaskBusy`、`IResettableControl`、`IDocumentSource`、旧命令桥及批处理中的 WinForms 产品信息。文件名示例随格式显示 `.png`、`.jpg` 或 `.tif`。
- Windows 10，按 0.2 节编译 Debug、Release x86 各 0 错误、8 个既有警告。以 `Tests/RunPageTests.ps1` 依次运行 `RenderImageTests`、`NavigationTests`、`ConfigurationTests`、`CloseTests`、`TaskExclusionTests`、`StartupTests`，另跑 `Tests/ReleaseNavigation.ps1`，均退出 0。均使用临时副本。S01 默认编辑器及真实打开框通过，S02 两轮通知及独立导航 12/12 正常退出；损坏 PDF 负例出现预期修复警告。
- S07、F04：原 20 例及新增 8 例通过。A 留空输出 12 张，A+B 各前两页分别输出 JPEG 或合成 4 页 PDF，单页 TIFF 可读。逐页误填 PDF、后续输入冲突、越界路径掩码、重复名均阻止写入。覆盖、拒绝、取消、锁定和第二张失败保留原件及应保留的旧输出，日志和磁盘无临时残留。第 2 页 `图片000`、144 DPI、顺时针 90° 得 `图片002.png` 1684×1190；固定宽 300、0.5 倍、表单批注显隐、红块彩色与灰度取样、双向翻转位置、文件名预览均通过。
- 旧版对照：在测试副本清理前保留 A、B 及输出，用 `05a05fa` 独立副本的 x86 临时宿主调用 `Worker.RenderPages`，默认彩色及上述旋转灰度共 13 张 PNG 逐字节相同。另用一个零边距文档依次调用 `RenderPagesToPdf`，两份各取 1-2 页，与新页输出逐页比较内容流及图片原始流，4 页一致。新 PDF 未重建、无书签和表单，Creator 为测试宿主 `RenderImageTests 0.0.0.0`，未据此验收发行元数据。
- F15：合并到目录后重载实际 `.pdf` 路径与合并勾选，单文件历史去重、多文件不追加。两页单份、多份、取消、失败、退出 JSON 及重启路径独立。空源传递、保留已有输入、浏览自动目录、重置与空源默认命令通过。重复执行后关窗等待合并 12 页完成，再提示隐藏文档。转换源框以 WPF 路由事件验双文件拖入，未改目标、未额外打开编辑器。真实鼠标拖入该页、目录对话框操作、物理键盘焦点组合和跨屏 DPI 尚待补测。

**T2.5 提取图片（2026-12-30）**

- `ExtractImagePage`、`ExtractImageViewModel` 接入外壳打开、默认动作、重置、源路径传递及 `OperationRunner`。单份记录历史，多份按源文件名分目录。启动时写回填写的 `ImageExtracter.OutputPath`，页码只在当前会话保留，后台逐份使用 `CopyForWorker()`。保留旧 `ExtractImageControl`、`MainForm` 分支和选项，不改 `Processor/`。T4.5 复核 `FolderBrowserDialog`、`MainForm.IsTaskBusy`、`IResettableControl`、`IDocumentSource`、旧命令和 `FileHelper.CheckOverwrite`。
- `ExtractImageBatch` 先展开替代符、检查页码生成的文件名和各输入的工作目录，让原 `Worker.ExtractImages` 在独立临时目录内合并和重命名。依赖“成功提取图片文件”结束消息；报错或未完成时停止。整批暂存后用现有 FreeImage 解码校验（原始 `.dat` 只检查非空），预检实际路径，逐张确认覆盖并替换或移动。整批按图片计数，全部无图时按源文件报告跳过。与原来直接写入相比，需要容纳整批图片的临时磁盘空间，取消或失败可能留下空目录。
- Windows 10，按 0.2 节编译 Debug、Release x86 均 0 错误、8 个既有警告。临时 Release 副本依次运行 `Tests/RunPageTests.ps1` 的 `ExtractImageTests`、`NavigationTests`、`ConfigurationTests`、`RenderImageTests`、`CloseTests`、`TaskExclusionTests`、`StartupTests`，另跑 `Tests/ReleaseNavigation.ps1`、`Tests/BatchPathPreflight.ps1`，全部退出 0。S01 真实打开框、S02 两轮通知和独立导航 12/12、预检 29 例通过。损坏 PDF 负例有预期修复警告。
- S06 专项 17 例：B 选 1-2 得两张可读 PNG，B+C 各选第 2 页得各自的 `图002.png`。同页两张 16×8 色条默认提取 2 张，启用批注增加一张 12×6 印章，关闭批注并合并得一张 16×16；垂直翻转像素、最小宽度 17 全部过滤、命名预览、倒数页与替代符通过。拒绝源文件作目录、越界掩码、重复名称和同名子目录。覆盖拒绝、取消、锁定、重试通过；锁定第二张时第一张已提交，旧文件不变，部分失败 1/2。源文件哈希不变，日志及磁盘无临时输出残留。
- 旧版对照：保留专项测试临时副本，在 `05a05fa` 独立目录用 x86 宿主调用 `Worker.ExtractImages`，按上述单份、多份、普通色条、批注、合并、翻转、倒数页参数比较。首次宿主未声明目标框架，批注三张内容相同但编号顺序不同；补齐与测试一致的 `TargetFramework(".NETFramework,Version=v4.8")` 后，在全新目录复跑，13 张 PNG 同名且逐字节一致。
- F15 两页单份、多份、取消、失败、重启 JSON 与界面路径独立，页码未持久化。导航传递、保留已有源、自动目录、重置、空源默认命令、双 PDF 路由拖入保留目标均通过。重复点击后关窗等待两张图片提交，再提示隐藏文档。真实鼠标拖入该页、目录选择操作、跨屏 DPI、特殊色域、掩模、JP2、加密输入及磁盘耗尽尚未专项实测。

**T2.7 修改 PDF 文档（2026-12-30）**

- 基线：`bcbe778` 的独立 Release 副本，临时宿主用本节 `ExtractPageTests.Sample` 的 12 页 A（作者 B）和 2 页 B（作者 C）。A 的 SHA-256 `EC18E30490C8A3C428F79BE2F43611C3EC8FAC55A6D2E6B39FB8EF0333FBDFF6`。直接调用 `Worker.PatchDocument`，`RemoveBookmarks=true`，仅在临时目录以 `suppressWarning=true` 模拟已确认。另存得到 12 页无书签，A 不变。原位保存 `copy.pdf` 后同目录预置的 `copy.tmp` 消失；A 输出 `<作者>.pdf` 后 B 从 2 页变为 12 页。
- `dd625cf`：导航 0 使用 `PatcherPage`，与重命名页复用 `PdfListPage` 的 XAML、排序、拖放、属性编辑、刷新编码、最近文件与添加互斥，各自持有独立列表和选项。`PatcherOptionsDialog` 覆盖纸张、阅读、清理、压缩、元数据、标签、范围旋转和字体，重置移到窗底；确定应用副本，取消或关窗不写回。旧“其它”页两个配置导入导出按钮无事件，不增加无效按钮。字体扫描、选择与字符转换改为 WPF 对话框及表格。旧信息交换页、合并页的 `Function.PatcherOptions` 通过外壳打开新设置。`AppContext.Patcher` 与 `Editor` 独立，不增加配置字段。
- `PatcherViewModel` 在界面线程复制表格顺序、修改设置和 `Importer`，通过 `OperationRunner` 执行 `PatchDocumentBatch`。单份沿用只读列表属性和统一设置；多份默认按旧优先级读取同名 XML、TXT，增加仅本页有效的取消导入选项。可识别的 OCR 导出、XML DTD、空缩进标记及错误格式拒绝。先按导入后属性展开模板，整批预检，阻止交叉覆盖、重复目标和覆盖编辑器或探查器打开的文档。普通目标沿用覆盖、跳过、取消，原位逐份单独询问；按本项输入与目标摘要复核。处理器只写同卷独占临时 PDF。提交前检查处理结果、错误消息、结构、页数、页面边界、内容流及未要求删除时的书签整体丢失，最后 `File.Move` 或 `File.Replace`。只在提交后计成功。
- 验证：Debug、Release x86 各 0 错误、8 个既有警告。Release 主程序 SHA-256 `EDD0AC995A8C5A528A26312461247DB6B08062FBB244D5A3DD8D0FB00B694B1B`。`powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 PatcherPageTests` 通过 31 次执行，另测 820×480、设置 8 页、重开、重置取消、字体扫描、配置重启、原位确认期间关窗取消及等待。S05 保留 12 页所有内容流并删除书签。另测同名 XML 优先、TXT、禁用导入、编辑后降序输出、纸张留白、旋转、页码标签、异常信息文件、反向页面边界与意外清空书签拒绝。跨行冲突未写入；锁定第二个目标保留旧目标且状态部分失败 1/2；原位拒绝、取消、锁定和确认后文件变化均未替换，确认成功保留无关 `A.tmp`。
- 同脚本使用 `baseline/`（`05a05fa`，EXE SHA-256 `26CF56FDE45AAEB990121B9B0F1DF8F21879701947034A3DC00C99DFCE4D73C5`）的独立副本运行 `PatcherComparison.cs`。取消或保留书签的 A、表单和图片共 4 份 29 页，页数、逐页内容流、顶层书签标题、常规元数据（排除修改时间）、表单字段及图片原始流一致。缺少基线时脚本明确警告未做对照。
- `ReleaseNavigation.ps1` 12/12、`BatchPathPreflight.ps1` 29 例、`RunPageTests.ps1` 全 19 套通过。F09 实际 11 个独立进程退出码 0、无对应异常事件，含修改页空闲、展开收起、调用及点击各两轮。F10 添加、重入、取消、错误恢复、已有行保护、转发通过；S13 实际资源管理器向修改和重命名页拖入两份并鼠标调序通过；另测隐藏编辑器目标保护。真组件 OCR 页面、关窗、6 页两轮独立渲染和 4 份文本复读通过。
- 边界：仅本任务入口通过，旧处理算法、依赖和配置格式未改。书签检查不能证明每个目标和嵌套节点语义相同。未覆盖所有字体映射、复杂 PDF、密码交互、外部并发竞争、断电及磁盘耗尽。旧程序配置、密码和覆盖提示仍依赖 WinForms，编辑器保存框仍用旧设置控件，按 T4.1、T4.4～T4.6 核查。T2.9 旧导入入口仍需单独实施安全保存。T2.6 的 V01～V06 不适用于 T2.7。

**T2.8 自动生成书签（2026-12-30）**

- `fabb54e`：导航 3 使用 `AutoBookmarkPage`、`AutoBookmarkViewModel`、`BookmarkRuleDialog`、`BookmarkFontsDialog`。四个选项页、五种条件及组合、规则顺序、复制粘贴、从 XML 选字体和字号、打开与默认命令、重置、历史和拖放已接入。选项、规则和过滤模板分别复制；预检与确认后设置 `AutoBookmarker`、`SourceFiles`、`BookmarkFile` 及单份历史。旧 `AutoBookmarkControl`、`AutoBookmark/` 保留，移除托管创建分支。旧密码、覆盖提示及编辑器仍依赖 WinForms，留给 T4.1、T4.5 核查。
- `AutoBookmarkBatch` 复用 `OcrBatch` 的 XML/TXT 路径展开、整批预检、覆盖确认、摘要复核、暂存和原子提交，不调用识别引擎。拒绝覆盖打开的书签、无有效书签、倒序或无效页码、无效正则及空坐标区间（`TextPositionFilter` 按严格不等式匹配）。通过 `OperationRunner` 调用原 `Worker.CreateBookmark`，隐藏暂存成功日志，复读页码及标题，提交后才计成功。旧处理器即使指定 `.txt` 也写 XML；选 TXT 时调用编辑器同用的 `OutlineManager.WriteSimpleBookmark` 和 `ImportSimpleBookmarks`，逐项核对标题、深度、顺序、页码和关联源路径。指令式标题或读回失真时拒绝替换，提示改用 XML。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 AutoBookmarkPageTests` 使用 `baseline/` 的 `05a05fa` 独立副本（EXE SHA-256 `26CF56FDE45AAEB990121B9B0F1DF8F21879701947034A3DC00C99DFCE4D73C5`）。`BookmarkComparison.cs` 临时生成六页 `标题 A.pdf`，字号依次为 24、18、18、18、24、16，正文 10。关闭文件名首页书签，开启坐标，阈值 13、20 和数字＋正则＋字号过滤分别得 6、2、3 个书签，三份 XML 根元素内部内容与旧版一致。TXT 复读为 Chapter（第 1 页）下含 Section（第 2 页）及同级 Appendix（第 5 页）。五种条件同时匹配仅移除 Section。编辑器实际打开 XML 和 TXT 后，两种目标均拒绝被覆盖。
- 27 次专项执行通过，另测 820×480、字体导入、DTD 拒绝、编辑取消、配置重启、关窗取消和等待。批量第二份锁定时部分失败 1/2，原目标未变，重试 2/2。`#缩进标记=` 和 `Trailing-` 作为文件名标题时 TXT 保留旧目标，XML 保留标题。源摘要未变。Debug、Release x86 各 0 错误、8 个既有警告，Release 主程序 SHA-256 `1F1BFBFBD83DE4E5A292EDF2E2C22F6F67995B5E5A1B2CAADD52A4D9A86AE2C2`。独立导航 12/12、S01/S02、资源管理器实拖两份 PDF 通过。最后恢复旧保存框三项过滤器前还通过路径 29 例、配置、任务互斥、退出、编辑器隔离、修改页和无组件 OCR 页回归。未覆盖全部字体、复杂版式、密码交互、规则鼠标拖排行和跨屏 DPI。
- **首行缺陷及授权：** `05a05fa` 的阈值 20 对照中，勾选和取消“将每页第一行文本作为标题”均仅得到第 1、5 页的两个标题。旧页面保存 `FirstLineAsTitle`，旧处理器未读取。`fabb54e` 暂时禁用该项，`9777d65` 登记暂停。用户批准第 2.1 节限定修复后，`77f68f5` 恢复勾选，启用时禁用最小字号输入，保留原值。处理层仅改 `AutoBookmarkCreator.cs`。按已有文本坐标，自动及横排从上往下、同高从左往右，指定纵排优先右列。保留同行合并，不跨行合并；调整后级别非正数、空文本及命中过滤的行跳过，取下一条有效行。文件名首页书签仍优先。旧配置中已启用此项的用户将开始得到首行结果。
- **复验通过：** `77f68f5` Debug、Release x86 各 0 错误、8 个既有警告；Release 主程序 SHA-256 `A9046F103C75ABA4DD5033A11BFD0F2DA25E090BC8E045A164DBCC7506FE12EE`。同一专项脚本通过 34 次执行及两次重启关窗。在六页 A 上阈值 20 开启得 6 项、层级和坐标与阈值 13 的参考书签一致；关闭后与 `05a05fa` 阈值 20 的 XML 内部内容一致。数字、正则、字号级别 0 过滤后 TXT 第 3、4、6 页均读回 `body`。另用五页 `Order.pdf` 验证绘制顺序、空白、过滤单字符、同行分段和同高左右顺序，XML 依次为 `1:First`、`3:Next`、`4:JoinedLine`、`5:Left`。纵向选第 5 页得到 `Right`；首页文件名及 1–3 页范围 TXT 得 `1:Order`、`3:Next`；仅空白页拒绝覆盖。验证开关、重置、配置重启和源摘要。
- 独立 Release 导航 12/12、路径 29 例、启动 S01、导航 S02、配置、互斥、关窗、编辑器隔离、资源管理器拖放、修改页、无组件 OCR 页及 OCR 写回通过。同行合并另有 OCR 调用，复跑真组件 `OcrPageTests -OcrArchives`，页面、部分失败与重试、关窗取消和等待均通过。首行依赖已有 PDF 文字提取及行聚类，未覆盖复杂分栏、真实竖排字形、混合旋转和所有字体；不对图像页执行 OCR。T2.6 延期清单无变化。

**T2.9 导出/导入信息文件（2026-12-30）**

- `f0fb946`：导航 9 接入 `InfoExchangePage`、`InfoExchangeViewModel`、`InfoOptionsDialog`。复用 `PdfListPage` 的添加、最近文件、调序、属性编辑、刷新编码和互斥，列表保持独立。`Open` 添加文件，`SaveBookmark` 导出，`Action` 默认导入，`Options` 调用 WPF 修改设置，`InfoFileOptions` 打开常规导出、高级导出和导入设置。确定应用副本，取消不写回；保留 `Exporter`、`Importer`、`Patcher` 和 `BookmarkFile`、`SourceFiles`、`TargetFile`、历史。旧 `InfoExchangerControl`、`InfoFileOptionControl` 留至 T4.6，旧密码和普通覆盖提示仍依赖 WinForms。
- `InfoExportBatch` 按显示顺序展开单份及批量路径，批量裸名如 `text.txt` 沿用源目录下 `text/源文件名.txt` 规则。校验编码、页码、附属文件名和打开文档。外壳互斥期间给 `Worker.ExportInfo` 提供临时选项副本，完成或异常时恢复；隐藏暂存成功消息。XML、TXT、图片及数据流先隔离生成，复读后整批检查实际目标，附属文件先提交、主文件最后提交。拒绝覆盖任一附属文件时跳过整份。主文件提交失败时尝试恢复本份附属文件，回退失败保留备份并告警。按 PDF 计数。基线 Big5 XML 在“程序名称”的“称”处编码失败，预置目标变为 0 字节；新入口预检失败时保留旧目标。
- 导入使用 `PatchDocumentBatch` 调用 `Worker.PatchDocument`。单份指定 XML 或 TXT；多份按源目录同名 XML 优先、TXT 次之查找，范围提示随列表显示。缺信息文件或无适用导入项时阻止执行，仅修改文档可使用 T2.7。保留整批预检、摘要、原位逐份确认、独立暂存及原子提交。检查标题、书签标题顺序及层级、内部页码范围，拒绝 DTD、OCR 结果和空缩进标记。原位另测跳过、取消、接受，已有 `copy.tmp` 不变。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 InfoExchangeTests`，`Tests/InfoComparison.cs` 使用独立 `baseline/`（`05a05fa`，EXE SHA-256 `26CF56FDE45AAEB990121B9B0F1DF8F21879701947034A3DC00C99DFCE4D73C5`）。可丢弃 A 共 12 页，标题“原标题”，第 1 页“主页”下含第 5 页 Child，B 为两页图片。UTF-8、GB18030、UTF-16 各对照 XML 根内内容和 TXT 全文件摘要，六份一致。三种编码分别修改 XML 标题为 `ImportedTitle` 再导入，复读 12 页、全部内容流、标题、作者和嵌套书签；TXT 导入复读原中文标题。批量锁定第二项目标时导出和导入均为部分失败 1/2。另测高级导出、主 XML 锁定时恢复原附属图片及重试、配置重置取消、重启、导出关窗取消与等待。共 46 次专项执行，另有两次关窗验证。
- Debug、Release x86 各 0 错误、8 个既有警告；Release 主程序 SHA-256 `E7196516868FA41B65A211349D71A5D95172C2E05185D9ED34EBA609252F0423`。独立导航 12/12、路径预检 29 例及另 15 套回归通过：启动 S01、导航 S02、配置、F10、关窗、编辑器隔离、资源管理器拖放与调序、最近文件退出、修改、自动书签、提图、重命名、合并、编辑器保存、无组件 OCR 页面。F10 单份及 13 份导出锁定、取消、重试，添加中重入及关窗通过。F09 共 11 个独立进程退出码 0、无对应异常事件。未改处理层、选项、模型或依赖。尚未验证断电、真实磁盘耗尽、外部进程竞争、全部复杂字体和链接语义。
- **末页缺陷及授权：** 基线额外生成两页 `mixed.pdf`（A4、A5）。旧 `DocInfoExporter.ExtractPageSettings` 把末页无条件并入上一组，XML 仅有 1–2 页同一组。原样导入后末页从 420×595 变为 594.99×842 点。`f0fb946` 暂时拦截此类导出，`e026327` 登记暂停。用户批准第 2.1 节限定修复后，`c9bb558` 在设置变化时写出截至前一页的分组，遍历结束再写最后一组。处理层仅改获批方法。`InfoExportBatch` 改为在提交前核对连续范围及每页五种边框和旋转。T2.7 和 T2.9 共用的旧 XML 导入确认保留；拒绝后源摘要不变，关闭导入页面设置后保留 A5。
- **复验通过：** `c9bb558` Debug、Release x86 各 0 错误、8 个既有警告，Release 主程序 SHA-256 `3C9E34B5BDC8FBD9200ECA0AF09F369FCBC4A917F38D9A22103EEC869E6F3843`。同一专项脚本 59 次执行及重启关窗取消、等待通过。单页、四页相同、三组各两页、七页逐页变化、仅末页旋转、仅末页裁剪、A4/A5 混排共 7 份 28 页，检查 XML 分组、源摘要、重新导入后每页内容流、旋转及 MediaBox、CropBox、TrimBox、ArtBox、BleedBox。点单位容差 0.001 点，厘米、毫米和英寸容差 0.04 点。混排输出独立的 `1`、`2` 两组，末页保留 A5。另向复读方法传入旧版错误分组、间断、重叠、缺页、错误旋转、错误裁剪、缺少范围共 7 例，全部拒绝。三种编码旧版对照、改标题导入及旧 XML 提醒复验通过。独立导航 12/12、路径 29 例、上述 15 套回归全部通过，含 S01、S02、F10、11 个独立进程正常退出。未改变 T2.6 延期清单及发行限制。

**T2.10 合并文件（2026-12-30～31，完整验收通过）**

- `84f5d0e` 仅增加测试和基线调用。`powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 MergeDocumentTests` 使用独立临时目录及 `baseline/` 的 `05a05fa` 副本。生成四页 `chapters.pdf`，每页一条书签，选 2–4 页，页码标签前缀 `Part-`、起始 7。默认设置下两个版本的三页内容流与输入对应页一致，自动书签 `chapters` 下保留 `Chapter2` 至 `Chapter4`，当前版标签 `Part-7` 至 `Part-9`，基线核对最后一页 `Part-9`。
- 将信息文件设置的“导入 → 文档书签”关闭（`Importer.ImportBookmarks=false`），合并时不指定信息文件。两版均在 `Worker.MergeDocuments` 捕获到 `NullReferenceException`。基线直接调用旧 Worker 时已有测试 PDF 从 1,444 字节变为 15 字节。当前托管页确认覆盖后报告失败，无成功日志，源和旧目标 SHA-256 不变，无暂存残留。恢复选项后重试成功。现有 F05 保护仍有效。27 次执行包含一次预期失败的缺陷复现，不能据此判定合并功能通过。
- 被测产品源码 `c9bb558`，Debug、Release x86 各 0 错误、4 个警告，本次 Release EXE SHA-256 `D572CEC585550517436C653E31B47B817397A4A8AC1BD0D0895693251BFB9B0E`。独立导航 12/12、路径预检 29 例、S01、S02、F10、信息交换和自动书签回归通过。尚未切换导航 1，也未开始批处理阶段复核。
- **限定修复 `53d02a4`：** 按第 2.1 节授权始终初始化 `PdfBookmarks`，`MergeDocuments` 仅在启用导入书签时读取外部书签。保留原构造函数签名、配置格式和其他处理逻辑。如需回退，撤销该提交并暂停验收。
- **修复复验：** 同一合并专项共 44 次执行（含重启），保留 `05a05fa` 失败复现。当前托管页关闭导入后确认覆盖成功。导入开关、保留源书签、列表书签、有无外部 XML 共 16 种组合，逐页复读内容流，核对书签标题、层级、目标页及页码标签。外部书签启用时 `External` 指向第 2 页；禁用时按列表和源书签设置生成，XML 标题 `ImportedTitle`、标签 `Xml-3` 到 `Xml-5` 仍保留。源 PDF 和 XML 摘要不变。独立进程重启保留关闭导入、开启保留源书签的配置，再次合并通过。
- Debug、Release x86 各 0 错误、8 个既有警告；Release EXE SHA-256 `79DF5228758C70547AE61513011AABCA16C50E99BC8FF2F9CF315E41C6E85A04`。独立导航 12/12、路径预检 29 例及启动、导航、配置、互斥、关窗、最近文件退出、信息交换、修改、自动书签 9 套回归通过。以上仅为限定修复验收，导航 1 仍为托管页。

- **WPF 迁移 `04e9293`：** 导航 1 使用 `MergerPage`、`MergerViewModel`。分层 DataGrid 支持多选、折叠、移动、升降级、Ctrl 拖动复制、五种排序、书签标题与样式、剪贴板、页码、页数、大小、最近文件及文件夹。文件夹递归拒绝重解析点；添加、刷新和加载按批构建，成功后替换或插入。`MergeSourceList` 使用旧列表 XML 格式，支持相对路径，隔离保存后复读数量。沿用列表格式只保存路径、层级、书签及页码范围，不保存图片裁剪及仅导入图片等处理参数。`Open`、`Action`、`Options`、列表与选择命令接入页面，外壳统一互斥、取消、转发和关窗等待。
- **选项及执行：** `MergeSourceDialog` 编辑源 PDF 和多图裁剪。页码按原 PDF 总页数校验，修复缩小范围后无法重新选后续页的问题。`MergerOptionsPanel` 与 `PatcherOptionsDialog` 共用布局、阅读方式、属性及标签控件，编辑独立副本；确定生效，取消不写回。保留 `Merger`、`Importer` 和原历史字段，`SourceItem` 仅增内部总页数读取及快照隔离，未改序列化名称、处理层或依赖。旧 `MergerControl`、`MergerOptionForm`、`SourceImageOptionForm`、`SourcePdfOptionForm` 保留至 T4.6。文件夹、颜色、密码及常规覆盖提示仍有 WinForms 依赖。
- **安全与验证：** `MergeDocumentBatch` 复用 F05，扩展已打开文档、源页数、目标及输入摘要、信息文件格式、空缩进和 OCR 结果检查。单一输出、顶层独立输出均先整批检查，后台仅在互斥期间提供合并与导入配置副本。`Tests/RunPageTests.ps1 MergeDocumentTests` 共 56 次执行及独立关窗取消、等待通过。S04 的 12+2 页逐页内容流一致；折叠后仍合并子项。列表 XML 重新加载后第 10–12 页加 B 共 5 页，损坏列表未清空当前树。插入空白页后共 15 页，TXT 标题及第 1、14 页书签复读正确。锁定第二项时部分失败 1/2，旧目标摘要不变，释放后重试通过。配置重启保留 144 DPI、排除子文件夹及关闭书签导入。关窗等待输出 500 页，取消无目标及暂存残留。
- **构建与回归：** Debug、Release x86 各 0 错误、8 个既有警告；Release EXE SHA-256 `875A107B75BDC6057A7E33E7CFD770691E6F7818107C279DFB891C2BA5EA4EC7`。独立导航 12/12、路径预检 29 例及另 17 套回归通过：启动、导航、任务互斥、资源管理器实拖及鼠标调序、最近文件退出（11 个独立进程）、关窗、配置、修改、信息交换、自动书签、提取页面、提图、转图片、重命名、无组件 OCR、保存及编辑器隔离。启动覆盖隐藏编辑器目标保护。导航自动化中 SendKeys 焦点不稳定，最终 Ctrl+D、Ctrl+S 直接调用外壳按键分派并验证文件选择和生成；Enter 通过向测试窗口发送按键消息验证分组复选框焦点下的生成行为。未覆盖全部物理键盘组合、多帧图片、复杂旋转、断电、外部竞争和真实空间耗尽。
- **R05 待决定：** 基线 `05a05fa` 和当前处理器对 128×128 JPEG 左裁 12 像素，嵌入 PDF 后宽度仍为 128，预期 116；左裁 16 时均为 112。`PdfDocumentCreator.LoadImage` 在 `FreeImageBitmap.JPEGCrop` 返回成功时直接使用结果，未核对边界取整。新入口暂用隔离副本核对尺寸，左裁 12 时明确失败、旧目标摘要不变，左裁 16 时两张图片均复读为 112。建议另行限定授权仅改 `App/Processor/PdfDocumentCreator.cs` 的 `LoadImage`：保留尺寸正确的无损分支；不符时用原图按像素裁剪，以无损 PNG 嵌入，核对尺寸，失败停止。移除调用层重复试裁，复验四边、块对齐及非对齐、内容边界、条件跳过、覆盖保护、源摘要和清理。保持配置和依赖，独立提交，回退时恢复 `04e9293` 的保守拦截。未获授权前不改算法，暂不进行阶段复核。

**2026-12-31 关闭上述待决项，`04bfae5`：**

- `LoadImage` 按第 2.1 节授权执行。独立临时 JPEG 在 `finally` 删除，`PrepareImages` 保留隔离副本，移除重复试裁。无损操作报错、范围为空或精确裁剪尺寸不符均停止。PNG 路径可能增大输出。未改其他处理方法、第三方引用和配置。需回退时整体撤销 `04bfae5`，恢复 `04e9293` 的拦截。
- `MergeDocumentTests` 共 60 次执行通过，含 S04、F05、书签组合、分组部分失败及重试、重启，另验关窗取消及等待。`05a05fa` 仍复现左裁 12 后宽 128；新版两页均为 116×128，左裁 16 保留 JPEG 112×128。彩色坐标图四边裁 7/9/11/13 得 110×106，另验仅剩 1×1。对 PNG 路径解码 PDF Flate 流，逐像素比对原 JPEG 经现有 FreeImage 解码、转为左上原点位图后相应位置的 RGB。最小宽 129 跳过，空区域失败，旧目标与源图摘要不变，未残留暂存目录。未穷举特殊色彩空间或 EXIF 方向。
- Debug、Release x86 均 0 错误、8 个既有警告。Release SHA-256 `FB2D05DB8C9563D62BF8E658DC99D858238BB0BA29DA5F0BB0FC32CE560EDC40`。独立导航 12/12 正常退出，路径预检 29/29，另 11 套通过：启动、导航、任务互斥、资源管理器拖放、最近文件退出、关窗、配置、修改、信息交换、提图和转图片，覆盖 S01、S02、F10。

</details>

**批处理阶段复核（2026-12-31，`71c160e`，通过，可进入 T3.1）**

- Windows 10 22H2 x64 `10.0.19045`，被测 `04bfae5`，Release x86 摘要同上。仅用临时样本及独立程序副本。复查重命名、提取页面、转图片、提图、OCR、修改、自动书签、信息交换、合并的路径检查和提交入口。自动书签复用 `OcrBatch`，信息导入复用修改入口。`Tests/BatchPathPreflight.ps1` 29 例目录及摘要未变。
- `Tests/RunPageTests.ps1` 逐套运行上述 9 个页面及 `OcrWorkspaceTests`、`OcrProtocolTests`、`OcrWritebackTests`、`TaskExclusionTests`、`CloseTests`、`StartupTests`、`NavigationTests`，合计 16 套通过。覆盖同批路径碰撞、目标锁定、原位保护、跳过与取消、部分失败进度、重试、暂存清理、互斥及关窗。重验合并 60 次及关窗两分支。另用本机锁定归档构建临时组件复跑 `OcrPageTests`，锁定第二项显示部分失败 1/2，释放后重试 2/2，预览、取消及等待通过。渲染日志提示 `mstmc.ttf` 无效、缺 `STSong-Light`，使用楷体替代；未验证所有机器的字体一致性。
- **V06 首次复核：** 当前令牌无管理员权限，系统只列出在用 C、D、E 三个固定 NTFS 卷，无可丢弃限容卷。未改配额或填充工作盘。XML、TXT、PDF 新建与覆盖共 6 例生成中断模拟和锁定测试不能证明真实空间耗尽时写入、关闭流及提交安全。V06 保持开放，环境具备立即补测，正式发行前必须关闭。T3.1 只分离编辑器视图接口，沿用既有保存路径，不依赖 OCR 限容卷验证。未新增延期或扩大 T2.6 例外。

<details>
<summary>展开 T3.1～T3.4 接口、阅读器、书签树、保存与关闭复验（含失败复现和恢复结论）</summary>

**T3.1 编辑器视图接口与适配（2026-12-31，完整验收通过）**

- `8c0fb0c`，`IEditView` 继承 `IDocumentEditor`，增加 `IBookmarkView`、`IEditorReader`。现有编辑器、书签适配器及阅读器实现接口。控制器和 24 个命令文件不再直接引用 WinForms、ObjectListView、旧控件或 `AppContext.MainForm`。运行时核对 103 个注册标识、24 组命令。`EditorControl` 逐文档管理浮窗，离开时关闭或隐藏，程序内复制书签使用 XML 快照。页码偏移选择不再污染共享命令。未改处理层、配置、项目依赖和平台。
- 初测 B 无书签时首次显示状态与重新应用选项不一致，定位为 `DocumentLoaded` 发生在模型赋值前，改为读取事件对应阅读器的文档。导航测试曾发现离开事件多一个订阅，改用 `OnDeselected` 处理浮窗并保留原通知。两项原断言复验通过。保存测试首轮在隐藏目标拦截后保留了未保存修改，窗口按设计取消退出，终止该临时测试进程；测试改为核对后撤销，重跑正常退出。
- F07 核查发现旧书签保存直接截断 XML、TXT。两种格式现经 `DocumentSave` 核对最终路径、其他打开文档、覆盖及提交状态，同目录隔离写入、复读后替换或移动；成功后才更新模型。TXT 仍不改文档路径。简易文本导入与粘贴复用空缩进和 OCR 正文检查。临时样本验证 TXT 导出、拒绝覆盖、正常导入和撤销、空缩进拦截；XML 中文标题和 3 个书签、锁定失败摘要及脏标记、解锁重试、隐藏 XML 防覆盖和清理通过。
- `EditorDocumentTests`：转发 A/B、重复和反序、加载中切换并关闭、选区、加粗、撤销、书签栏和应用选项独立。A 12 页 3 书签，至第 4 页、125%，改标题后另存、关闭并重开仍为 `SavedTitle`；B 2 页无书签，无继承目标，原件摘要不变。`SaveDocumentTests`、`CloseTests`、`NavigationTests` 复验原位与另存、探查器保护、隐藏文档、关窗取消及等待、搜索和全编辑器选项广播。独立 Release 等待 180 份可读，取消轮保留 20 份可读输出。
- Debug、Release x86 各 0 错误、8 个既有警告，Release SHA-256 `A5C862CD112BE2FFB181738C74F012C0FD5567D4F010DF0EB2206CFE1FBE7AEC`。独立导航 12/12、路径预检 29 例、`Tests/RunPageTests.ps1` 全部 21 套通过，含 S01、S02、最近文件退出 11 个进程及无组件 OCR。测试使用临时副本。未逐一实操所有弹窗、真实系统剪贴板、MODI、特殊编码及跨屏 DPI；本项只验原托管编辑器，WPF 阅读器及树须另验。

**T3.2 前置复核（2026-12-31，产品 `8c0fb0c`，未改代码）**

- 本机 Windows 10 22H2 x64，32 位 PowerShell 的 `Type.GetTypeFromProgID("MODI.Document")` 为空，32 位 HKCR 未注册该项。临时 x86 宿主从实际 Release 读取 `ModiOcr.ModiInstalled=False`，语言列表 0 项，当前编辑器 `SetupCommand` 对 `_OcrPage` 返回禁用。未安装组件，也未用模拟结果关闭 V04。
- 独立复制完整 Release 至中文含空格的临时目录，排除配置和 OCR。主程序摘要同 T3.1，无 Python、ONNX 或 OCR 随包目录；`MuPDFLib.dll` 与 `App/Lib/` 摘要相同，SHA-256 `D6F00C243D31E198959EFF1EADBBFE32846ABE47AA588A223C90349832A211F5`。另只读核对既有体验目录的离线组件：2,209 个文件，288,036,642 字节，清单摘要 `DB3976A9E55D5DCB6B190A108841F71023A3D3B7797710995C49912F973F44CA`。未重发体验包。
- 复测方法：临时宿主沿用 `EditorDocumentTests` 的 A/B 生成与转发，旧阅读器选 A，分别发 `_ScrollVertical`、`_ScrollHorizontalLeftToRight`、`_ScrollHorizontal`，设 50%、125%、200%，实测像素/点为 1、2.5、4。第 1、4、12 页各取对角线 1/4、1/2、3/4 点，以 `GetVirtualImageOffset` 取原点，iTextSharp 取页宽高。`TransposeVirtualImageToPagePosition` 核对页号、页内标志及 X、反向 Y（误差小于 0.01 点），`TransposePageToVirtualImage` 反算误差不超过 1 像素，81/81 通过，A/B 摘要不变。仅覆盖未旋转、零原点的旧控件，未代替 WPF、跨屏、旋转及裁切验收。
- 结论：三向布局、MuPDF 位图及坐标换算不依赖 MODI，允许进入 T3.2 独立阅读器开发。保持主程序托管入口和 MODI 缺失时的禁用行为；真实旧引擎正向识别仍不能确认。需要真实引擎才能证明安全的分支须暂停，不将 T2.6 延期自动用于新任务。按 RapidOCR 方案，编辑器识别集成留至 T3.4 前另行复核，稳定版继续暂缓。

**T3.2 独立 WPF 阅读器（2026-12-31，`a467112`，完整验收通过）**

- `App/Views/Editor/ViewerControl.xaml` 和三个分部类实现 `IEditorReader`，复用三向 `PageLayoutProvider` 和 MuPDF。普通滚轮沿阅读方向滚动，Ctrl+滚轮缩放，拖动平移或选区，提供页码、比例、翻页键、定位点、批注、颜色和文字边界。`ReaderText` 共用旧取行规则。`PageClicked`、`CommandRequested` 供 T3.4 连接控制器，保留复制、保存图像、书签、页属性和 MODI 入口。未切换主程序，未改处理层、配置或依赖。
- 每份阅读器串行渲染可见页，冻结位图后释放临时 HBITMAP，切换时丢弃过期结果，关闭或替换前等待原生页面释放。命令单独借用单页缓存，裁剪副本由调用者释放。为控制 x86 占用，单边限 16,384 像素，单页 3,400 万像素，同屏 4,000 万像素，超限提示调整缩放；这是显示限制，OCR 保护不变。首轮选区从 125% 变至 150% 后丢失，修正页面 Y 轴上下界顺序，340 像素宽变为 408，切换右至左仍在第 4 页。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ReaderTests`：独立 x86 WPF 窗口，临时 A 12 页 3 书签、B 2 页，摘要保持不变。三方向各取 50%、125%、150%、200%，第 1、4、12 页共 36 次显示，按 iTextSharp 页尺寸独立核对 108 点，页内误差小于 0.01 点、反算至多 1 像素。实测 DPI 比例 1.5，150% 时第 4 页冻结位图 1785×2526，控件尺寸折算设备像素与位图一致，三向上四分之一区域各 837 个深色像素，页内定位回读 X/Y 误差小于 1 点。400% 显示 4760×6736。另在非零裁切框及 0/90/180/270 度核对四个标记和旋转后页内坐标。
- 原生取行、选区副本、PNG 复读、灰度与文字边界组合渲染、反色、护眼色、整页 PageDown、缺 MODI 禁用、表单批注显隐通过。模拟提交异常后重开，原文件摘要和图像不变；临时 3 页文件替换为 B 后重开 2 页。20 轮新建窗口、翻页缩放、A 切至 B、关闭，强制回收后初始及每 5 轮 GDI 为 22/22/22/22/22，进程私有内存为 165/163/164/164/164 MiB，未见持续增长。未测长时间运行和峰值。
- Debug、Release x86 均 0 错误、8 个既有警告。Release SHA-256 `44C444893157558F24BF9660B87D5E7CC5A250787D35BBE63253F857B30F55A0`。主程序 S01、S02、S08、独立导航 12/12、路径预检 29 例通过；相关回归 `StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`CloseTests`、`TaskExclusionTests`、`RecentExitTests`（11 次正常退出）、`ConfigurationTests`、`RenderImageTests`、`OcrPageTests`（无组件）通过。
- 以上核对阅读器的显示页坐标。实际编辑器菜单转发、旋转裁切页的书签写入与重开、真实剪贴板、鼠标拖动与滚轮组合、RapidOCR 联动在 T3.4 集成时复验。真实 MODI 仍缺环境；未关闭 V04、V05。100%、200% 及跨屏 DPI 待发行环境复核。

**T3.3 撤销与关闭保护复核（2026-12-31，失败，暂停）**

- 产品 `a467112`，回归 `973d4ba`。执行 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 UndoBranchTests`。临时目录生成 12 页 PDF，使用主窗口托管编辑器的标题列改为 `Saved`，经保存框写入 XML。控制器撤销一次后标题恢复，修改标记为真。再改为 `Different`，复读 XML 仍为 `Saved`，内存为 `Different`，`IsDirty=False`。点击单文档关闭，预设遇提示就取消，实际 `prompts=0 retained=False sourceUnchanged=True xmlUnchanged=True`。文档已关闭，最新修改丢失；原 PDF 与已保存 XML 摘要不变。测试按预期以失败退出，尚未执行重新保存断言。
- `App/Processor/InfoXmlProcessors/UndoAction.cs` 的 `UndoManager.MarkClean()` 记录栈深，`IsDirty` 只比较深度。撤销到保存点之前再加入另一条操作，原保存点已不可达，同一深度仍被判为清洁。`EditorControl.IsDirty` 直接使用此值，`App/Views/MainWindow.Closing.cs` 的 `ResolveChanges` 跳过提示。依第 0.4 节撤回 F08、F16、T3.1 涉及此情形的关闭保护结论。独立阅读器的坐标与释放测试不受影响。
- 本轮 Debug、Release x86 增量构建各 0 错误、4 个既有警告，Release SHA-256 `4BF7C0C03CA3439F37C8272DCB20431A6BA3D9BE6F3D974E66DEDFC77D349EBB`。S01、S02、独立导航 12/12、`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`CloseTests` 均通过，未覆盖上述顺序，不能抵消新增失败。
- **R05 提案，尚未批准。** 仅修改上述文件 `UndoManager.AddUndo`：确认操作非空后、入栈前，若当前栈深小于保存深度，将旧保存深度置为不可达值 `-1`。保留正常回退至保存点、成功保存重新标记及清空行为。不得改动 PDF 处理、XML、配置字段或其他处理文件。批准后先更新 2.1 节，再独立实施，复测单步及多步撤销、回到有效保存点、分支重新编辑、取消关闭、保存失败及成功重开、隐藏文档与退出；用旧配置及重启检查兼容性。回退只撤销该限定修复，保留失败回归并恢复阻塞。修复验收前不进入新树实现。

**T3.3 撤销保存点限定修复（2026-12-31，`0596ec3`，通过）**

- 授权 `674b79c`，产品仅改第 2.1 节指定的 `UndoManager.AddUndo`。原 `UndoBranchTests` 重跑：磁盘 `Saved`、内存 `Different`，`dirty=True`，关闭提示 1 次，取消后编辑器保留，PDF 和 XML 摘要不变。锁定 XML 保存失败仍为未保存，解锁重试成功。正常退回有效保存点为清洁，跨保存点撤销两步后另作三次编辑再撤销一次仍为未保存。切至探查器退出时再次提示，取消后返回编辑器，保存、关闭、重开标题为 `Branch three`，清洁且无旧撤销项。
- Debug、Release x86 各 0 错误、8 个既有警告。Release SHA-256 `8394AB23997BFE15A92AAAA4EFBE79A6627E610FF2389A2734524A4767857F34`。S01、S02、独立导航 12/12、路径预检 29 例通过。`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`CloseTests`、`RecentExitTests`、`ConfigurationTests`（旧配置与重启）、`TaskExclusionTests`、`ReaderTests` 通过。恢复此前撤回的 F08、F16、T3.1 相关关闭保护结论；本次仅补测受影响范围。允许继续 T3.3 独立书签树。

**T3.3 独立 WPF 书签树（2026-12-31，`fac2d26`，完整验收通过）**

- `App/Views/Editor/BookmarkEditorView.xaml` 及分部类实现 `IBookmarkView`。`TreeView` 使用分层模板和回收虚拟化，标题吸收缩进，页码 60、缩放 50。选区、焦点、标记和展开跟随 XML 节点。`Attach` 限定所属控制器，提交使用现有撤销栈。工具栏、快捷键与菜单沿用原命令。拖动目标右半区为子项，左半区为同级，上下半区决定前后，Ctrl 复制，复制时 Shift 或“包括子书签”保留后代。动作编辑继续经原弹窗，搜索、复制和粘贴由所属 `IEditView` 提供。未切换主程序、未新增依赖或更改配置。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 BookmarkTreeTests`：独立 WPF 窗口，Release 实际控制器、命令、处理器、撤销和 XML，临时 600 个根节点、8 层后代。窗口宽 400/540 交替，六轮展开、顶底滚动、折叠，末端最多 26 个行容器。深层长标题及有无滚动条时页码列对齐误差不超过 1 DIP，125% 缩放文本正确。回收后选区、加粗及相邻未选行样式正确；折叠隐藏子项后不可操作，展开恢复焦点。
- 验证屏幕外节点定位、标题取消和提交、无效页码拒绝、有效页码修改、插入、删除末节点、重载、范围与切换选择、快速选择、标记、批量样式、页码与后代、升降级、父子重复选择去重、移动及拒绝环路、复制粘贴、替换 11 处、实际动作窗修改并撤销。层级恢复初验差异仅为空元素自闭合与成对标签，统一空标签写法后核对整份 XML 通过。发现旧 `Controller.MergeBookmark` 遇非元素子节点会反复读取同一节点，已在修改前拦截，带注释拒绝时 XML 与撤销状态保持，普通合并及撤销通过。
- Debug、Release x86 各 0 错误、8 个既有警告，Release SHA-256 `8784BFB4B9CF638FADDBED3E404335DC615B117D741553DAADE575BEA02ED431`。S01、S02、S08、S09、独立导航 12/12、路径预检 29 例通过。相关回归 `StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`UndoBranchTests`、`CloseTests`、`RecentExitTests`、`ConfigurationTests`、`TaskExclusionTests`、`ReaderTests`、`AutoBookmarkPageTests`、`InfoExchangeTests` 通过。主程序 A/B 的保存、关闭、重开及 `SavedTitle` 仍正确。
- 独立测试用代理提供尚未集成的外壳与内存剪贴板；通过控件方法验证拖动落点后的层级操作，通过键盘事件、按钮与菜单验证部分入口。实际鼠标拖放、双击、系统剪贴板、完整搜索窗交互、主页面与阅读器联动留在 T3.4 集成复验。旧控件与旧弹窗保留。

**T3.4 前置复核（2026-12-31，产品 `fac2d26`，未改代码）**

- Windows 10 22H2 x64，32 位 PowerShell 加载同一 Release，摘要同 T3.3。`MODI.Document` 的 ProgID 与 HKCR 均不可用，`ModiOcr.ModiInstalled=False`，语言 0 种。V04 第二次复核、V05 首次复核均缺合法 MODI 实机，未安装旧组件。使用本机已有锁定归档执行 `Tests/RunPageTests.ps1 OcrPageTests -OcrArchives <归档目录>`，临时目录构建的真实 RapidOCR 组件通过批量识别、部分失败、重试、取消与等待退出。模拟旧引擎选择单独通过，未验证真实双引擎共存、切换或移除。两项均不关闭。
- `GetInterfaceMap` 核对 WPF 树 `IBookmarkView` 42/42、WPF 阅读器 `IEditorReader` 57/57、旧编辑器 `IEditView` 38/38 及 `IDocumentEditor` 8/8（按各接口直接声明的方法与访问器计）。控制器、命令目录和视图接口未检出旧控件、WinForms、ObjectListView 或 MainForm 直接引用。T3.3 运行时核对 24 组、103 个命令标识，主页面逐项实操仍待 T3.4。
- 集成检查点：`MainWindow.xaml.cs` 的文档标签、路径转发、重复定位、其他打开文档保护、选项广播和保存状态，`MainWindow.Closing.cs` 的忙碌枚举、等待保存、单文档及整体释放，`DocumentChanges` 的提示名称及 `FunctionControlFactory` 创建分支均依赖旧类型。须同时迁移并保留探查器托管。`Parts/` 的书签同步、标题编辑、页码框和鼠标信息要核对坐标、焦点和回调所属文档。外壳测试中旧宿主访问也须更新，保留原断言及 `UndoBranchTests`。
- 结论：可开始不依赖真实 MODI 的 T3.4 逐文档集成。按 RapidOCR 方案第 7 节独立验证异步请求、缓存失效、互斥、退出及取词，不以批量页结果替代。缺 MODI 继续禁用对应功能，禁止静默切换；需要真实 MODI 才能证明安全的分支暂停，不能把 T2.6 的延期直接用于 T3.4。

**T3.4 页码标签及简易文本保存复核（2026-12-31，失败，暂停）**

- 产品 `fac2d26`，回归 `397e800`。Debug、Release x86 增量编译均 0 错误、4 个警告，本轮 Release SHA-256 `FFB9500D6D16787BECDA969CC415E0B2BEF65B0DF04FAE28C8FF7F68A10DD76E`。S01、S02、独立导航 12/12、退出 0，`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`CloseTests` 通过。原 TXT 测试只验证标题等及旧的清洁状态，不能证明全部编辑内容已保存。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 UndoBranchTests`：原撤销分支、锁定重试、隐藏退出取消和重开通过。新增临时 12 页 PDF，3 个书签，第一页起 `Old-1` 至 `Old-12`。打开后重新取主窗口当前编辑器并断言路径，调用 `IEditView.ShowPageLabel(1)` 和实际窗口按钮。只改标题另存保留原标签；取消标签编辑保持清洁；改为 `New-I` 至 `New-XII` 另存复读正确。
- 失败：标签修改、删除均 `dirty=False`。修改标签和标题后导出 TXT 仅有标题等简易内容，标签未写入却标清洁。删除唯一标签后模型与 XML 标签数均为 0，再改标题并另存，日志成功、标清洁，复读第一页仍为 `Old-1`。重新添加标签，单文档关闭 `prompts=0 retained=False`，源摘要不变。撤回 F07、F08、F16、T3.1 对应保存完整性与关闭保护结论，保留既有路径保护和其他已测结果。暂不切换主页面。
- 原因：`EditorControl.PageLabel.cs` 改集合与 XML 未登记撤销，`SaveDocumentCommand` 对简易 TXT 也执行 `MarkClean`。`DocInfoImporter.ImportPageLabels()` 对空集合返回 null，`Worker.PatchDocument` 没有区分未编辑与明确删除最后一个标签。仅凭空 XML 不能判断用户意图。
- **提案（后获批准，见 2.1 节）：** R05 仅限 `App/Processor/Worker.cs` 的 `PatchDocument`，追加默认关闭的编辑器清空页码标签参数。仅编辑器明确清空且无替代标签时移除 `pdf.Catalog` 的 `PdfName.PAGELABELS`，其他调用和非空写入不变。界面层另行记录逐文档明确清空意图及撤销、处理 XML 重开、冲突选项与提交前复读，简易 TXT 导出保留未保存修改。不得调整其他处理文件、旧配置字段、依赖或批处理语义。
- 获批后先登记第 2.1 节。专项补测无编辑保留、增改删、撤销、清空后 XML 与 PDF 重开、另存与原位、拒绝与锁定、关闭取消、旧配置重启、修改 PDF 和信息交换回归。回退时撤销该次处理层改动及对应调用，保留失败测试，恢复阻塞。T3.4 未验收，V01～V06 状态不变。

**T3.4 页码标签限定修复（2026-12-31，`8dc7711`，专项通过）**

- 授权 `f3e1103`。处理层仅 `Worker.PatchDocument` 增加默认 false 参数，编辑器明确清空且没有替代标签才移除目录项。`EditorPageLabels` 按文档同步集合、阅读器与 XML，撤销恢复旧节点；若原位保存已改变源标签，撤销显式恢复之前的集合。清空通过页码样式节点的 `编辑器清空页码标签="1"` 表达，重开 XML 须确认；普通空节点仍沿用原 PDF 标签。未改变配置或依赖。
- 编辑器另存前拦截替代标签或禁用阅读器设置导入的冲突，隔离文件逐项复读标签或检查目录项已消失。TXT 仅导出，保留原路径及修改状态，取代 T3.1 清洁状态旧约定。XML 和 PDF 完整保存成功才更新保存点。
- `Tests/RunPageTests.ps1 UndoBranchTests` 的 `397e800` 原例：修改及删除后 `dirty=True`，TXT 缺标签且 `dirty=True`，最后一项删除后输出 `none`，关闭 `prompts=1 retained=True sourceUnchanged=True`。只改标题保留 `Old-1` 至 `Old-12`；修改后复读 `New-I` 至 `New-XII`。清空 XML 拒绝和接受、错误结果拦截、重存 PDF 与重开、旧空节点、无书签 XML、分段数字与纯前缀、冲突设置、拒绝原位、锁定失败与重试、原位清空后撤销再保存恢复旧标签均通过。仅使用临时样本。
- Debug、Release x86 各 0 错误、8 个既有警告。Release SHA-256 `021CC7FEB09BADFAE05307D867869F658F9B13871F5836B2EE401531C8BE81BE`。S01、S02、独立导航 12/12、退出 0、路径预检 29 例通过。除上述专项，`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`CloseTests`、`ConfigurationTests`（旧配置及重启）、`TaskExclusionTests`、`PatcherPageTests`、`InfoExchangeTests`、`BookmarkTreeTests`、`ReaderTests`、`RecentExitTests` 通过。
- 恢复 `397e800` 撤回的 F07、F08、F16、T3.1 相关结论。本轮使用旧编辑器，未全量重跑 F16，未覆盖复杂嵌套标签数树。T3.4 主页面切换后须用新页面复跑上述用例，V04、V05 与发行限制不变。

</details>

**T3.4 WPF 编辑器主页面（2026-12-31，`5f64e9e`，开发验收通过）**

- `App/Views/Editor/EditorPage.xaml` 及分部类逐文档持有控制器、模型、树、阅读器和窗体。导航 8、打开与重复定位、路径保护、选项广播、任务等待和关闭已切换；旧创建工厂仅保留探查器。旧文件仍在，T4 弹窗清单与 24 组 103 个命令的实测边界见[命令清单](T3.1-编辑器命令清单.md)。本次没有改动 `App/Processor/`、配置字段、依赖或 DLL。
- 新增 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 EditorPageTests`。无组件轮使用交互桌面测试真实鼠标，带组件轮追加 `-OcrArchives <锁定归档目录>`。用临时样本复验书签拖入子级、双击、滚轮、真实搜索与剪贴板、PDF 导入、XML/TXT 拖入、图像另存、文档与页面属性等。加载时曾把父控件禁用状态写入树，实拖发现后已修正并加解锁断言。窗口被遮挡时鼠标测试按保护条件停止，前台复跑通过。一次系统剪贴板占用导致测试恢复失败，无法确认当次原始格式全部恢复；缩短使用范围并延长重试后复跑通过。后续交互测试请使用可丢弃剪贴板。
- 400×600 页，裁切框 `[40,50,360,550]`，0/90/180/270 度同一标记，初验仅写纵坐标 `100/260/400/60`。在界面层转换旋转裁切显示坐标与 PDF 用户空间，实插、保存并重开四项均为 `(100,150)`，反向验证通过。修复过的 12 页缺 `startxref` 样本单独确认、隔离生成复读、原位提交、唯一备份摘要和已有 `.repair`、`.bak` 内容通过。图片输出隔离复读，拒绝覆盖保留目标。
- RapidOCR 由用户逐文档选择，后台使用位图副本，单次请求结束回收进程，最近一页按文档、内容版本、尺寸、方向、引擎模型、语言和显示参数缓存。真实组件临时构建：扫描页 `简体中文测试 2026` 和 `EXAMPLE 789` 两行，整页复制、点击、局部相交、仅 OCR 书签标题、原生文字优先、命中缓存、界面响应、外壳互斥、工作目录清理、缩放和切换丢弃、关闭取消均通过。无引擎时禁用，未静默切换。真实 MODI 缺失，未启用或宣称验证其正向分支；V04、V05 不关闭，未增加 T3.4 延期项。
- Debug、Release x86 均 0 错误、8 个既有警告。Release SHA-256 `32976B28C19F12BFC0E27DE78040CEF7E1D5B0C66B947FEEF51092152ACDB979`。S01、S02、S08、S09、S11～S14、F06～F08、F12、独立导航 12/12、路径预检 29 例通过。A/B 12/2 页、3/0 书签，第 4 页 125%，另存重开 `SavedTitle`，500 页加载中切换关闭；隐藏文档取消、标签撤销、原位锁定重试、关闭等待 180 份与取消 8 份可读、资源管理器实拖、最小化恢复及第二实例转发通过。
- 17 套：`EditorPageTests`、`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`UndoBranchTests`、`CloseTests`、`ConfigurationTests`、`TaskExclusionTests`、`ReaderTests`、`BookmarkTreeTests`、`RecentExitTests`、`PatcherPageTests`、`InfoExchangeTests`、`AutoBookmarkPageTests`、真实组件 `OcrPageTests`、`ExplorerDropTests`。自动书签回归初轮仍取旧宿主，改用实际编辑器打开两个文件后复验，两项均阻止覆盖。未穷举复杂动作、跨屏 DPI 和特殊 PDF，正式发行条件不变。

<a id="inspector-decision"></a>

**T3.5 实施前范围核对与决定（2026-12-31，前置记录 `6fec6fa`）**

- 用户原话：“批准方案b，先不执行，先整体梳理核验并优化执行方案的内容”。**批准范围，暂停实施。** 仅更新文档。恢复后按[第 6 节 T3.5](#inspector-scope)执行，无需重复选择 A/B/C。尚无 T3.5 产品提交或开发验收，不进入 T4.1。

- 查阅 `05a05fa`、`d8bb3d4`、`5f64e9e` 的 `App/Functions/DocumentInspector/DocumentInspectorControl.cs` 及 Designer。三个版本均保留菜单和事件绑定。`_ExportXml` 仅收集 Trailer、Page、Pages 选择；实际调用及 `ExportXmlInfo` 整段注释。`_ExportToUnicode` 对名为 ToUnicode 的流显示，保存框确认后的解析和写入均注释。当前版本见 624～655、694～717、759～793、938～949 行。
- 临时 x86 STA 验证程序分别加载 `baseline/PDFPatcher.exe`（SHA-256 `26CF56FDE45AAEB990121B9B0F1DF8F21879701947034A3DC00C99DFCE4D73C5`）和本轮 Release（摘要同 T3.4），运行目录各自隔离，排除配置与 OCR 包。用 iTextSharp 生成单页临时 PDF，Catalog 下增加名为 ToUnicode 的间接流，含 `<01> <0041>` 测试映射。使用实际 `PdfPathDocument` 的 Trailer 以及 Root 下目标流，分别置于真实 `DocumentInspectorControl` 的列表并聚焦；触发菜单状态更新，传入实际菜单项调用 `ToolbarItemClicked`。两版的结构 XML 均 `enabled=True dialogConfirmed=False output=False`；映射表均 `enabled=True dialogConfirmed=True output=False`。确认使用全新临时路径。此方法验证命令实现，未测试字体映射解析质量。
- 注释中的 `PdfContentExport.ExportTrailer`、`ExportPage` 需要 iTextSharp `PdfReader`，探查器持有 MuPDF 文档。直接重新读取磁盘会忽略未保存编辑。当前库有 `CMapToUnicode.CreateDirectMapping`，但旧注释按单个 Unicode 码点输出，不能证明多码点或不同字节长度映射能无损表示。T2.9 信息文件导出保持独立。
- **取舍依据：** A 只迁移旧版有效功能，缺少原计划的树选择导出。B 保留 A，复用现有页面字典和命令导出能力，补齐按选择导出结构 XML；T2.9 继续独立工作。C 增加 ToUnicode 语义解析，尚需验证源编码宽度、代理对、多码点及范围映射，留作后续独立评估。该决定不扩大 R05 授权。

**执行方案 1.4 静态核验（2026-12-31，基于 `8e5a9b4`，产品 `5f64e9e`）**

- 对照 Git 历史、主窗口、项目引用、处理入口、命令清单、测试脚本和 OCR 方案。`d8bb3d4` 到产品提交间 `App/Lib/`、`App/PDFPatcher.csproj` 无差异。`App/Model/DocumentObject.cs` 的同值判断、`SourceItem.cs` 的合并快照及页数、`App/Options/ImageExtracterOptions.cs` 的任务副本属于已有改动（F05、F08、F15、T2.10），后续修改仍须评审。现有基线与 Release 文件摘要分别匹配上方前置实测和 T3.4 记录；本次没有构建、运行测试或改变原验收级别。
- 已标注 [F16 历史摘要缺口](#f16-evidence)、T3.4 全屏命令的证据边界、T3.5 页码基准及对象写入风险。T3.3、T3.4 旧失败记录对应的保存与关闭结论已分别在 `9d9438d`、`2018599` 复验恢复。未把源码推断当作新实测结论。

<a id="inspector-model"></a>

**T3.5 恢复及对象编辑复核（2026-12-31，失败记录 `a6473bb`，随后获准按下述提案修复，见第 2.1 节）**

- 用户回复“继续”，解除 `8e5a9b4` 中的暂停。基于 `5271b73`，被测产品 `5f64e9e`，现有 Release SHA-256 `32976B28C19F12BFC0E27DE78040CEF7E1D5B0C66B947FEEF51092152ACDB979`。本轮仅编译临时 x86 STA 验证程序，未改动或重建产品。两轮均隔离运行，排除配置和 OCR 组件，临时程序和样本已清理。
- 重建：沿用 `Tests/SaveDocumentTests.cs` 的启动、导航 10、打开、等待和另存流程。用 `Sample("A.pdf","A",12)` 生成临时样本，iTextSharp `PdfStamper` 向第 1 页字典写 `/Rotate 90 /ProbeArray [10 20 30]`，另存为输入。读取 `_pdf._rootObjects[1]` 下第 1 页。首轮直接访问节点；第二轮在 `_ObjectDetailBox` 展开 Pages、第 1 页和数组，删除后等待界面空闲。通过实际 `_ValueColumn.PutValue` 和 `DeleteNode` 操作，未模拟键鼠。
- 两轮一致：将 Rotate 改成 `180`，节点 `LiteralValue=180`，`IsDirty=False`。删除数组名为 `1` 的首项，剩 `2:20,3:30`；将剩余第一项改为 `25`，节点显示 `2:25,3:30`。再用 `EditInspector` 改作者，`InspectSave` 另存新文件。iTextSharp 独立复读 12 页、未重建、作者 `Edited`，但 Rotate 仍为 `90`，数组为 `[20,25]`，应为 `180` 和 `[25,30]`。保存后标清洁，输入摘要不变。
- 原因：`DocumentObject.UpdateDocumentObject` 先替换节点值，页面的整数索引遮蔽了实际父字典，返回失败。`RemoveChildByName` 删除后未更新数组节点名，后续按旧名称减一写错位置。两方法在产品中仅由旧探查器调用。撤回 F07、F08、F16 中可涵盖上述场景的保存完整性及修改保护结论；既有作者修改、路径保护和编辑器结果保留。未实测这两种操作后的关窗提示。
- **限定提案，未授权：** 仅改 `App/Model/DocumentObject.cs` 的 `UpdateDocumentObject`、`RemoveChildByName`。按实际 PDF 容器解析父对象，排除页面索引；校验当前节点及数组位置，成功写入后再更新节点值。删除数组元素后同步剩余节点编号，防止失效节点错写。保持同值、非法输入和既有可编辑类型限制。无需修改 `Processor/`、`Options/` 或新增 R05 例外。批准后先独立修复、提交和复验，覆盖首中末删除、连续操作、无效节点、直接及间接容器、另存重开和关闭提示，再继续 WPF 页面。

**T3.5 模型层限定复验（2026-12-31，授权 `14da0c9`，代码 `6e6e053`，通过）**

- 产品仅修改上述两个方法。实际父容器、节点归属、数组长度、下标及原值校验后写入，原整数输入整数时保留整数；删除成功后重新编号。`Tests/CloseTests.cs` 的 `InspectPageObjects` 在旧 Release 先失败于 `Page rotate did not persist`，修复后通过。
- 同上 12 页样本，90 和非法输入保持未修改；改为 180 后关窗提示正确，取消后保留修改。删除首项后再写已删除节点被拒绝，剩余首项改为 25。共享间接数组 `[1,2,3,4]` 删除第二项，拒绝从过期引用写入，再删除末项、修改第二项、移除第三处引用。另存后 iTextSharp 复读 Rotate 180、`[25,30]`、共享数组 `[1,33]`、两处引用号相同，第三处已移除，作者 Edited、12 页、未重建，原件摘要不变。
- Debug、Release x86 各 0 错误、8 个既有警告，Release SHA-256 `BF2AAE2964974793E8223905B2A670C8861320831C514A0EEB6B2BA1B6644205`。S01、S02、独立导航 12/12、路径预检 29 例、`CloseTests`、`StartupTests`、`NavigationTests`、`SaveDocumentTests`、`UndoBranchTests`、`EditorDocumentTests`、`RecentExitTests`、`TaskExclusionTests`、`ConfigurationTests`、`InfoExchangeTests` 通过。关窗等待 180 份、取消 35 份可读。恢复 `a6473bb` 撤回的 F07、F08、F16 相关结论，仅限所测范围。当前使用旧探查器，WPF 接入后再复测。

<a id="inspector-xml-operator"></a>

**T3.5 结构 XML 复核（2026-12-31，被测 `6e6e053`，失败）**

- 使用上方同一 Release，临时 x86 STA 程序隔离运行，排除配置和 OCR 组件。iTextSharp 新建单页，Helvetica、WinAnsi、12 点，文本矩阵平移至 `(60,720)`，在 `BT`、`ET` 之间依次写入 `16 TL`、`(AAA) Tj`、`(BBB) '`、`1 2 (CCC) "`、`[(DDD)] TJ`、`(EEE) Tj`。用 `PdfReader.GetPageContent(1)` 核对源命令齐全。
- 独立 `ExporterOptions` 开启页面字典与命令，UTF-8 写 `PDF信息` 根、命名空间及文档属性。首轮直接调用 `PdfContentExport.ExportPage` 传 `[1]`；第二轮另启用页面内容，同一根下分别用新导出器调用 `ExportPage` 和 T2.9 共用的 `ExportContents`。两轮 `XmlDocument.Load` 均成功，每组均有 AAA、BBB、DDD、EEE，双引号命令数为 0，缺 CCC。第二轮首次机会异常记录两次 `InvokeOperator` 空引用。未操作 T2.9 界面，临时程序与样本已清理。
- `App/Processor/PdfContentExport.cs` 的 `ExportProcessor.InvokeOperator` 对 `Tj`、单引号和双引号均取 `operands[0] as PdfString`。双引号前两个操作数为字距参数，字符串在 `operands[2]`，见 `PdfContentStreamParser.cs` 的 `MoveNextLineAndShowTextWithSpacing.Invoke`。`ProcessContent` 捕获异常后继续，XML 可复读仍漏命令。撤回 T2.9 中涉及该命令完整性的结论，保留其他已测范围。T3.5 未通过。
- **R05 限定提案（`c4004a7` 后已批准，见第 2.1 节）：** 仅改 `App/Processor/PdfContentExport.cs` 的 `ExportProcessor.InvokeOperator` 中选择文字操作数的表达式，双引号取下标 2，`Tj` 和单引号仍取 0。保留间距操作数、原始字节和命令顺序；不改共享解析器、异常策略、其他命令、格式、选项或依赖。以同一样本分别复读两条导出路径的命令顺序、文本及间距参数，独立构建并回归 T2.9 和外壳，复验后再继续页面。

**T3.5 文字命令 R05 复验（2026-12-31，授权 `2c48cd1`，代码 `bc2995b`，通过）**

- 产品仅改 `PdfContentExport.cs` 一行。`Tests/InfoExchangeTests.cs` 的 `CheckTextOperators` 重建上方样本，分别通过 `ExportPage` 和实际 T2.9 页面导出。旧 Release 的 `selected.xml`、`operators.xml` 同缺 CCC。修复后两份 XML 均依次读回 `Tj:AAA`、`':BBB`、`":CCC`、`TJ:DDD`、`Tj:EEE`，双引号命令参数依次为 `1`、`2`、原始字节 `43 43 43`，源摘要不变。恢复 `c4004a7` 撤回的 T2.9 对应结论。共享解析器的异常策略未改；此结果仅限已测命令，尚未通过探查器新页面操作。
- Debug、Release x86 各 0 错误、8 个既有警告，Release SHA-256 `EDDFABB03E5718E10673E03B54F2CE8203A93A2BFC8C420ECF4F50EE1693D14D`。S01、S02、独立导航 12/12、路径预检 29 例、`InfoExchangeTests`、`StartupTests`、`NavigationTests`、`SaveDocumentTests`、`CloseTests`、`RecentExitTests`、`TaskExclusionTests`、`ConfigurationTests`、`UndoBranchTests`、`EditorDocumentTests` 通过。关窗等待 180 份、取消 22 份可读。

**T3.5 结构 XML 服务（2026-12-31，`55aff46`，独立验证通过）**

- `InspectorXmlExport` 使用逻辑页码、根位置和源摘要核对选择、重载及版本，按文档顺序去重，独立 UTF-8 写入后流式复读。复用 `DocumentSave.SaveVerified`，仅调整该方法的程序集内可见性。旧探查器尚未切换。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 InspectorTests` 通过。以实际探查器加载的模型调用服务，12 页分别验首末页、倒序选 12/5/1、单独 Trailer、混选；301 页全选、302 页末组与末页选中只输出 301/302。复读根、命名空间、中文及特殊字符路径、页数、资源、页面字典和文字命令；拒绝空选、混入隐藏根、覆盖源、源版本不符、提交前选择变化。拒绝覆盖和锁定时旧目标保留，重试覆盖成功。全局 GB18030 和两种附属输出设置不变，未创建附属目录。尚需在 WPF 页面验证编辑、保存与实际重载。
- Debug、Release x86 各 0 错误、8 个既有警告。Release SHA-256 `D62CC9C3119CDD40B537D96F577FBD360BA8137853821BDC1D4D2C94A7210D6A`。S01、S02、`StartupTests`、`NavigationTests`、`SaveDocumentTests`、`CloseTests`、`InfoExchangeTests`、独立导航 12/12、路径预检 29 例通过。

<a id="inspector-result"></a>

**T3.5 WPF 结构探查器（2026-12-31，`e670810`，开发验收通过）**

- 导航 10 直接接入 `Views/Inspector/InspectorPage`，旧工厂不再创建业务页。树按需加载，勾选多项与焦点分离，取消及反选清空时拒绝导出。表格初测单向绑定不能进入编辑，改用单独的编辑模板后，实际修改 Author 为 `Changed & Checked`。保存框取消、锁定原件、恢复副本复读和禁止覆盖该副本、另存重载并导出 Trailer 均通过。XML 复读新作者、无附加页面，旧输入摘要不变，重试成功后清理恢复文件。
- `InspectorTests` 复跑 `55aff46` 的选页场景，补测无效末组、复读失败、勾选与反选、必需 MediaBox、插入六种对象、修改四种标量和间接字典与数组。`CloseTests` 复跑 `6e6e053` 案例、取消换文档、放弃和隐藏保存。损坏文件打开失败保留当前文档；加载中核对原路径与待加载路径、转发其他文件、隐藏文档冲突，500 页加载中关窗等待后文件可独占打开。
- 两份样本各含页面流、Form 和图片，逐个核对原始与解码二进制、十六进制，图像解码按 `GetCompressedBuffer()`；PNG 复读 1×1、RGB `(11,80,200)`。打开实际窗口，切换 936、1252、UTF-8 和十六进制，重新排版并滚动到末行。17 行与 21013 行两次页面流窗口操作至关闭分别为 60、355 ms，进程私有内存变化 +3063808、−2064384 字节，句柄 −8、0。大样本原流文字超过 512 KiB，末行有着色片段且首行容器已回收。仅为单次观测；格式化、保存和 XML 导出同步执行，极大文件可能影响响应。
- Debug、Release x86 各 0 错误、8 个既有警告。Release SHA-256 `A5E9A49E09AD2057BD30D05331387EE81A0392962A0CE654DA1D87736520688C`。S01、S02、S10、独立导航 12/12、路径预检 29 例、资源管理器真实拖入通过。最近文件独立进程树根 0→3、退出码 0、新增故障事件 0。等待 180 份、取消 6 份可读。
- 16 套通过：`InspectorTests`、`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`UndoBranchTests`、`CloseTests`、`RecentExitTests`、`TaskExclusionTests`、`ConfigurationTests`、`InfoExchangeTests`、`ExplorerDropTests`、`EditorPageTests`、`PatcherPageTests`、`AutoBookmarkPageTests`、`MergeDocumentTests`。未覆盖所有特殊 PDF、跨屏和长时资源变化；初次测试断言失败后强制关闭宿主时出现 MuPDF 终结器访问异常，测试异常分支改为先释放文档，正常退出路径通过。旧文件留至 T4.6，ToUnicode 映射表后置。未关闭 V01～V06。

<a id="encrypted-bookmark"></a>

**T4.1 加密 PDF 书签读取前置复核（2026-12-31，失败，待评审）**

- `e951777` 后，使用 `e670810` 的现有 Release（摘要同上）。临时 x86 STA 程序在隔离目录运行实际 WPF 主窗口，排除原配置和 OCR 组件。用 iTextSharp 生成两份同内容单页 PDF，正文 `Source PDF`，唯一书签 `KnownTitle` 指向第一页 FIT。一份不加密，E 设本次随机生成的打开密码和不同的所有者密码，`STANDARD_ENCRYPTION_128`。仅对临时样本使用已知正确密码，不保存密码。以 `PdfReader` 验证 E 的源标题。程序和样本已清理。
- 未加密对照：打开后阅读器有文档，1 个书签，标题正确。先向无书签的 B 导入 E：0 次密码框，无报错，1 个错误标题且标为已修改，撤销。再正常打开 E：实际 `PasswordEntryForm` 输入正确密码 1 次，阅读器有文档，1 个错误标题，未标修改。使用 `MuPdfHelper.OpenMuDocument` 复用刚验证的缓存并调用相同 `OutlineManager.GetBookmark`，标题正确，未再询问。此后向无书签的 A 导入 E：仍无提示，1 个错误标题且标为已修改。两轮打开及导入均复现，E 摘要不变，没有保存错误结果到 PDF。
- `App/Functions/Editor/Controller.cs` 的 `_LoadBookmarkWorker_DoWork` 在后台直接调用 `MuPDF.Document.Open(path)`，随即读取书签。普通打开随后才在 `LoadPdfDocument` 验证密码，导入书签不走该步骤。仅替换密码弹窗无法纠正已读出的标题。撤回 T3.4 打开与导入结论中涉及该加密场景的部分，保留普通 PDF 和 T3.5 已测结果。不推断所有加密方式均如此。
- **按第 7.2 节申请限定授权：** 仅将 `Controller._LoadBookmarkWorker_DoWork` 的 `MuPDF.Document.Open(path)` 替换为 `MuPdfHelper.OpenMuDocument(path)`，在验证密码后读取书签。保留原 `using`、导入与打开分支、书签解析、内存缓存、编码及异常传递。该入口在 `Functions/`，超出 T4.1 原列两处弹窗替换，不扩大 `Processor/` 算法授权。批准后独立复验 E 的普通打开、冷启动导入、缓存复用、错误重试、取消后保留既有文档及书签和普通 PDF 对照，再按第 7.2 节完成其余任务。

**T4.1 书签读取限定复验（2026-12-31，授权 `e1b9d29`，代码 `244623c`，通过）**

- 产品仅改 `Controller._LoadBookmarkWorker_DoWork` 一处打开调用。`powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 PasswordTests` 以旧密码框实测：普通对照、冷启动导入先错后对（两次）、撤销、重复导入和同路径阅读器（各零次）、取消导入（一次，原文档路径、标题和清洁状态不变）、另一路径阅读器（一次）。复读 `KnownTitle` 正确，E 摘要不变，未在配置中找到测试输入。恢复 `9ab0052` 撤回的 T3.4 对应结论。初轮自动化等待旧后台窗超时，强制结束宿主时出现 MuPDF 终结器访问异常；改用 Dispatcher 定时识别可见窗并在所属线程输入后正常退出。
- Debug、Release x86 各 0 错误、8 个既有警告，Release SHA-256 `0A9CE965892E1D69E8B49256268A9EB632E58BC20B1D75ED117B16272E8CB08E`。S01、S02、独立导航 12/12、路径预检 29 例、`StartupTests`、`NavigationTests`、`EditorDocumentTests`、`SaveDocumentTests`、`UndoBranchTests`、`CloseTests`、`InspectorTests`、`TaskExclusionTests`、`ConfigurationTests`、`EditorPageTests` 通过。关窗等待 180 份、取消 20 份可读。待用 WPF 密码框复跑。

<a id="password-release"></a>

**T4.1 WPF 密码框与资源释放复验（2026-12-31，R05 批准，`f3c2fe3`，通过）**

- `App/Views/Dialogs/PasswordEntryDialog` 使用 `PasswordBox`。`App/Services/WpfDialogService` 在界面线程选择可见所有者并显示窗口。`App.OnStartup` 替换默认 WinForms 服务，保留配置测试在启动前注入的服务。`FileHelper.CheckOverwrite` 在确认框线程读取 Shift，普通覆盖与原位确认分离。处理层只替换第 7.2 节两处密码框，保留原编码、循环和缓存。旧窗体文件保留。
- `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 PasswordTests` 在 editor、extract、render、inspect 四个新进程分别运行。用随机已知密码生成两页 E（单页无法独立拆分），本轮以所有者密码验证。实际 WPF 密码框核对线程、所有者、文件名和初始空值；编辑器书签标题、撤销、冷启动导入、错误后重试、取消后文档保留、缓存通过。提取页和转图片页取消各提示一次、旧目标与输入不变；重试先错后对各两次、同一进程缓存零次、新路径一次，输出各 1 页可复读。探查器请求关窗后取消关闭，再关闭密码框，保留主窗；重试和缓存通过。日志及配置未发现测试密码。普通覆盖以测试界面线程 `SetKeyboardState` 模拟 Shift，连续两份跳过及覆盖各提示 1 次，下一批重置后提示 2 次，已恢复按键状态；未用物理键盘。早期宿主误判单按钮错误提示的按钮编号，强制退出时出现 MuPDF 终结器异常，改正自动化后各进程正常完成场景。
- **修复前（`37006cd`，失败记录 `809606b`）：** 密码取消、错误框关闭后立即以 `FileAccess.Read`、`FileShare.None` 重开输入，书签导入、转换页面和探查器均报 `0x80070020`，仅提取页面通过。普通只读重试可以成功。
- **R05 修复：** 用户取消密码或验证过程中发生异常时，`OpenMuDocument` 通过已有的 `TryDispose` 释放已创建但尚未返回的 `Document`，并保留原异常；成功返回仍由调用方释放。未修改密码判断、编码、缓存、异常语义、其他入口或依赖。实测取消路径，未注入底层释放异常。
- **旧版对照：** 用 `git archive` 独立导出 `244623c`，仅用本机已缓存包还原，Release x86 摘要 `A7012E376E8D780BAB7597446145A3D643B641E3BB2DE2B57228F7F18FD7EFFA`。在临时副本的旧 `PasswordTests` 取消导入后、再次打开之前加入相同的独占读取，首次同报 `0x80070020`，仅在对照宿主中执行 `GC.Collect()` 和 `GC.WaitForPendingFinalizers()` 后成功。临时源码和样本已清理，产品及正式回归均不强制回收。
- Debug、Release x86 各 0 错误、8 个既有警告。Release SHA-256 `74AE4B45EE8C73CBC24BE2F454656E277E9E6CC5D51C8E1351871F94A89909EC`。密码专项在 editor、extract、render、inspect 四个独立进程通过；四入口取消后即时独占重开均通过。21 套相关回归、Release 导航 12/12、路径预检 29 例通过。四入口覆盖真实 WPF 密码框、错误重试、缓存、取消、书签导入、转换、探查器关窗、Shift 覆盖和配置/日志隐私检查。环境字体测试仍输出既有字体警告，不影响退出码。

<a id="bookmark-input"></a>

**T4.2 输入、搜索与条件窗口（2026-12-31，`d5481fb`，开发验收通过）**

`EditorPage.Dialogs.cs` 的三个输入入口共用 `BookmarkInputDialog`，由编辑器所在主窗口拥有；每次新建，关闭或取消返回空值。测试打开临时 12 页 PDF，选中指向第 5 页的书签，核对关闭无变化、复开、确认及撤销后的 XML。旧窗体文件保留至 T4.6。

| 旧窗口 | 新入口、所有者及实测 |
|---|---|
| `ZoomRateEntryForm` | `ChooseZoom`，输入 1.5 后比例为 1.5，支持“保持不变”；空值与 NaN 留窗。拒绝负数及非有限值，零沿用原处理语义。 |
| `NewCoordinateEntryForm` | `ChooseCoordinates`，上下左右、相对/绝对/比例。实测上坐标绝对值 ±1000，空值和 1000.01 被拒；只接受最多两位有效小数。 |
| `ShiftPageNumberEntryForm` | `ChoosePageShift`，两入口分别默认不取/取后续页。±299999 可确认，+299999 后为 300004；目标小于 1 沿用原处理器跳过。空值、−300000 被拒。 |
| `CustomPatternForm` | `AutoBookmarkForm` 自定义菜单使用自身 HWND 拥有 `BookmarkInputDialog`。无效 `[` 留窗；确认 `.*` 与大小写后写入选中样式，改写后关窗不变，复开回显，清空后确认移除模式。 |
| `SearchBookmarkForm` | `ShowSearch` → 主窗拥有的非模态 `BookmarkSearchDialog`，同文档复用。空查询、非法正则和 XPath 显示错误；XPath 仅查找。实测全文与大小写、下一个、选中范围、全部替换、历史和单步撤销。离页关闭并清空引用，复开切 A/B 后强制触发旧按钮，两份 XML 不变。树专项另验 11 项替换及撤销。 |
| `EditAdjustmentForm` | `AutoBookmarkPage` → 主窗拥有的 `BookmarkRuleDialog`，编辑副本。无条件拒绝，取消不写回，复开添加字体、尺寸、位置、页码、文本五种条件，组合筛选与空坐标区间用例通过。 |
| `FontFilterForm` | 同页导入 → 主窗拥有的 `BookmarkFontsDialog`。未选留窗，选后关闭不新增，复开验证全名加字号、去前缀与系列名不带字号；非法 XML 拒绝。 |
| `FontCharSubstitutionForm` | `PatcherOptionsDialog` 保留简繁及三种全半角转换列，新增由选项窗拥有的 `FontCharactersDialog`。甲乙丙/ABC 选后两字联动 BC，确认再开可见；替换行清空后选区不越界，取消保留 ABC，外层取消不写配置。 |

- Debug、Release x86 均 0 错误、8 个既有警告。Release SHA-256 `76A8B29B7323E82D7016A482F619B6878A9B1ABF2A37F042420365995DBC9B04`。S01、S02、独立导航 12/12 正常退出、路径预检 29 例通过。`Tests/RunPageTests.ps1` 15 套通过：`EditorPageTests`、`NavigationTests`、`AutoBookmarkPageTests`、`PatcherPageTests`、`StartupTests`、`BookmarkTreeTests`、`EditorDocumentTests`、`UndoBranchTests`、`SaveDocumentTests`、`CloseTests`、`ConfigurationTests`、`PasswordTests`、`MergeDocumentTests`、`TaskExclusionTests`、`RecentExitTests`。关窗等待 180 份、取消 18 份可读。密码取消四入口即时独占重开通过。
- 测试初轮反射误读样式字段，另一次真实鼠标用例检测到 `DirectUIHWND` 遮挡，失败退出时出现 MuPDF 终结器访问异常。修正字段读取并在测试失败时停止渲染、释放当前编辑器，未放宽遮挡检查；正常重跑真实拖动、双击、滚轮及全部编辑器专项通过。未单独复现修改后的失败退出路径。未覆盖所有输入组合或跨屏 DPI，无新增延期。旧自动书签面板本体留至 T4.3。

<a id="editor-tools"></a>

**T4.3 编辑器浮动面板（2026-12-31，`9ca4d36`，开发验收通过）**

`EditorPage.Dialogs.cs` 的四个入口均使用编辑器所在主窗口拥有的非模态 `EditorToolWindow`，由各自编辑器持有。加载、离页、保存 PDF、关闭和释放时关闭工具窗，清空引用。写入前核对可见性、忙碌状态、书签文档与 PDF 实例。旧窗体保留到 T4.6。未改处理算法、配置、依赖或第三方 DLL。

| 旧窗口 → 新窗口 | 入口、行为及本机验证 |
|---|---|
| `AutoBookmarkForm` → `AutoBookmarkWindow` | `ShowAutoBookmark` 按光标偏移定位，失焦保留；关闭再从页面文字采集一级样式。由浮窗拥有自定义模式和颜色选择；实测颜色取消、正则错误/确认/取消/清空。三级、粗体和 `.*` 区分大小写写入样式 XML，删除再加载回显；损坏列表和取消保留原条件。还原一级后生成 12 条，撤销恢复 3 条。切 A/B 后强制触发旧生成和插入按钮，两份 XML 不变。 |
| `InsertBookmarkForm` → `InsertBookmarkWindow` | `ShowInsertBookmark` 按选区或点击位置定位。保留七种位置、双击确认和标题推断。实测原生文字全选，空标题留窗，Esc 隐藏并撤掉定位标记，焦点返回编辑器；失焦隐藏，复开 Enter 插入 3→4，撤销回到 3。裁剪页 0/90/180/270° 的 XYZ 坐标均为 100,150，保存重开通过。离线 OCR 轮确认识别标题进入浮窗。 |
| `InsertPageLabelForm` → `PageLabelWindow` | `ShowPageLabel` 固定目标页，按光标偏移定位。起始页号 1.5 拒绝，失焦关闭，旧按钮无效。复开取消不置脏；`Old-1` 改为 `New-I`，删除最后一项后复读无 PageLabels。另验新增、区间、撤销、XML 与 PDF 重开、原位拒绝、占用和重试。 |
| `PagePropertyForm` → `PagePropertyWindow` | `ShowPageProperties` 按阅读器坐标定位，每次新建以隔离页面缓存。实测宽 595、字体列表、内容指令含 `PAGE`、资源页；失焦关闭。再开临时图片 PDF，取消嵌套保存框后浮窗保留，导出 1×1 PNG 复读通过、源哈希不变。带窗关闭文档后窗口与引用均清理。 |

- **真实单屏：** 测试进程报告 `screens=1`，144 DPI（150%），工作区 3840×2100 设备像素。页面属性、标签、自动书签、插入书签四窗从空白处真实鼠标拖动，横向位移分别 +75、−75、−75、+75，纵向分别 +65、−65、−65、+65 像素。插入锚点 (1828,431) → 外框左上 (1848,12)。键盘经 HWND 发送按键消息。另用负坐标工作区及按 100/125/150/200% 换算的窗口尺寸检查边界计算，仅属模拟。
- **构建与回归：** Debug、Release x86 均 0 错误、8 个既有警告；Release SHA-256 `3647370F2BB72BA0C9841A8D1DCBE5E5DF3B7EE7F3FFB5543F68C23EDA491245`。S01、S02、独立导航 12/12 退出码 0、路径预检 29/29 通过。`Tests/RunPageTests.ps1` 共 16 套通过：`EditorPageTests`（无组件和本地锁定归档离线 RapidOCR 各一轮）、`UndoBranchTests`、`CloseTests`、`StartupTests`、`NavigationTests`、`ReaderTests`、`InspectorTests`、`BookmarkTreeTests`、`EditorDocumentTests`、`SaveDocumentTests`、`ConfigurationTests`、`PasswordTests`、`TaskExclusionTests`、`RecentExitTests`、`MergeDocumentTests`、`AutoBookmarkPageTests`。等待 180 份、取消 15 份可读；密码取消四入口即时独占重开。
- **失败及复验：** 首轮按键等待超时，测试退出时 MuPDF 终结器访问异常再次出现。测试改为清理所有已打开的编辑器；后续焦点断言和桌面 `DirectUIHWND` 遮挡导致的失败均正常报错退出，未再出现终结器异常。修正主动关闭时焦点返回；保留命中窗口检查，实拖轮完整重跑通过。未逐项实测所有插入模式、样式行拖排和颜色确认。`AutoBookmarkWindow` 的 `ColorDialog`、`IWin32Window`，`EditorToolWindow` 的 `Screen` 和编辑器光标位置仍交 T4.5 复核。
- **验收口径调整（2026-12-31）：** `bdeb3f9` 记录了本机缺第二屏的阻塞。用户随后明确跨屏 DPI 不作为强制验收项，见[第 0.4 节](#gates)。依据上述已有实测，T4.3 开发验收通过。真实跨屏后的窗口大小、锚点、焦点及命中仍未实测。本次仅更新文档，未重跑程序。

<a id="remaining-dialogs"></a>

**T4.4 其余窗口与控件（2026-12-31，`fdbf411`，开发验收通过）**

以下入口均在隔离 Release 副本上验证。除特别注明外，窗口由所在 WPF 主窗拥有，按次新建；编辑类窗口只在确定后提交，取消或关闭丢弃草稿。沿用原配置字段、处理算法、依赖及第三方 DLL，保留旧文件。

| 旧入口 → 新入口 | 输入、结果与验证边界 |
|---|---|
| `AppOptionForm` → 设置菜单、`Function.Options`、字体窗口内的 `AppOptionsDialog` | 按需加载、四项编码、保存开关、默认覆盖、打开方式和快捷方式。实测按需加载和字体编码确认，重置后关窗仍保留，复开重置并确定。重置范围沿用旧窗口。快捷方式改为勾选后确定时创建；未实际写注册表或桌面。 |
| `ReaderOptionForm` → 阅读器菜单 `_Option` → `ReaderOptionsDialog` | 确定后逐编辑器同步阅读器和书签栏。实测 19 磅再改 15 磅，两份文档均为 20 DIP，整页翻页同时启用；重置后关窗未改变已应用值。字号和缩放有输入检查。 |
| `DocumentInfoForm` → 文件菜单 `_Properties` → `DocumentInfoDialog` | PDF 原值与 XML 属性叠加，打开和取消不创建信息节点。标题、作者修改、复开与撤销通过。禁用导入文档属性且存在属性时拒绝保存，原件摘要不变；启用后 3 页样本作者 `original` → `changed`，原位保存、撤销、再保存复读为 `original`。`Functions/Editor/EditModel` 和 `Commands/SaveDocumentCommand` 仅记录原位提交修订号，防止撤销时回落到已修改的 PDF。 |
| `ActionEditorForm.Edit` → `BookmarkEditorView.ShowBookmarkProperties` → `ActionEditorDialog` | 书签标题、默认打开、原始属性、动作及目标。同一书签依次测试区域、命名位置、外部 PDF、网址、启动程序、脚本和无动作，仅改 XML，不执行动作。小数页码留窗且未写入；左 20、上 100、宽 30、高 40 得右 50、下 60。逐项撤销，属性名值、其他节点及清洁状态恢复。XML 属性删除再撤销可能改变排列顺序，初测字符串比较失败，改为比较全部属性及其他 XML。 |
| `SavePdfForm` → `_SavePDF`、默认动作、关窗保存 → `SavePdfDialog` | 使用 `FilePickerBox`、书签副本和 `DocumentSave`。保存框拥有 `PatcherOptionsDialog`，隐藏文档属性页，独立编辑 `Editor` 副本。实测嵌套确认后重开保留，外层取消不写回。F07、F08 复跑手输、浏览、`<作者>` 展开、覆盖拒绝、锁定、取消、重试、跨文档冲突、原位替换与隐藏文档关窗；历史和保存点仍由提交成功回调更新。 |
| `CustomizeToolbarForm` → 设置菜单 → `ToolbarDialog` | 显示开关、拖排或上下移动、逐项可见、显示文字、自定义名称和恢复默认。`Toolkit.Toolkits` 的 12 个 ID 对应 11 个业务入口及 `Options`。保留旧 `Buttons`、`BookmarkEditor` → `Editor`。实测仅两项的旧配置，重置后取消保留两项；再开补齐缺项，移 `Patcher` 至首、改名、只显图标、隐藏编辑器及整栏，JSON 导出不含历史，导回并重启后显示开关、按钮、名称及跳转正确。顺序实测使用上移按钮，未实拖工具栏行。 |
| `UpdateForm` → `UpdateDialog` | 测试宿主指定主窗所有者，离线提供结果，拒绝本地文件地址，网页地址可用；7、14、30 天及禁用确定、再开取消通过。未联网或打开网页。版本请求、比较、自动检查、主页和关于入口留 T5.7。 |
| `RenamePreviewForm` → `RenamePage` → `RenamePreviewDialog` | 只读预览，关闭不执行。重复预览冲突行与无冲突行，后续复制、移动、取消、占用和重试由页面验证。 |
| `PatcherOptionForm`、`DocumentFontListForm` → `PatcherOptionsDialog`、`DocumentFontsDialog` | 修改页及信息交换页打开修改设置；父窗拥有字体及字符替换框。范围 1–3 扫描并添加字体，字体框内打开程序配置、关闭返回继续扫描；重置、取消、确认及字体字符替换回归通过。编码改变时清空旧扫描结果。 |
| `InfoFileOptionControl` → 信息交换页 → `InfoOptionsDialog` | 导入导出设置副本，确认应用，关闭不提交。复测编码、单位、重置、导入导出和基线内容比对。 |
| `MergerOptionForm` → 合并页 → `PatcherOptionsDialog` 内 `MergerOptionsPanel` | 共用页面、阅读、文档属性和标签设置。144 DPI、奇数页补空及子目录选项确认，复开重置后取消保留，文件输出和配置重启通过。 |
| `SourcePdfOptionForm`、`SourceImageOptionForm` → 合并页 `EditSource` → `MergeSourceDialog` | PDF 页码范围和提图设置、图片多选裁剪，确认写入所选行。取消、再开、范围 `10-12` 和图片裁剪回归通过。 |
| `AddPdfObjectForm`、`TextViewerForm`、`ImageViewerForm` → 探查器 `AddObjectDialog`、`StreamViewer`、图片窗口 | 六类新增、标量修改及间接容器保存复读；文本查看只读，四种编码及长流虚拟化；图片缩放及保存，保存框改由图片窗口拥有，复读 1×1 RGB 11/80/200。关闭查看窗不改源文件。 |

- **控件与命令：** 对照旧设计器和调用点，`SourceFileControl`、`TargetFileControl` 使用 `FilePickerBox`；`BookmarkControl` 由自动书签、识别、信息交换和合并页的路径框承接。`ViewerPreferenceEditor`、`PatcherOptionsControl`、文档选项及自动书签条件复用现有 WPF 选项页、规则和字体窗口。`ReportControl` 由 `LogView`、主窗进度、取消和日志按钮承接；恢复本地目录及常用文档、图片输出链接，保留日志文本。设置菜单接入程序配置、导入导出及工具栏。打开、最近文件、导入、保存、属性、选择和编辑命令仍按当前页分派；关闭当前文档与退出沿用关闭保护。全屏命令已作用于可见主窗，实测切换并还原。补齐 Ctrl+G（三页打开设置并取消）、Ctrl+Q（信息交换、识别）、Ctrl+F4（编辑器）和 F11；未逐键实按所有快捷键。
- **验证：** Debug、Release x86 各 0 错误、8 个既有警告；Release SHA-256 `ADD756497EADC1C6386F957E311D542910568EDF45D545113A3FB9A7C38A066B`。`Tests/RunPageTests.ps1` 24 套通过：`EditorPageTests`（无组件实拖及锁定归档离线 RapidOCR 两轮）、`CloseTests`、`NavigationTests`、`SaveDocumentTests`、`EditorDocumentTests`、`ConfigurationTests`、`PatcherPageTests`、`MergeDocumentTests`、`InfoExchangeTests`、`RenamePageTests`、`InspectorTests`、`BookmarkTreeTests`、`UndoBranchTests`、`StartupTests`、`PasswordTests`、`TaskExclusionTests`、`ReaderTests`、`RecentExitTests`、`AutoBookmarkPageTests`、`ExtractPageTests`、`ExtractImageTests`、`RenderImageTests`、`OcrPageTests`、`ExplorerDropTests`。S01、S02 两轮切换通知、独立导航 12/12 退出码 0、路径预检 29/29、密码取消四入口即时独占重开。独立关闭等待 180 份，宿主等待 180 份、取消 5 份均可读。两页系统目录框确认及取消、自动书签颜色取消及确认 RGB 25/75/125 通过。
- **失败及边界：** 配置测试首次把 `ArrayList` 当作数组，修正后往返通过。独立关闭首轮导航超时，启动期间重新取主窗口句柄后通过。真实鼠标轮遇 `DirectUIHWND` 或 `RuneWindow` 遮挡，保留命中检查，无遮挡后全套重跑通过。单屏 144 DPI，跨屏可选未测。未逐个实测所有字段组合、系统选择框、日志链接外部启动或每个工具栏按钮；导航和页面回归另验。测试未改用户配置、关联或快捷方式。
- **交 T4.5：** 对照第 7.3 节重查隐藏 `MainForm`、`ShellBridge`、`WindowStatus`、`Toolkit` 与 `ToolbarOptions` 中旧按钮工厂、配置导出时的窗口几何、版本及产品名、`ShellHelper`、单实例消息、任务与退出；保留 `Functions/Editor` 的撤销及原位修订逻辑。系统文件、目录及颜色框仍涉及 `NativeDialogOwner`、编辑器和自动书签的 `IWin32Window`；另有剪贴板、屏幕、鼠标、默认字体等依赖。单独列出测试宿主及 `ReleaseClose.cs` 的自动化依赖。T5.1 承接程序配置与主题，T5.7 承接更新、关于和主页。本项未批准删除文件或改动 R05 处理层。

<a id="cleanup-review"></a>

**T4.5 初审（2026-12-31，被测 `fdbf411`，未通过；后续见下方复审）**

- [逐文件清单、证据和回退](T4.5-清理前依赖与兼容性评审.md)。在独立归档检查源码、资源、MSBuild、Roslyn 符号、EXE 及 151 个托管或混合 DLL 的引用，另查反射及自动化。`Functions/` 仍有 36 个文件的职责要迁出，7 个测试文件直接读取 `_LegacyMainForm`。`fdbf411` 可独立构建和启动，修复后另定清理前基准。
- **撤回相关场景的兼容结论。** 关闭前手动导出三次均为隐藏窗体 `Normal,0,0,928,768`，正常退出才写对。单屏 144 DPI、宽 3840 像素，独立 Release 按旧字段 `左=3000` 启动，实测窗口左边为 4500 像素，与显示器无交集，退出仍存 3000。S12 既有普通位置和最大化结果不覆盖此例。书签树 F12 未处理，探查器 Ctrl+F4 无接收者；旧 Shift+展开的递归行为和多行编辑需补验。暂停 T4.6，保留既有其他用例结果，进度仍按当时达到推进条件的 43/52 计。
- **本轮验证。** Windows 10 22H2 x64，离线还原，Debug、Release x86 各 0 错误、8 个既有警告。归档 Release SHA-256 `D27B29E032ABEAB077DBC0D84516A02D8AB4C95346CB40C8A8BABED6FAB3CAB7`。清单第 7 节的 11 套专项、独立导航 12/12、路径预检 29/29 通过。临时宿主另验工具栏 12 项及已打开页面刷新。独立进程复读 4 份 PDF、2 份 XML，确认产品版本 `1.1.0.4657`、XML 格式版本 `0.3.3`，宿主产品标识与独立进程不同。未跑清理前后全量对照、100%/200% 或正式包。
- **待确认，尚未授权。** A：仅 `Options/WindowStatus.cs` 和 `Options/ToolbarOptions.cs` 的窗体/按钮解耦，保留配置键值；B：仅 `Model/PdfInfoXmlDocument.cs` 及 R05 下 `Processor/Worker.cs`、`DocInfoExporter.cs`、`PdfPageExtractor.cs` 的产品名和版本来源；C：先补齐窗口和命令行为，范围见清单第 1、2、5 节。本轮仅提交文档，未改产品、测试、依赖及第三方文件。批准后按第 2.1 节登记，复验通过后重新评审；不自动授权删除或发布。

**T4.5 复审通过（2026-12-31，产品 `b9f8cfe`，含补充测试的清理前回退基准 `c08ca6c`）**

- 授权 `c369e4c` 见第 2.1 节。[清单第 7、8 节](T4.5-清理前依赖与兼容性评审.md)记录独立复查与验证边界。`0b2dc0a` 修复可见主窗配置导出、退出与恢复，`9a833d1` 恢复 F12，`ed9deab` 补关闭当前功能及 Ctrl+F4，`5752e2b` 恢复 Shift 递归展开，`b9f8cfe` 补三处多行编辑。`c08ca6c` 补验失败、取消和重试。未动 A、B 受限文件，未删旧文件。
- 独立 Debug/Release x86 各 0 错误、8 个既有警告，归档 Release SHA-256 `21D92D3824B515554C0FFADD290DB326EA4BFF0CDB7B8A128924D506B7973F74`。独立和工作目录合计 24 套通过，含 S01、S02、S12 相关复验、真实拖动及离线 RapidOCR，独立导航 12/12、路径预检 29/29。单屏 150% 的 `左=3000` 独立两轮均为 `(2610,48,3840,768)`，三种启动状态、普通界面和全屏导出六次均正确。恢复 S12、T4.4 相关本机开发结论。
- 一次工具栏重启测试退出超时，随后三次完整配置回归通过；修复前失败断言中止宿主时曾见 MuPDF 终结器异常，正常退出未复现。T4.6 尚需清理授权和全量前测，清理后重新独立构建并对照。100%/200%、正式包及其他发行缺口保留。稳定版继续暂缓。

<a id="cleanup-done"></a>

**T4.6 清理 WinForms（2026-12-31，`ee895fd`，开发验收通过）**

- `d8f55f5` 授权，`37618b0` 记录 `c08ca6c` 前测，`9832ffe` 迁出编辑器等有效逻辑，`434ef82` 按 B 统一产品信息来源，`ee895fd` 实施 A、移除旧窗体及项目引用、同步测试。详见[清理记录、输出清单、失败与复验](T4.6-清理与回归.md)。
- 两次独立源码还原，Debug、Release x86 均 0 错误，警告从 8 降为 4。后测 Release SHA-256 `862E10209E244A637D9E352356A071D1EC9B3A0E73DF3EC8F69AAC43094E7EF9`。产品与独立输出的 146 个托管或混合程序集均未发现 Forms 或集成库直接引用，保留 12 个原始 DLL。测试自动化仍使用 Forms。
- S01～S14、F16 相关用例和迁移专项按清单对照，27 套回归、离线 RapidOCR 两轮、独立导航 12/12、路径预检 29/29 通过。旧配置 19 键两次重启无差异，150% 窗口恢复通过。前测编辑器剪贴板两次失败后通过，中间版本曾遇占用、实拖遮挡及工具栏退出超时；最终独立后测通过。未验正式签名、合并复制、100%/200% 和双系统。稳定版继续暂缓。

<a id="app-theme"></a>

**T5.1 设置与主题（2027-01-01，`c7242e6`，开发验收通过）**

- 复用 `Function.Options` 和“程序配置”。ModernWpfUI `1.0.0-rc.1` 的 `ThemeManager.Current.ApplicationTheme` 以 `null` 跟随系统，其余为 `Light`、`Dark`。只有明确指定浅色、深色时才保存“界面主题”键；缺项或未知文字按系统处理。窗口内立即预览，关闭或取消恢复已确认值，恢复默认选择跟随系统。导入成功后同步切换，禁存、只读、备份和原子写入逻辑保留。
- 首轮深色预览主窗 `#202020`、程序配置仍为 `#FFFFFF`。将未应用窗口样式的派生窗口接入现有 `Window` 资源。更换日志、链接、输入错误和默认书签文字的固定色；书签标记改为半透明底色，文档指定的文字颜色仍按原值显示。阅读器反色和护眼色保持独立。未改变 PDF 处理、依赖、`Options/` 或 `Model/`。

- Windows 10 19045、单屏 150%，Debug、Release x86 各 0 错误、4 个既有警告。`ConfigurationTests` 运行临时副本，旧配置缺项、深→浅→深预览后取消、确认、导出、重新导入旧版和深色、深色与浅色重启、恢复默认后重启、禁存原文件哈希、只读、损坏备份、工具栏、窗口恢复及最近文件通过。抽取主窗、程序配置、书签树、导航和五类既有日志的前景画刷，对照相应窗口底色计算，浅色 `#F3F3F3` 最低 6.69:1，深色 `#202020` 最低 9.02:1。未遍历任意自定义文字颜色、所有选中态或修改系统主题。
- `EditorPageTests` 以 12 页样本核对已显示的书签标题黑白切换、文档未变脏。完整窗口样式曾令页码标签窗实拖 `(2868,9)` 无位移，四浮窗改为仅绑定前景和背景，保留原生边框。原用例复验 `(2871,46)` → `(2796,111)`，四窗实拖和整套编辑器通过。独立 Release 默认编辑器、导航 12/12 与退出 0，Startup、Navigation、BookmarkTree、Password、Inspector、MergeDocument、SaveDocument、Reader、AutoBookmarkPage 通过；浮窗修复后复跑 EditorPage、Startup、Navigation 和独立导航。

<a id="icons-review"></a>

**T5.2 图标（2027-01-01，`c8790fc`，初审受阻，单独评审后开发验收通过，存在延期项）**

- 已查 XAML、项目、资源访问器、按名查找及清单加载点。`Properties/Resources.resx` 与对应访问器在 T4.6 已移除。`PDFPatcher.ico` 仍是应用图标，`pdf_icon.ico` 保留项目内容声明。`App/Resources` 的 117 个 PNG 未发现现行界面直接引用；考虑双系统未验、T5.7 仍需对照旧入口，本轮不删除。
- 沿用 `FontIcon`。修改文档改为铅笔 `E70F`、合并改为叠层 `E81E`、信息交换改为双向箭头 `E8AB`，工具栏共用导航定义。其余导航沿用 T1.3 记录；设置 `E713`、添加 `E710`、空列表居中文档 `E7C3`。首轮图表对拉伸区域缩放导致末图过窄，居中后直接截取控件又受布局偏移影响，改用 `VisualBrush` 和内容边界采样。
- Windows 10 22H2 x64 19045.6466，单屏 150%，Debug、Release x86 各 0 错误、4 个既有警告。Release EXE SHA-256 `477D2FF6EEA926520ED95BFBF7295E8AE16CF7795EE972413DB90390C5AE7162`。`ConfigurationTests` 实际字体 `SEGMDL2.TTF`。浅、深各 12 导航、12 工具栏、2 列表图标，15 个不同字码。字形映射、非空像素与前景对窗口底色检查通过，两张图表逐项查看无方框。独立 Release 默认编辑器、导航 12/12、退出 0，Startup、Navigation、PatcherPage、InfoExchange、Configuration 通过。
- **待复核：** 本机无可用 Windows 11 会话或虚拟机。需在 Windows 11 x64 同一构建上复跑 `powershell -NoProfile -ExecutionPolicy Bypass -File Tests/RunPageTests.ps1 ConfigurationTests`。可将环境变量 `PDFPATCHER_ICON_PROOFS` 指向新的空目录，查看 `Light.png` 和 `Dark.png`，记录系统版本、字体、缺字及语义。双系统为本项必测，V02 不代替本项。未批准延期前暂停 T5.3。

- **单独评审（2027-01-01）：** `99288c3` 登记受阻后，针对“将 Windows 11 图标实测延期至正式发行前，作为独立必测项保留，继续 T5.3”的建议，用户回复“继续”。据此仅延期本项 Windows 11 实测，允许推进 T5.3。环境具备时即补测；不得以 Windows 10、V02 或字体映射结果代替。

<a id="page-layout"></a>

**T5.3 布局与字号（2027-01-01，`0ca0add`，开发验收通过）**

- 外壳负责 16 DIP 页面留白、12 DIP 主要区块间距，页面正文 14 DIP，标题采用 `SubtitleTextBlockStyle`。保留组内控件紧凑间距、字号设置及表格、阅读器自身滚动。按各页所需宽高设置下限，内容宿主按视口大小布局，不足时显示外层滚动条。状态栏优先布置日志、取消及进度，长路径省略并用提示显示完整文本。
- Windows 10 22H2，单屏 144 DPI。`NavigationTests` 打开日志，在 820×480 和最大化下各遍历 12 项，检查页面尺寸、正文和表格高度、滚动到底及最右端、最大化后无多余外层滚动。合并页从滚动原点聚焦屏幕外的生成按钮，自动滚入可见区并反向移动焦点。临时路径含 120 个“档”和中文文件名，进度与取消同时可见，路径提示完整。路径框单独放大至 21 DIP，书签 19 pt、15 pt 及两文档同步通过。未修改系统文本比例，未实测单屏 100%、200%，发行要求保留。
- Debug、Release x86 各 0 错误、4 个既有警告，独立 Release 默认页、导航 12/12、退出 0。Navigation、Startup、EditorPage、OcrPage（未带离线组件）、AutoBookmarkPage、PatcherPage、InfoExchange、MergeDocument、RenamePage、ExtractPage、ExtractImage、RenderImage、Inspector、TaskExclusion、Configuration、ExplorerDrop、Close 通过。微调排除页码行间距后复跑 Navigation、ExtractPage、Startup 和独立导航通过。

<a id="empty-hints"></a>

**T5.4 空状态提示（2027-01-01，`39e33e2`，开发验收通过）**

- 四列表按 `HasItems` 和 `IsEnabled` 显示拖入或添加提示，加载期间隐藏，合并页提示可用图片及文件夹。五个源文件框在空白、可用且未获得焦点时提示拖入或浏览，目标框不显示。编辑器首次启动提示打开文件，探查器保留打开中及失败文件名，增加重试方式。覆盖提示均不参与命中测试。
- Debug、Release x86 各 0 错误、4 个既有警告。TaskExclusion 对四列表逐个验证首次进入、缺失文件、加载、成功及删除最后一行；Navigation 核对编辑器首次启动与打开后、五源框空白、焦点和填入长路径；Inspector 以无效 PDF 核对加载、失败提示和前一文档保留。独立 Release 默认编辑器、导航 12/12、退出 0。Startup、Configuration、ExplorerDrop、EditorPage、MergeDocument、PatcherPage、InfoExchange、RenamePage、AutoBookmarkPage、OcrPage（未带离线组件）、ExtractPage、ExtractImage、RenderImage、SaveDocument 通过。未改处理、配置或拖放分派。

<a id="drop-keys"></a>

**T5.5 拖放与快捷键（2027-01-01，`8124db1`，开发验收通过）**

- `Ctrl+O`、原 `Ctrl+D` 与打开按钮共用外壳命令。编辑器和探查器移除重复绑定。未由弹窗或行内编辑处理的 `Esc` 优先请求取消文件加载、批处理、保存或编辑器离线识别，不强制中断加载。忙时窗口和编辑器拒绝拖入，保留第二实例转发等待。
- 首轮导出测试在启动消息到达前要求按钮可见，断言失败退出后出现 MuPDF 终结器访问冲突。取消判断改用任务状态，立即连发两次 Esc，核对按钮禁用、日志、进度和重试。离线识别首次发送按键时主窗未激活，改为激活并聚焦后发送。资源管理器多选起拖点曾落在“桌面”导航行，临时诊断确认载荷为目录；移除诊断，改为逐次核对实际文件行、窗口及目标命中。最终实拖连续两轮通过。
- Debug、Release x86 各 0 错误、4 个既有警告。独立 Release 默认页、导航 12/12、退出 0。Startup、Navigation、TaskExclusion、BookmarkTree、Inspector、Close、SaveDocument、EditorPage（普通与离线 RapidOCR）、ExplorerDrop 通过。路由按键覆盖编辑器、文本框、探查器和表格打开实际文件框；书签编辑、浮窗及 RapidOCR 取消后剪贴板保护通过。导出取消 0 XML，拆分取消后 5 份可复读，数量依时机变化。实拖覆盖窗口单份及多份（复用首份）、提取、自动书签、探查器、四列表与行排序、书签移入子节点及撤销。未用物理键盘遍历所有焦点组合。

<a id="fullscreen-check"></a>

**T5.6 全屏（2027-01-01，`09d83c3`，单屏通过）**

- 对照 `c08ca6c` 的 `MainForm.FullScreen`、`Functions/FormState.cs`。编辑器命令和 F11 共用可见主窗切换，保存原窗口样式、置顶、导航宽度、日志状态和焦点。全屏时隐藏标题操作区、导航、通用工具栏、日志及状态栏，保留文档栏和退出按钮。文件添加或后台处理开始时自动回到常规布局，使取消和进度可见。忙时禁止新进入全屏。
- Windows 10 22H2、150%、单屏。Configuration 对正常、最小化配置启动后恢复正常、最大化三组，分别通过 Esc、F11、退出按钮往返。9 次 `GetWindowRect` 实测 `(0,0,3840,2160)`，覆盖工作区以外的任务栏区域。原外框、状态、焦点、置顶、导航、工具栏和日志恢复。全屏中导出、关闭后重新启动，普通和最大化均保留 `(64,48,1100,720)` DIP 恢复区域。Startup 独立进程 F11 后第二实例转发 B 并保持全屏，S14 普通、最大化及最小化转发通过。编辑器命令实测隐藏及还原。
- Debug、Release x86 各 0 错误、4 个既有警告，独立 Release 默认编辑器、导航 12/12、退出 0。Configuration、Startup、Navigation、TaskExclusion、EditorDocument、SaveDocument、Close、RecentExit 通过。EditorPage 一轮在外部粘贴 `GetData` 失败，原样复跑通过。`ba51e9f` 独立将已有 `0x800401D0` 重试扩展到同一数据对象的格式和文本读取；未确定原故障 HRESULT。加 250 ms 短时占用后连续两轮通过，另验持续占用复制失败不改文档与快照。该用例覆盖粘贴时占用，未强制定位到具体 OLE 调用。复跑双构建、Startup、Navigation、独立导航通过。
- **可选未测：** 仅检测到一台活动显示器。按第 0.4 节，若有第二台显示器可补查全屏切换、屏幕边界、退出可用性与恢复位置。

<a id="home-update"></a>

**T5.7 主页、关于与更新（2027-01-01，`9faea8b`，开发验收通过）**

- 对照 `c08ca6c` 的 `FrontPageControl`、`AboutControl`、两份 HTML、`MainForm.CheckUpdate` 和 `UpdateForm`。原导航索引 0～11 不变，末尾追加 `FrontPage`。主页提供 11 个业务入口、配置和关于，复用编辑器文件框，支持 PDF、XML、TXT 拖入。显示 PDF 和信息文件历史；确认后按原方法清理源文件、信息文件与文件夹记录，离线路径也可能被清理。关于页使用产品版本、著作权及电邮，保留主页、两个仓库、原授权说明、致谢和 `App/donation.png`。
- 复用原日期、周期及 XML 协议。7、14、30 天且日期早于今天才自动检查；缺日期只排期，禁用值和未知周期不请求。检查器沿用旧地址的主机和路径，改用 HTTPS，后台请求，限制 1 MiB、禁止 DTD，15 秒请求取消。手动窗口可关闭，自动检查失败不打断操作。下载仅由用户点击网页链接触发。未访问服务器、链接或下载，实际 HTTPS 可用性、网络超时及服务端响应未验证。
- StartupTests：独立无参、无效参数、中文空格、多文件、第二实例普通/最大化/最小化和全屏转发；宿主真实打开框、主页拖入、重复历史复用、失效清理取消和确认、授权与捐赠资源通过。替换读取函数，禁用过期零请求，三种周期各请求一次、自动新版提醒、手动旧版/新版、离线、损坏 XML、错误版本、关闭取消和检查中打开文档后退出通过。Configuration 另验周期确认与取消、拒绝本地下载地址、旧配置、两主题 13+12+2 个图标（16 字码）。Windows 11 补验须包含新增主页图标。
- Debug、Release x86 各 0 错误、4 个既有警告。独立 Release 13/13，退出 0。Navigation 两轮按功能、类型、操作与通知核对；820×480 和最大化均 13/13。RecentExit、ExplorerDrop、Password、EditorDocument 通过。EditorPage 首次实拖被 RuneWindow 遮挡，原样重跑通过；未放宽窗口命中断言。路径预检 29/29。回退本项可对照 `fb65595` 的整套外壳、资源和测试，保留用户配置和文档。

**T5.7 后单独复核（2027-01-01，产品和测试 `9faea8b`）：** [旧入口、窗口、命令、S01～S14、F01～F16 对照及回退](T5.7-迁移后功能与发行复核.md)。独立源码离线还原，双构建各 0 错误、4 个既有警告；27 套回归、导航、路径预检和两套真实离线组件加测均通过。旧版生成的 19 项配置两轮重启无差异。另验离线 OCR 集成、Windows 文本提取及独立渲染。V01～V06 和 Windows 11 图标仍未关闭；签名、合并、发行复制、双系统同包、完整缩放、许可及回退演练未完成。维持暂缓发行。

<a id="release-gaps"></a>

### 11.5 尚待验证与发行决定

**当前结论：稳定版发布暂缓。** [T2.6 开发验收记录第 21 节](OCR验证/产品验收/本机验收记录.md)及 `907a9f4` 仅允许继续开发。V01～V06 全部开放；另有独立的 [T5.2 Windows 11 图标实测](#icons-review)须在发行前完成。性能研究按同一记录第 18 节后置，保留首次可用 ≤10 秒、预热 P95 ≤3 秒/页的建议值，首份批量写回仍超建议值。下方历史记录不能替代正式发行验收。

#### T2.6 延期验收清单

2027-01-02 编辑器 `-PartialEditor` 已补齐四处工具窗口拖动隔离，模拟定位和其余专项通过。该模式仍需可显示 WPF 窗口的桌面，不计入完整交互通过数。

2027-01-01 `6b0ca8d` [内部包](PDF补丁丁正式发行准备与验收方案.md#internal-build)通过 13 项导航、六套回归及编辑器部分用例。`-PartialEditor` 仅供受限桌面专项复核，完整剪贴板与鼠标场景仍开放。

2027-01-01 [内部版 OCR 复验](PDF补丁丁正式发行准备与验收方案.md#internal-build)：已修复原深层 TEMP 场景的 TIFF 命名过长问题。160 字符 TEMP 下隔离及清理通过；未解除任意长度路径限制，V01～V06 状态不变。

方案 C [内部打包与本机复验](PDF补丁丁正式发行准备与验收方案.md#internal-build) `594f2e9`：两轮解压启动、导航及退出通过。第二轮常规回归 26/27，编辑器剪贴板保护中止，OCR 工作目录短路径复跑通过，深路径风险保留。正式发行条件不变。

2027-01-01 用户调整排期：V06 真实盘满为中优先级，和 V01～V03 双系统验收一起排到下个版本，届时按下表复测。双系统界面与集成验证同步顺延。V04、V05 仍待合法环境。当前按[发行方案](PDF补丁丁正式发行准备与验收方案.md#tasks)继续方案 C 内部打包及本机回归，保留写入中断模拟和原件保护检查。延期不计通过。

2026-12-30 用户采纳三级验收。下表为唯一延期清单；阶段复核不自动关闭项目。补测时原行登记日期、系统、主包与组件摘要、样本、实测和证据链接。只有真实环境满足关闭条件才能关闭；换包按 8.1 节重验。不得安装旧组件、改变在用系统的网络或磁盘配额、填满工作盘或使用真实原件。

| 编号 | 环境与状态 | 已有证据及风险 | 复测方法与关闭条件 | 复核节点 |
|---|---|---|---|---|
| V01 | Windows 10 22H2 x64 干净普通用户，环境受限 | 开发机已测，可能依赖开发环境 | 无开发工具，从中文含空格路径运行同一最终包；按 8.1 节验收含有包、无包、升级及卸载 | 正式发行验收 |
| V02 | Windows 11 x64 干净普通用户，环境受限 | 尚无目标系统运行证据，原生依赖待核 | 干净实机或虚拟机，记录版本补丁，核对与 V01 同包，各项同 V01 | 正式发行验收 |
| V03 | 双系统断网首启，环境受限 | 已有空缓存离线组件测试，未排除系统环境影响 | 隔离环境首次启动前断网，验证无缓存、无下载、识别、导出、写回及缺件提示，核对网络行为 | 正式发行验收 |
| V04 | 合法 MODI 正向识别，环境受限 | 2026-12-31 两次复核见 11.4 节，x86 COM 缺失，0 种语言，无法确认旧引擎正向识别 | 已有合法 MODI 的隔离系统，单引擎执行下方 T2.6 补测，验证语言、导出、写回、取消及复读 | T3.2、T3.4 前已复核，环境具备即补测 |
| V05 | 双引擎共存，环境受限 | 2026-12-31 首次复核见 11.4 节，真实 RapidOCR 单引擎可用，缺 MODI，未验共存 | 在 V04 环境加入已核实的离线组件，分别指定引擎识别、切换、重启、移除组件再测；无静默切换或配置污染 | T3.4 前已复核，环境具备即补测 |
| V06 | 隔离限容卷空间耗尽，环境受限 | 2026-12-31 `71c160e` 批处理阶段复核仍缺限容卷。目标锁定和 6 例生成中断模拟通过，真实写入、关闭流或提交时空间不足仍有风险 | 仅用可丢弃限容卷，真实耗尽时测 XML、TXT、PDF，新建与覆盖、部分成功 1/2、原件及旧目标摘要、清理、释放空间后重试并复读 | T2.10 后已复核，环境具备即补测 |

<details>
<summary>展开 T2.6 开发验收前的补测、性能和故障记录（历史状态，按记录时间倒序）</summary>

**T2.6 开发验收前补测 `8e6a41b`：** [验收记录第 20 节](OCR验证/产品验收/本机验收记录.md)。6 例生成中断及重试、有包与无包模拟语言切换、隔离首启、真实指定页、83 图、独立渲染及 18 套回归通过。未改产品。V01～V06 均未关闭，下一步独立记录开发验收结论。

**T2.6 批量失败恢复 `d0e2fa1`：** [验收记录第 19 节](OCR验证/产品验收/本机验收记录.md)。真组件导出 XML 和预览写回 PDF，锁定第二个旧目标均显示部分失败 `1/2`，旧目标摘要不变，解锁后原批重试成功 `2/2`。新编译 Release 与第 15 节体验副本均通过。仍缺隔离卷空间耗尽、双系统干净普通用户、断网首启、MODI 和双引擎共存，T2.6 待验证。

**T2.6 性能分析与后置决定 `bcbe778`：** [验收记录第 18 节](OCR验证/产品验收/本机验收记录.md)。百份自动确认基线 43.477 秒中，首次确认前占 39.052 秒。十份单页走 WPF 预览，按钮启用后自动确认，首份约 13.9 秒，比不显示预览多约 9.2 秒。用户允许没有合适方案时后置优化研究。保留 10 秒建议值和全部数据保护，不再以重复同图压测推进任务。后续先评估确认时复用当前页位图。本次仅分析与验证，T2.6 仍待验证。

**T2.6 同一宿主 12 批写回 `bcbe778`：** [验收记录第 17 节](OCR验证/产品验收/本机验收记录.md)。每批 30 份同图，360 份独立渲染与文本复读通过。静置工作集 443.4～649.7 MiB，句柄 366～373，本轮未见持续增长。各批首份 12.904～13.199 秒，仍超建议值。仅验证写回，未改产品；T2.6 待验证。

**T2.6 逐项复核补测 `bcbe778`：** [验收记录第 16 节](OCR验证/产品验收/本机验收记录.md)。50、100 份逐项复核中位数分别为 0.936、3.660 秒。第 100 份 XML 缺失时复核首份即可发现，需保留跨项检查。新版百份同图首次确认 39.052 秒，首份提交 43.477 秒，100 份独立渲染和文本复读通过。未改产品，T2.6 仍待验证。

**T2.6 隐私提醒 `bcbe778`：** [验收记录第 15 节](OCR验证/产品验收/本机验收记录.md)。识别按钮旁常驻原图隐私提醒，XML、TXT 和启用文字输出的日志仍可能含隐藏文字。最小窗口、滚动、有包和无包、关窗与回归通过。最新跨机测试候选为 `bin/OcrPreviewPrivacy/`，摘要见第 15 节。T2.6 待验证。

**T2.6 遮挡补测 `8d4aa97`：** [验收记录第 14 节](OCR验证/产品验收/本机验收记录.md)。白字与批注覆盖的两份空白页曾在写回后泄露文字，现已拒绝。新增五项拒绝、两项允许，双配置、导航、路径、六套相关回归、四套 OCR、真实组件与独立复读通过。可能保守拒绝页脚、倾斜图片及链接等。实测 XML/TXT 仍含隐藏文字。跨机测试以 `bin/OcrPreviewOverlay/` 及第 14 节摘要为准。T2.6 未通过完整验收。

**T2.6 写回可见性 `e1d7e97`：** [验收记录第 13 节](OCR验证/产品验收/本机验收记录.md)。复现三份渲染空白但写回后能搜到文字的 PDF，修复后均拒绝。新增四项拒绝、四项允许，双配置构建、导航、路径、六套回归、四套 OCR、真组件页面、独立渲染及 83 图复测通过。可能保守拒绝可见图层和无交叠的后绘图形；XML/TXT 导出不受此保护。跨机请用 `bin/OcrPreviewVisibility/` 核对摘要。

**T2.6 修复版 A4 压力补测 `bc34ef4`：** [验收记录第 12 节](OCR验证/产品验收/本机验收记录.md)。300 份不同文字的合成页与 300 份同图对照，独立渲染和去空白文本复读均匹配。不同内容组有空格误差。六批预热 P95 2.413～2.436 秒，首份 PDF 写回仍需 45.109～45.752 秒。实机、断网、MODI、空间耗尽等缺口仍在，T2.6 待验证。

**T2.6 同一宿主三批写回 `bc34ef4`：** [验收记录第 11 节](OCR验证/产品验收/本机验收记录.md)。每批 100 份同图 A4，首份提交 42.234～43.762 秒，首次确认前占 37.397～38.761 秒。300 份复读一致，静置后工作集先降后升，长期趋势待测。完整校验和输出保护均保留。

**T2.6 第 6 步独立阅读器补测 `bc34ef4`：** PDFgear 2.1.15.0 搜索“测试”，源图 0/0，首次和重复写回各 1/1。高亮、整词及单字复制通过，详见[验收记录](OCR验证/产品验收/本机验收记录.md)第 9 节。

**T2.6 第 6 步混合尺寸补测 `bc34ef4`：** [一份百页](OCR验证/产品验收/mixed100-book.csv)与[百份单页](OCR验证/产品验收/mixed100-batch.csv)各 1,453 行，逐页 XML、独立渲染和去空白文本复读一致。百份写回首项 20.150 秒，仍超建议值；两组静置 30 秒后宿主工作集未明显下降，子进程均退出。见[验收记录](OCR验证/产品验收/本机验收记录.md)第 10 节，真实磁盘空间不足和跨环境验证仍缺。

**T2.6 第 6 步补测 `b4e16c4`：** [裁切和分片](OCR验证/产品验收/本机验收记录.md)第 7 节，六项拒绝、两项允许。Debug、Release x86 各 0 错误、8 个既有警告。独立导航 12/12、路径 29 例、导航等六套回归、四套 OCR、真实组件页面及关窗、独立渲染及文本筛选器通过。83 图摘要一致，244 行、156 字段和 244 行框全部通过，仍有 4 行空格误差。发现大图资源预检漏读图片流，另项修复。

**T2.6 第 6 步补测 `bc34ef4`：** 修复图片流尺寸预检，直接和嵌套图共 10 例通过，完整 600 DPI A4 按上限拒绝。Debug、Release x86 各 0 错误、8 个既有警告。复跑上一项所列回归均通过，见[验收记录](OCR验证/产品验收/本机验收记录.md)第 8 节。跨环境验收仍缺，T2.7 未开始。

</details>

#### 全项目发行验收跟踪

| 验收项目 | 当前证据或缺口 | 通过时补充 |
|---|---|---|
| 实际鼠标操作 | F11、F16、T3.4、T5.5 和 T5.7 实测窗口与页面拖入、列表调序、书签拖动、双击及滚轮。曾遇剪贴板占用，见 11.4 节 | 两套系统按最终包复验 |
| DPI 与窗口恢复 | 已配置 `PerMonitorV2`，T3.2、T4.3 有 150% 阅读器及浮窗证据。[T4.5](#cleanup-review) 单屏 150% 主窗屏外恢复已修复。100%、200% 及最终包全界面未完成 | 按系统记录 100%、150%、200% 和窗口还原结果；跨屏 DPI 可选 |
| OCR | WPF 批量识别、独立 XML 写回、RapidOCR 编辑器联动已有本机证据；MODI 正向与共存、真实断网、空间耗尽等仍缺 | 逐项关闭 V01～V06，保留同包标识、环境与实际结果 |
| 旧依赖与功能等效 | T4.6 已移除旧界面和产品 WinForms 直接引用。关于、更新及主页已接入，见[功能对照](T5.7-迁移后功能与发行复核.md) | 核对最终包资源和依赖 |
| 正式发行包 | 缺 `App/wmjordan.snk`、`CopyReleasedFiles.js`；签名、合并和复制未验证 | 8.1 节的提交号、文件清单、包哈希与构建记录 |
| Windows 10 22H2 x64 | 已有开发机验证和 F16 历史复验；干净普通用户和最终包未测 | 系统版本、依赖、包哈希、逐项结果和遗留问题 |
| Windows 11 x64 | 仅确认框架兼容依据，未实测 | 系统版本、依赖、包哈希、逐项结果和遗留问题 |
| 许可、分发与回退 | 组件 D 暂缓，[第三方依赖与许可核查](T6.3-第三方依赖与许可核查.md)已登记本地证据，授权、NOTICE、源码提供及替换要求仍待审，最终包回退未验证 | 审核清单、单独分发决定、回退版本及实际恢复结果 |
| 稳定版发布 | **暂缓** | 按 1.3、8.1 节记录验收日期、结论和适用范围 |

#### MODI 补测条件与 OCR 研发记录

- **环境核查：** 本机为 Windows 10 22H2 x64、Office 家庭和学生版 2021 x64。Office 2021 不含 MODI，32 位进程未检测到 `MODI.Document`。`App/Processor/ModiOcr.cs` 还会检查已安装的识别语言。未安装旧版 Office 组件。
- **旧版测试环境：** 只使用已有合法 MODI 及识别语言的隔离系统。先以 x86 进程验证 COM 创建和语言枚举；缺失时保留 V04、V05。禁止自行安装旧版 Office、SharePoint Designer 或 MODI 组件。
- **T2.6 补测：** 无 MODI 时检查中文提示及其他功能；可用合法测试 XML 独立验证 `ImportOcr`。有 MODI 时用可丢弃的简体中文、英文、中英混排扫描件，覆盖单页、多页、指定范围和多文件。分别核对纯文本、XML 导出和 PDF 文本层写回。重开输出，验证搜索、复制、文字位置、页数和页面外观，核对源文件哈希。补测取消、异常、进度与实际输出、失败后重试。分别记录环境、样本、预期、实测及未测项。

<details>
<summary>展开 OCR 路线选择、A～C 研发授权和第 1～6 步原始记录（历史结论不改变当前延期及分发限制）</summary>

- **独立评估（代码 `4c3367e`）：** 见[《OCR 引擎选型与重构评估方案》](OCR%20引擎选型与重构评估方案.md)。优先验证 RapidOCR 离线 x64 CPU 独立进程；Windows OCR 仅在带包标识的部署方式下备选。Windows 10 临时 x86 宿主用简中组件识别 7 张合成图，另以现有 Release 的 `Worker.ImportOcr` 验证 3 份单页 XML、重复写回和异常输入。删除矩阵后输出仍可打开，但已有 OCR 文字在输出副本中丢失；GBK 不能编码的 `𠮷` 复读为 `??`。T2.6 必须检查写回前的 XML 和输出实际文字，另审共享临时目录清理风险。
- **独立验证（`6792ea8`，产品代码 `4c3367e`）：** 见[实测记录](OCR验证/独立验证记录.md)。隔离目录验证 RapidOCR 3.10.1 与三个本地模型，复用七图并扩展 60 图。清晰组去空白 0/2643、字段 108/108，但行框仅 134/180 达标；独立连续十次 A4 预热后中位数 7.742 秒。五页重复导入的文字和渲染复读一致，但单页按行写回出现选区截断，按词或字写回丢空格。暂缓接入。
- **性能和定位实验（`d95e1ab`，产品代码 `4c3367e`）：** 见[第二轮记录](OCR验证/性能优化与文字层定位实验.md)。原参数降速未复现。检测长边限制为 1280 后，临时 x86 宿主与 x64 进程三批各 100 页 PNG 到 XML 的往返 P95 为 1.067～1.094 秒。另测逐页释放和回收 100 页，子进程峰值降至 558.5 MiB。单独修正 PDF 基线、行宽和分段间距，36 张清晰图和 16 张新模板的字段精确框选 156/156。原程序未改，正式接入仍暂缓。
- **研发授权（2026-12-30）：** 用户原话“接受建议继续”，批准[接入方案](RapidOCR%20正式接入实施方案.md)第 1.1 节 A、B、C，D 暂缓。仅允许 `Components/RapidOCR/` 锁定组件、`OcrProcessor.cs`、`Worker.cs` 的 OCR 方法及 `ImportOcrResultProcessor.cs` 的限定调整、会话选择和旧 XML 严格校验，完整路径和限制见第 2.1 节。批量入口先行，编辑器保留 MODI。
- **T2.6 第 1 步（`4c3367e`，Release x86，2026-12-30）：** 独立宿主复制 Release，排除用户配置，进程 `TEMP/TMP` 指向全新测试目录。仅在该目录对无关 `ocr-unrelated.tif` 调用旧 `CleanUpTempFiles`，文件被删除。旧配置默认 2052、分栏开启；设 1033、保留颜色、页码 `2-3`、量化 2、保存图像路径 `test.tif`，用 `AppContext.Save` 保存后新进程 `Load`，前两项保留，后三项为 null、0、null（JSON 中无对应键）。
- **写回基线：** 复用选型实验中、混、英三幅 1400×360 图及逐词 XML，单页 700×180，矩阵 `700 0 0 180 0 0`。调用旧 `Worker.ImportOcr`，MuPDF 去空白复读分别 35/35、65/65、81/81，源哈希及 144 DPI 渲染不变，字体回退 KaiTi。中文重复导入仍为 35 条 `Tj`；从 XML 移除矩阵再导入已有文字的副本，剩 1 个标记、0 条 `Tj`；首字换 `𠮷` 得 `??`。模拟整批同意覆盖，中文、混排先后写同一测试目标，仅余混排。英文单行 `Chapter 1 Text recognition` 框 `(60,70,600,110)`，MuPDF 从 `(33.5,45.5)` 至 `(304,45.5)` 仅选得 `Chapter 1 Text`。以上均为旧版缺陷证据，尚未通过修复验收。
- **第 2 步，临时文件隔离 `5f41047`：** 每页及编辑器位图各自使用独立目录，只清理本次前缀下的文件，移除共享通配删除、隐藏路径删除和固定盘符。Debug、Release x86 各 0 错误、8 个既有警告。以 `Tests/RunPageTests.ps1 OcrWorkspaceTests` 验证两目录互不干扰、外来文件及配置路径保留、无图 PDF 恢复排版方向、缺 MODI 位图异常后无残留。独立 Release 导航 12/12、退出 0，路径预检 29 例及 Navigation、EditorDocument、Configuration、TaskExclusion、Close、Startup 六套回归通过。未验证有 MODI 时的正向识别。
- **第 2 步，批次及写回保护 `bb45dfb`：** `Tests/RunPageTests.ps1 OcrWritebackTests` 构造 800×240 图和两页 PDF，第二页为线条。源、XML 及目标摘要复核，源图尺寸、数量、位置、严格 GBK 校验，暂存后复读隐藏 `Tj`、未选页内容和每页 144 DPI 渲染。验证单份、重复导入、两份同批、17 种异常 XML、10 种非法页码、缺 MODI、后续输入冲突、修改 XML、取消、跳过、锁定及重试。非法第二份未写第一份，原件及受保护目标保持。Debug、Release x86 均 0 错误、8 个既有警告，独立导航 12/12，路径 29 例、临时目录及上述六套回归通过；最后加强摘要和暂存路径复核后重跑两套 OCR、导航、启动及独立导航。
- **第 2 步时的限制：** 旧托管页只逐份传参，曾暂拒绝多文件操作，第 5 步切换 WPF 页面后恢复。已有识别层只接受文字和位置相同的重复写回。暂拒绝加密、无法匹配、缺图或纵排；本机字体回退 KaiTi。定位、选区和书签表单的后续结果见第 4～6 步。
- **第 3 步 `1d66fe5`：** 按[组件说明](Components/RapidOCR/README.md)用 23 个锁定归档在全新测试目录重复离线构建，2,209 个文件共 288,036,642 字节，清单 SHA-256 `DB3976A9E55D5DCB6B190A108841F71023A3D3B7797710995C49912F973F44CA`。`OcrProtocolTests` 覆盖缺包、损坏帧、超限、错序、异常四角，伪进程挂起、超长和截断退出。`Tests/RapidOcrOffline.ps1 -Archives $archives` 验证缺件、篡改、多余文件、空缓存启动、同进程混排和空图、异常退出、取消、重试及正常关闭。该阶段末次 x86 宿主验包至 x64 进程自检就绪 1,813 ms，识别“简体中文测试 2026”，取消至回收 309 ms。首次用外部进程对象读取退出码失败，测试改为退出前持有句柄后通过。Debug、Release x86 各 8 个既有警告、0 错误。独立导航 12/12、路径 29 例、三套 OCR 及上述六套回归通过。尚未在干净系统、系统级断网和 Windows 11 验证。未提交二进制，D 仍暂缓。
- **第 4 步 `1f7a622`：** `Tests/RapidOcrOffline.ps1 -Archives $archives -Samples $samples`，样本根内 `line/`、`extra/`、`opt/samples/` 为实验 PNG，`opt/q1280/`、`opt/unseen/` 为含真值框及字段的实验 XML，仅测试宿主读取真值。另用内建单图验证仅分析、原始彩色 XML、黑白优化 TXT 和独立写回。52 份清晰 PDF 经嵌入图提取、同批进程识别、原格式 XML、源图复算、PDF 命令写回和实际选区复读，整行对识别原文 244/244、固定字段 156/156，未把识别空格误差算成定位误差。
- **额外 31 份：** 原七图及扩展图中其余 24 份：18 份完成写回，`blank`、`ctrl00/01` 无文字，`turn`、`dist00/02`、`layout03` 方向不支持，`ctrl03` 宽 10001 超限，均未提交空结果；`tilt`、`dist03/06/07` 和 `layout02` 的间隙、前景或选区不可靠，仅保留 XML。写回成功不证明复杂版面阅读顺序或识别完整。Debug、Release x86 各 0 错误、8 个既有警告，独立导航 12/12，路径 29 例、三套 OCR 及六套回归通过。未验证有 MODI 的正向识别，未完成两系统验收。
- **第 5 步 `87aa77e`：** 导航序号 2 改用 `OcrPage` 与 `OcrViewModel`，移除旧工厂分支，保留旧文件。已恢复整批接口。`Tests/RunPageTests.ps1 OcrPageTests` 验证无包时中文提示、默认命令不写 PDF、独立 XML 预览取消及确认、语言和重置；加 `-OcrArchives $archives` 验证手动选择 RapidOCR、拒绝未支持语言、切页、任务中关窗返回、互斥、取消、重试、两份识别和 `<源文件名>-out.pdf` 两份预览写回。首次测试在展开前对模板调用 `GetFullPath` 失败，修正为先展开再规范化。配置回归加入 1033、保留颜色和原始结果，多次重启均未持久化引擎、页码或增加字段。Debug、Release x86 各 0 错误、8 个既有警告，独立导航 12/12、路径 29 例、四套 OCR 及上述六套回归通过。未改旧编辑器引擎；Windows 11、MODI 正向识别和独立阅读器尚待补测。
- **第 6 步（被测 `87aa77e`，工具 `9ecb234`）：** 见[本机验收记录](OCR验证/产品验收/本机验收记录.md)、[逐页数据](OCR验证/产品验收/stress300.csv)和[83 图摘要](OCR验证/产品验收/samples.sha256)。独立源码 Debug、Release x86 各 0 错误、8 个既有警告，18 套测试、独立导航 12/12、路径 29 例通过。组件移除与恢复、任务中关窗取消和等待、书签表单、旋转倾斜、Windows PDF IFilter 与独立渲染验证通过。三批各 100 份单页 A4 PDF，预热后两阶段合计 P95 为 2.331、2.829、2.345 秒；整批写回第一份需 43.850～48.347 秒。相同横坐标的分离图可能被旧提图器合并，位置不符时拒绝写回。尚缺 Windows 11、普通用户干净环境、系统断网、合法 MODI、独立阅读器实际搜索高亮复制及其他边界验证。未将 T2.6 标为通过。

</details>
