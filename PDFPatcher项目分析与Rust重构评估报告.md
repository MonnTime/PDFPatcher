# PDFPatcher（PDF 补丁丁）项目分析报告 与 Rust 重构可行性评估

> 分析日期：2026-12-29　　分析对象：`D:/project/PDFPatcher`（master，最新提交 2026-12-28）
> 分析方式：静态分析源码、csproj、依赖 DLL、Git 提交历史，未实际编译运行。

---

## 一、项目概览

| 项目 | 内容 |
|---|---|
| 名称 | PDF 补丁丁（PDFPatcher） |
| 定位 | Windows 平台免费 PDF 工具箱：修改、合并/拆分、书签编辑、图片导出、OCR 书签、字体替换、结构探查 |
| 作者/仓库 | wmjordan（GitHub / Gitee 同步） |
| 技术栈 | C# + WinForms，.NET Framework 4.0，仅 x86，VS2022 SDK 式 csproj |
| 许可证 | AGPL + 作者附加的"良心授权"条款（获益行善；商用收益 ≥1‰ 捐赠） |
| 规模 | 325 个业务 .cs 文件 ≈ 4.7 万行；62 个 Designer 文件 ≈ 2.1 万行；合计约 6.8 万行 |
| 活跃度 | 531 次提交（2021-12 开源至今），2022 年 217 次，2024 年 139 次，2026 年仍有 60 次 |
| 测试 | **无任何测试项目**，无 CI 工作流 |
|
| 输出 | ILRepack 合并为单文件 exe + MuPDFLib.dll / FreeImage.dll 两个原生库 |

## 二、目录结构与模块职责

```
PDFPatcher/
├─ App/                      唯一工程（WinExe）
│  ├─ Program.cs             入口：单实例 Mutex + 消息转发
│  ├─ MainForm.cs            主窗体：功能选项卡容器 + BackgroundWorker
│  ├─ AppContext.cs          全局状态/配置（PowerJson → AppConfig.json）
│  ├─ Commands.cs / Constants.cs  命令 ID 与常量
│  ├─ Tracker.cs             日志与进度上报（桥接 BackgroundWorker）
│  ├─ Functions/  (~1.4 万行) UI 层
│  │  ├─ *Control.cs         各功能页：Patcher / Merger / InfoExchanger / ExtractPage / ExtractImage / RenderImage / AutoBookmark / Ocr / Rename
│  │  ├─ Editor/             书签编辑器（MVC：Controller + EditModel + IEditView，24 个 Command 类）
│  │  ├─ DocumentInspector/  文档结构探查器
│  │  └─ DocumentOption/     文档属性/字体/页面设置对话框
│  ├─ Processor/  (~1.8 万行) 核心处理层
│  │  ├─ Worker.cs           13 个顶层操作的编排入口（1009 行）
│  │  ├─ PdfProcessingEngine 处理器流水线（IDocProcessor / IPageProcessor）
│  │  ├─ ContentProcessors/  18 个页面/文档处理器
│  │  ├─ InfoXmlProcessors/  17 个书签 XML 处理器（含 Undo）
│  │  ├─ ContentParser/      新的内容流解析器（2026-12 新增）
│  │  ├─ Imaging/            位图/调色板/JPEG/TIFF/JBIG2/Wu 量化
│  │  ├─ Mupdf/              MuPDF 渲染结果缓存与扩展
│  │  └─ *.iText.cs / *.MuPDF.cs  双后端实现（书签、导出、图片提取）
│  ├─ Model/      (~6.2 千行) 数据模型：PdfInfoXmlDocument、SourceItem、PageRange、ColorSpaces、PdfPath
│  ├─ Options/    (~1.0 千行) 15 个选项类
│  ├─ Common/     (~5.4 千行) 工具类 + 自绘控件（GlassButton、ImageBoxEx）
│  └─ Lib/                    第三方 DLL（仅二进制，无源码）
├─ doc/                       使用手册（md + 截图）
└─ 使用手册.docx / 更新历史.txt / 授权协议.txt
```

**各层代码量（不含 Designer）：**

| 层 | 文件数 | 行数 | 占比 | Rust 替换难度 |
|---|---:|---:|---:|---|
| Processor（核心处理） | 112 | ~18,400 | 39% | 中～高 |
| Functions（UI） | 91 | ~14,300 | 30% | 高 |
| Model | 59 | ~6,200 | 13% | 低 |
| Common（含自绘控件） | 26 | ~5,400 | 12% | 低～高 |
| 根目录（MainForm 等） | 9 | ~1,700 | 4% | 高（UI） |
| Options | 15 | ~960 | 2% | 低 |
| Designer（自动生成） | 62 | ~20,955 | — | 需重建 UI |

## 三、架构特点

### 3.1 运行模型
- 单实例 WinForms 应用，第二次启动时通过 `WM_COPYDATA` 把命令行参数转发给已运行实例。
- 主窗体用一个 `TabControl` 承载各功能页（`FunctionControl`），按需惰性创建并缓存。
- 所有耗时操作走一个共享的 `BackgroundWorker`；`Tracker` 静态类把日志/进度经 `ReportProgress` 投递回 UI 线程。
- 配置全局静态（`AppContext`），用 PowerJson 反射序列化到 exe 同目录的 `AppConfig.json`。

### 3.2 处理流水线（设计较好的一部分）
`PdfProcessingEngine` 维护 `IDocProcessor` 和 `IPageProcessor` 两个列表，按 `BeginProcess → 逐页 Process → EndProcess` 执行，每个处理器可独立估算工作量用于进度条。这是一套清晰的责任链/插件式设计，**与 UI 无耦合，是 Rust 化最自然的边界**。

### 3.3 书签编辑器（MVC + 命令模式 + 撤销）
书签数据以 XML（`PdfInfoXmlDocument`）为中间表示，编辑操作都是 `IPdfInfoXmlProcessor`，天然支持 Undo（`UndoActionGroup`）。24 个 Editor 命令通过字符串 ID 分发。这部分业务逻辑清晰，但视图层深度绑定 ObjectListView 树形列表和 Cyotek ImageBox。

### 3.4 双 PDF 后端并存
| 后端 | 形态 | 用途 | 引用文件数 |
|---|---|---|---|
| iTextSharp 5.5.14（AGPL） | 纯托管 DLL | PDF 对象级读写、PdfStamper、字体嵌入/子集化、内容流修改、文档生成 | 55 |
| MuPDFLib 2.1.28 | **C++/CLI 混合模式**（8.7MB，内含原生 mupdf） | 渲染位图、文本/结构提取、文档探查 | 49 |

提交历史显示作者正在**从 iTextSharp 迁移到 MuPDF**：2025-06 书签读取改用 MuPDF；2026-06 文档探查器脱离 iText；2026-12 新增内容流解析器并"准备迁移图片提取类"。目前 `OutlineManager`、`DocInfoExporter`、`PdfActionExporter`、`ImageExtractor` 均有 `.iText.cs` / `.MuPDF.cs` 两套实现。

## 四、依赖清单

| 依赖 | 版本 | 性质 | 用途 | Rust 对应 |
|---|---|---|---|---|
| .NET Framework | 4.0 | 运行时（已停止演进） | 整个应用 | 无需运行时 |
| iTextSharp | 5.5.14 | 托管，AGPL | PDF 读写、字体子集 | `lopdf`（对象级读写）+ 自研字体子集 |
| MuPDFLib | 2.1.28 | C++/CLI 混合 | 渲染、结构提取 | `mupdf` crate（官方 C API 绑定）或 `hayro`（纯 Rust 渲染） |
| FreeImage | 3.19 | 原生 | 解码各类点阵图 | `image` crate |
| itextAsian | — | 托管 | CJK 字体支持 | 需自研 CJK CMap 处理 |
| ObjectListView | 2.9.1 | 托管控件 | 虚拟树形列表（书签/文件列表） | **无直接等价物，需自绘** |
| Cyotek ImageBox | — | 托管控件 | PDF 页面缩放平移显示 | 需自绘 |
| HtmlRenderer | 1.5.0.6 | 托管控件 | 首页/关于页 | Tauri/WebView 或简化为原生 UI |
| PowerJson | — | 托管 | 配置序列化 | `serde` / `serde_json` |
| System.Drawing (GDI+) | — | 系统库 | 位图操作（54 个文件） | `image` / `tiny-skia` |
| MODI（Office COM） | 2003/2007 | COM 组件 | OCR（已废弃的技术） | `ocrs` / `leptess`(Tesseract) / Windows.Media.Ocr |
| JBIG2 编码组件 | — | 原生 | 黑白图压缩 | 需评估 jbig2 相关 crate |
| ILRepack | 2.0.34 | 构建工具 | 合并为单 exe | 不需要 |

## 五、代码质量观察

**优点**
- 处理器流水线、编辑器 MVC/命令模式、Undo 体系设计清晰，业务逻辑与 UI 大体分层。
- 文档注释（中文 XML 注释）覆盖较好，命名规范统一。
- 作者持续维护，2025-2026 年仍在做架构级重构（迁移后端、新解析器）。

**问题**
- **零测试**：任何重构都没有行为基线可对比，这是 Rust 重构最大的风险源。
- 静态全局状态多：`AppContext`、`Tracker`、`PdfHelper.PasswordCache`、`__FunctionControls` 都靠静态类共享。
- UI 与业务耦合点：`Worker`（Processor 层）直接引用 `System.Windows.Forms` 弹错误框；`MuPdfHelper.OpenMuDocument` 里直接弹密码框。
- 单文件偏大：`ViewerControl.cs` 1231 行、`Worker.cs` 1009 行、`GlassButton.cs` 1166 行。
- 更新历史中反复出现"崩溃/堆栈溢出"类修复（2025-06 一次修了 5 个崩溃类 bug），说明内存/异常边界处理是痛点。
- 仅 x86：大文件处理时受 2GB 地址空间限制。
- OCR 绑定已淘汰的 MODI，现代系统基本不可用。

## 六、Rust 重构评估

### 6.1 Rust 能带来什么

| 维度 | 现状 | Rust 后 | 收益 |
|---|---|---|---|
| 内存安全 | 有 11 处 `unsafe` 位图拷贝；历史多次崩溃/栈溢出 | 编译期保证，unsafe 仅限 FFI 边界 | 高 |
| 性能 | GDI+ 位图操作慢；x86 |SIMD 友好、x64、无 GC 停顿 | 中～高（图片/渲染/解析类操作明显） |
| 部署 | 依赖 .NET Framework 4.0 + 原生 DLL | 单文件、无运行时 | 中（Windows 用户装 .NET 成本不高） |
| 架构 | x86 only | x64/ARM64 | 中 |
| 现代化 | 运行时停止演进、MODI 已死 | 现代生态、OCR 可替换 | 高 |
| 跨平台 | Windows only | 可选 | 视目标而定（当前用户群是 Windows） |

### 6.2 Rust 重构的代价与风险

| 风险 | 说明 | 等级 |
|---|---|---|
| 规模大 | 6.8 万行 C#，其中 UI ~1.4 万行 + Designer 2.1 万行几乎要全部重写 | 高 |
| GUI 生态差距 | WinForms 的 ObjectListView 虚拟树、RichTextBox、拖放、HTML 渲染、工具栏定制等，在 egui/iced/Tauri 中都要重新拼装 | 高 |
| 字体能力缺口 | iTextSharp 的 TTF 子集化、CJK CMap、ToUnicode CMap 生成，Rust 无开箱即用方案，需自研 | 高 |
| 无测试基线 | 行为正确性只能靠人工对比 | 高 |
| 上游活跃 | 作者仍在频繁提交并处于后端迁移中途，fork 重写将永久分叉，无法再吸收上游修复 | 中～高 |
| 双后端复杂度 | 需同时理解 iTextSharp 和 MuPDF 两套逻辑才能做等价替换 | 中 |
| 许可证 | 原项目 AGPL + 良心条款；重写版若基于其设计/代码属衍生作品，须继续 AGPL 并遵守捐赠条款 | 低（开源场景）/需注意（商用） |
| 学习成本 | 若团队无 Rust 经验，前 1～2 个月产出很低 | 视团队而定 |

### 6.3 Rust 侧可用的 crate 映射

| 需求 | 候选 | 备注 |
|---|---|---|
| PDF 对象级读写/增量保存 | `lopdf` | 成熟，相当于 iTextSharp 的 `PdfReader/PdfObject` 层 |
| PDF 渲染/文本提取 | `mupdf`（绑定）、`hayro`（纯 Rust） | `mupdf` 功能最全但需编译 C 代码；`hayro` 较新 |
| 图像解码/编码 | `image`、`tiny-skia` | 覆盖 PNG/JPEG/TIFF/GIF/BMP |
| 字体解析 | `ttf-parser`、`fontdb` | 子集化需自研或找小众 crate，须验证 |
| 配置 | `serde`、`serde_json` | 直接替代 PowerJson |
| 并发/进度 | `std::thread` + channel，或 `tokio` | 替代 BackgroundWorker |
| OCR | `ocrs`、`leptess` | 彻底摆脱 MODI |
| GUI | `egui`（即时模式，上手快）、`iced`（ Elm 架构）、`Tauri 2`（Web 前端 + Rust 核心） | 复杂列表/树控件均需自绘或组合 |
| 与 C# 互操作 | `uniffi` / `csbindgen` / 手写 P/Invoke | 用于混合方案 |

### 6.4 三种路线对比

| 路线 | 内容 | 工作量（单人） | 风险 | 收益 |
|---|---|---|---|---|
| A. 原地现代化 | 升级到 .NET 8 WinForms；PowerJson→System.Text.Json；MODI→Windows OCR/Tesseract；x64；去 ILRepack 改单文件发布 | 1～2 个月 | 低 | 现代运行时、x64、可用 OCR；解决大部分"老旧"问题 |
| B. 混合架构 | Processor/Model/Options（~2.5 万行，无 UI）用 Rust 重写成库 + CLI；UI 暂留 WinForms 通过 FFI 调用；之后视情况替换 UI | 核心 4～6 个月 | 中 | 先拿到性能与安全收益，可逐模块对照验证，随时可停 |
| C. 全量 Rust 重写 | 全部用 Rust + egui/iced/Tauri 重做 | 12～24 个月 | 高 | 架构最干净、可跨平台；但长期无法合并上游 |

## 七、结论与建议（以性能/架构现代化为目标）

> 注意：本节基于"整体现代化"的目标。若目标只是**界面焕新**，请以第八节的修正结论为准。

**结论：不建议对整个项目做一次性 Rust 重写；建议采用"Rust 核心 + 保留现有 UI"的渐进混合方案（路线 B），或者若目标只是现代化则先走路线 A。**

理由归纳：

1. **UI 占比过高**（约 3.5 万行含 Designer，超过总量一半），而 Rust GUI 恰恰是最弱、最耗时的环节，这部分重写几乎不产生用户可感知的收益。
2. **核心处理层与 UI 解耦较好**（`PdfProcessingEngine`、`IPdfInfoXmlProcessor` 都是纯逻辑），这层才是 Rust 的价值所在，且可以独立成库。
3. **没有任何测试**，必须先在现有 C# 版本上建立"输入文件 → 输出文件"的回归基线，否则任何重写都无法验证正确性。这一步无论走哪条路线都要做。
4. **上游作者正处于 iTextSharp → MuPDF 的迁移中途**，等这轮迁移稳定后再以 MuPDF 为唯一后端做 Rust 映射，可少做一套对等实现。

**若决定推进，建议的顺序：**

1. 先收集 20～50 个典型 PDF 样本，用当前程序跑出各功能的输出，建立黄金文件基线。
2. 从 **Model + Options**（~7 千行，纯数据结构）开始，用 `serde` 建模，1 个月内可完成，用来熟悉工具链。
3. 再做 **Imaging + 内容流解析器**（~4.5 千行），这部分是性能敏感、逻辑独立、Rust 优势最明显的区域。
4. 然后做 **书签 XML 处理器 + 自动书签**（~3 千行），它们不依赖 PDF 后端，只需 XML 库。
5. 最后才碰依赖 iTextSharp/MuPDF 的读写与字体部分，并以 `lopdf` + `mupdf` crate 为基础；每完成一块就通过 FFI 接回 WinForms 替换对应 C# 实现。
6. 全程保持 AGPL 并遵守良心授权条款；如需商用请先与原作者沟通授权。

**什么样的情况下全量 Rust 重写才合理：** 目标是做一个全新的跨平台产品、有 2 人以上的 Rust 团队、投入 1 年以上且不介意与上游分叉——此时可考虑 Tauri 2 + Rust 核心，复用 Web 生态做复杂列表 UI。

## 八、UI 重构专项评估（补充：目标是界面焕新）

> 若首要目标是"界面风格太旧"，而不是性能或跨平台，则第七节的结论需要修正：**重写 UI 是合理的，但 Rust 不是这件事的合适工具。**

### 8.1 现有界面为什么显得旧

从截图与源码可定位到 5 个具体原因：

| 现象 | 根因 | 位置 |
|---|---|---|
| 高分屏发虚、字体模糊 | 清单只声明了系统级 DPI 感知，而非 Per-Monitor V2 | `Common/app.manifest` |
| 工具栏图标小而糊 | 16px 位图图标，不随 DPI 缩放 | `MainForm.resx`（138KB 图片资源） |
| 首页像 90 年代网页 | 首页/关于页是 HTML，由旧版 HtmlRenderer 1.5 控件渲染，超链接为默认蓝色下划线 | `Functions/FrontPage.html`、`HtmlPageControl.cs` |
| 经典灰菜单、Win7 风格控件 | 原生 WinForms 外观，无主题库 | 全局 |
| 列表、树为系统原生样式 | ObjectListView 2.9.1 基于系统 ListView | 41 个文件 |

### 8.2 Rust 在"只换 UI"这个目标下的适配性

| 方案 | 核心代码（Processor/Model，~2.5 万行） | UI 代码（~3.5 万行） | 额外代价 |
|---|---|---|---|
| Rust UI（egui/iced/Tauri） + Rust 核心 | **必须全部重写** | 全部重写 | 无 |
| Rust UI（Tauri） + 保留 C# 核心 | 保留，但需把 C# 作为子进程通过 IPC/HTTP 调用 | 全部重写 | 双运行时、进程间传大位图、打包复杂 |

两者都不划算：为了换 UI 而被迫重写稳定的 PDF 处理核心，或者引入两套运行时的胶水层。**Rust 的优势在核心层，而 UI 恰好是它生态最薄弱的部分**——egui/iced 偏工具风格，要做出现代的 Fluent 质感需要大量自绘。

### 8.3 推荐方案：保留 C# 核心，更换 UI 框架

| 方案 | 外观上限 | 核心代码 | 关键风险 | 工作量（单人） |
|---|---|---|---|---|
| ① WinForms 原地翻新：升 .NET 4.8、Per-Monitor V2、矢量图标、主题库、换掉 HTML 首页 | 中 | 不动 | 几乎无 | 2～4 周 |
| ② **Avalonia 11 重写 UI**（Fluent 主题、内置深色模式、`TreeDataGrid` 可直接替代 ObjectListView） | 高 | 不动 | **必须锁定 11.x**：Avalonia 12 已放弃 .NET Framework，仅支持 .NET 8+，升级即触发 MuPDFLib 问题 | 2～3 个月 |
| ③ WPF + ModernWpf 重写 UI | 高 | 不动 | WPF 本身可在 .NET Framework 4.8 上运行；但 WPF-UI 等较新的主题库要求 .NET 6+，选用时需注意 | 2～3 个月 |
| ④ WinUI 3 / MAUI / Blazor Hybrid | 最高（Windows 11 原生） | 不动 | 强制 .NET 8，而 **MuPDFLib 是为 .NET Framework 编译的 C++/CLI 混合程序集，无法在 .NET 8 上加载**，须从 SharpMuPDF 源码以 `/clr:netcore` 重新编译 | 3～4 个月 |
| ⑤ **WebView2 混合**：WinForms 宿主 + WebView2 全窗口 + React/Vue 界面 | 最高（网页设计自由度） | 不动 | WebView2 控件最低要求 .NET Framework 4.6.2，可留在 net48；但界面与核心之间传递位图有开销，且需同时具备 C# 与前端技能 | 2～3 个月 |

**建议在 ② 和 ⑤ 之间选择**：两者都不必触碰 MuPDFLib。② 是单一技术栈、原生手感、便于长期维护；⑤ 界面自由度最高、复杂列表最容易实现，适合有前端经验的团队。若只想快速改善观感，可先做 ① 作为过渡。

> 运行时约束速查：目标框架停留在 .NET Framework 4.8 → 可选 ①②③⑤；升到 .NET 8 → 需先重编 MuPDFLib，之后 ④ 类方案才可用。

第三方控件替换对照：

| 现有控件 | 使用位置 | 替代方案 |
|---|---|---|
| ObjectListView（41 个文件） | 书签编辑器树、文件列表、探查器树、字体/页面列表 | Avalonia `TreeDataGrid` / `DataGrid` / `TreeView` |
| Cyotek ImageBox + ImageBoxEx | PDF 阅读器、图片查看器 | `Image` + 缩放变换 + 自写平移缩放控件 |
| HtmlRenderer（首页/关于） | `FrontPageControl`、`AboutControl` | 改为原生导航栏与页面，不再渲染 HTML |
| CustomTabControl / FunctionTabContainer | 主窗体功能页 | 侧边导航 + 内容区切换 |
| RichTextBoxEx | 书签标题编辑 | `TextBox` / AvaloniaEdit |
| GlassButton（1166 行自绘） | 全局按钮 | 主题化按钮 |

### 8.4 需要先做的解耦

现有代码有几处 UI 耦合会阻碍换框架，需在重写 UI 前处理：

1. `Processor/Worker.cs`、`MuPdfHelper`、`PdfHelper` 等处理层代码直接调用 `FormHelper.ErrorBox` / 弹出密码窗，需抽象为对话框服务接口。
2. `AppContext.MainForm` 静态引用贯穿全局，需改为依赖注入或事件。
3. `Tracker` 通过 `BackgroundWorker.ReportProgress` 回传进度，需改为事件/通道，以便接入新 UI 的调度器。
4. 书签编辑器已有 `IEditView` 抽象，但 `BookmarkEditorView`、`ViewerControl` 内部直接操作 ObjectListView / ImageBox 对象，需把这部分下沉到视图实现里。

### 8.5 实施步骤

> 已选定方案 ③（WPF + ModernWpf）。面向执行者的逐步操作文档见《UI重构执行方案-WPF与ModernWpf.md》。

| 阶段 | 内容 | 预估 |
|---|---|---|
| 0 | 目标框架 net40 → net48；补 Per-Monitor V2；处理层去除 WinForms 依赖（对话框服务、进度事件） | 1～2 周 |
| 1 | 应用外壳：侧边导航、矢量图标工具栏、浅色/深色主题、日志与进度面板；用原生页面替换 HTML 首页和关于页 | 2 周 |
| 2 | 8 个普通功能页：修改文档、合并、识别文本、自动书签、提取页面/图片、页面转图片、重命名 | 3～4 周 |
| 3 | 书签编辑器（阅读器 + 书签树 + 24 个命令）与文档结构探查器——最难的部分 | 3～4 周 |
| 4 | 各类选项/属性对话框（约 30 个窗体）、高 DPI 与多语言细节打磨 | 2～3 周 |

### 8.6 非 .NET 技术栈为何不推荐

Electron、Tauri、Flutter、Qt 以及 Rust 原生 GUI 都不属于 .NET 生态，新界面与 C# 核心之间只能通过以下方式之一连接：

| 连接方式 | 代价 |
|---|---|
| 把 C# 核心整体重写为目标语言 | 2.5 万行核心代码重写，且需自行实现字体子集化等能力 |
| C# 核心作为子进程，经管道/gRPC/HTTP 通信 | 双运行时打包、进程间需序列化、位图传输慢、安装体积翻倍 |
| 用 .NET 8 NativeAOT 导出 C 接口 | 不支持加载 C++/CLI 混合程序集，MuPDFLib 的托管层无法使用 |

因此在"核心保持 C#"的前提下，这些方案的成本都远高于同进程方案，外观上限却并不比 WebView2 混合更高。

### 8.7 修正后的结论

- **要换 UI：用 C# 换（Avalonia 11 或 WebView2 混合），不要用 Rust。** Rust 在这件事上只会增加工作量，不会提升界面质量。
- 之前第七节关于 Rust 的建议仍然成立，但应当作为**独立于 UI 的后续可选项**：UI 换新之后，如果确有性能或内存安全需求，再考虑把 Processor 层逐步换成 Rust 库。
- 若您坚持想用 Rust 做 UI（例如以学习为目的），则 Tauri 2 是唯一能做出现代外观的现实选择，但必须接受核心层也要重写（12 个月以上）或维护 C# 子进程 IPC 的代价。

---

### 附：分析依据摘要
- 代码行数：PowerShell 对 `App/**/*.cs`（排除 Lib）统计，Designer 与非 Designer 分开计数。
- 依赖引用数：`grep "^using iTextSharp"` = 55 文件，`^using (MuPDF|CLR)` = 49 文件，`^using System.Drawing` = 54 文件，`^using System.Windows.Forms` ≈ 93 文件。
- MuPDFLib 判定为混合模式：DLL 同时含 `mscoree.dll`/`_CorDllMain` 导入与 mupdf 符号，版本描述为 "A wrapped MuPDF library"。
- 迁移趋势：`git log --grep` 匹配 MuPDF/迁移/iText 共 27 条相关提交。
- 测试与 CI：仓库内无 `*test*` 文件，`.github/` 下仅有 Issue 模板。
