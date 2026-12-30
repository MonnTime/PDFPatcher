# OCR 引擎选型与重构评估方案

**版本 1.2 · 2026-12-30 · PDF 补丁丁（PDFPatcher）**

**后续实测：** 见[首轮独立验证](OCR验证/独立验证记录.md)及[性能优化与 PDF 文字层定位实验](OCR验证/性能优化与文字层定位实验.md)。第二轮选用检测长边上限 1280，并在临时 PDF 副本上验证了横排分段定位。产品仍使用原写入器，接入暂缓。第 1～7 节保留 `6792ea8` 初评时的条件和结论，其中“未安装、未实测”均指初评阶段。

评估基准：`feature/wpf-ui`，代码 `4c3367e`，交接记录 `1db18d0`。关联[界面重构执行方案](UI重构执行方案-WPF与ModernWpf.md)第 0.3、1.5、2.1、5、6、8.1、11.5 节。

## 1. 选型决定

**选 RapidOCR 作为下一代离线 OCR 的主方案，采用独立 x64 CPU 进程。Windows OCR 保留为有包标识发行方式下的备选，当前目录版不接入。** 主程序继续使用 C#、WPF、ModernWpfUI `1.0.0-rc.1`、.NET Framework 4.8 和 x86；PDF 解析、文字层写入和文件提交仍由主程序负责。

决定依据按优先级排列：

1. **发行方式。** 现有程序从普通目录运行，目标是同一份发行包覆盖 Windows 10 22H2 x64 和 Windows 11 x64。微软对桌面应用使用 `Windows.Media.Ocr` 明确要求包标识。本机无包标识也能识别，但无法据此承诺两个系统的目录版都受支持。
2. **离线一致性。** RapidOCR 可以固定模型、字典、推理库和参数，适合复测中文、英文、混排及文字坐标。Windows OCR 的可用语言取决于系统组件；本机只有简体中文。部署 RapidOCR 的代价是额外的运行时、模型、内存和再分发审查。
3. **PDF 写回质量。** 两者都能提供文字和位置。现有写回器对坐标、字框高度和字符编码有明确限制。实测发现缺少矩阵仍会生成 PDF，甚至会让输出副本失去原有 OCR 文字。两种方案都必须增加写回前检查和成品复读。

| 决策项 | 本次结论 |
|---|---|
| 下一步验证对象 | RapidOCR `3.10.1`，PP-OCRv6 small 检测和识别，ONNX Runtime CPU，独立 Windows x64 离线组件，详见第 4 节 |
| 兼容策略 | 保留已有 MODI 兼容路径。无可用引擎时禁用新识别，说明原因；仍可将合格的旧 XML 写回 PDF。不得自动安装、联网识别或静默切换引擎 |
| Windows OCR 何时重新考虑 | 产品接受带包标识的部署方式，且已验证语言组件、离线使用、系统更新及两个目标系统上的写回质量 |
| 已确定与待确认 | 已确定验证顺序、进程边界、数据格式和验收办法。RapidOCR 尚未在本机运行，不能给出两者的实测准确率排名。正式采用须通过第 8 节并另行批准 |
| 本次范围 | 资料核验、源码审查、系统自带 Windows OCR 探测、现有 Release 写回实验和文档。未安装组件、下载模型、修改产品代码或依赖；T2.6 仍待实施 |

## 2. 当前程序实际需要什么

### 2.1 三条调用路径

| 路径 | 当前实现 | 重构要保留的行为 |
|---|---|---|
| 批量识别 | [OcrControl](App/Functions/OcrControl.cs) → [Worker.Ocr](App/Processor/Worker.cs#L809) → [OcrProcessor](App/Processor/OcrProcessor.cs#L42) → [ModiOcr](App/Processor/ModiOcr.cs#L122) | 按页码范围提取 PDF 内的图片，最小宽高各 100 像素，尝试合并，按图片位置识别。支持不写文件、TXT 和 XML；多文件按各自源文件名派生结果 |
| PDF 写回 | [Worker.ImportOcr](App/Processor/Worker.cs#L977) → [ImportOcrResultProcessor](App/Processor/ContentProcessors/ImportOcrResultProcessor.cs#L58) | 输入原 PDF 和识别 XML，生成另一个 PDF。无须启动 OCR 引擎。TXT 缺少逐项位置，不能用来写回 |
| 书签编辑器 | [ViewerControl.OcrPage](App/Functions/Editor/ViewerControl.cs#L836) → [OcrProcessor.OcrBitmap](App/Processor/OcrProcessor.cs#L438)；[Controller.CopyText](App/Functions/Editor/Controller.cs#L346)、[复制整页命令](App/Functions/Editor/Commands/OcrPageCommand.cs) | 按当前显示比例渲染页面，缓存识别行。点击按包含关系取行，选区按相交关系取行；保留优先使用原生 PDF 文字、仅用 OCR、复制及书签取词 |

批处理的输入是**嵌入图片及其在页面上的变换矩阵**。编辑器的输入是**渲染后的页面位图**。同一页可能有多幅图、重复引用、裁切或旋转。共用识别接口时，两个调用方各自负责位置换算；首版不把批处理改成整页栅格化。

### 2.2 直接影响选型的旧行为

- [ModiOcr](App/Processor/ModiOcr.cs#L75) 同时检查识别语言和 `MODI.Document`，按词矩形、行号、区域号生成 [TextInfo 和 TextLine](App/Model/TextLine.cs)。[OcrProcessor](App/Processor/OcrProcessor.cs#L58) 直接创建 `ModiOcr`，OCR 页和[编辑器菜单](App/Functions/Editor/EditorControl.cs#L101)也直接检查它。只替换页面按钮会漏掉编辑器。
- [XML 写出](App/Processor/OcrProcessor.cs#L518)有两种粒度：原始结果写行注释及各文字项；优化结果写整理后的文本、区域和方向。两者使用同一组 XML 元素。写回器检查元素和坐标，未检查“原始结果”选项。旧 XML 能否写回应按内容判断。
- [选项](App/Options/OcrOptions.cs)默认语言 `2052`、识别分栏开启。[语言表](App/Constants.cs#L407)有 21 种语言，另有 `0` 表示不使用 OCR。应用语言编号、MODI 内部编号、Windows 语言标签和模型语言代码分别映射，不能按筛选后的下拉框序号保存。
- [编辑器](App/Functions/Editor/ViewerControl.cs#L334)另有语言设置和按页缓存，会在语言及布局变化时清理。新缓存必须区分文档、页面内容版本、位图尺寸、旋转、引擎、模型、语言和影响识别的选项。

## 3. 两种引擎的对比

“Windows OCR”特指 Windows 10 起提供的 **`Windows.Media.Ocr` WinRT API**。本方案不依赖 Windows 11 专有的新一代 AI API、NPU、GPU 或云服务。MODI 仅作为已存在的兼容路径。

| 评估项 | RapidOCR（拟选组合） | Windows OCR | 对本项目的影响 |
|---|---|---|---|
| 部署 | 可将模型与 CPU 推理组件单独随包提供；必须控制下载逻辑 | [微软支持范围](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr?view=winrt-26100)要求桌面应用具有包标识 | 目录版优先 RapidOCR。即使只给 Windows OCR 辅助进程授予标识，也要注册和维护该包 |
| 主程序兼容 | x86 主程序通过标准输入输出调用 x64 进程，避免把 x64 原生 DLL 加载到 x86 | .NET Framework 可调用 WinRT；[微软建议的编译引用](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/desktop-to-uwp-enhance)为 `Microsoft.Windows.SDK.Contracts` | 两者都无须改变主程序位数。编译引用无法解决运行时包标识要求 |
| 语言与离线 | 指定的多语模型涵盖简中、繁中、英文、日文等；韩文等旧选项须单独核对。模型齐全后做断网首启验证 | 通过 `AvailableRecognizerLanguages` 枚举；系统的 [Language.OCR 按需功能](https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/features-on-demand-language-fod?view=windows-11)依赖同语言基础组件 | 界面展示当前实际可用的语言及缺失原因。系统显示语言不能替代识别能力检测 |
| 输出 | 检测四边形、文本、分数；可请求词框及单字框，细粒度框需验证 | [OcrEngine](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrengine?view=winrt-26100) 返回行、词和词矩形；`TextAngle` 可为空，无同等的逐词置信度字段 | 内部保留四角、行、词及可空分数。缺少词框时不得伪造等宽字框或宣称逐字精度 |
| 方向、纠偏 | 所选分类器为文本行 0°/180° 两类；90°/270°、整页纠偏和竖排另验 | [TextAngle](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrresult.textangle?view=winrt-26100) 描述绕图像中心的顺时针角度；多方向文字可能漏识别 | 当前“检测页面方向”“纠正倾斜页面”不能直接映射为同一个开关。没有对应能力时明确提示 |
| 大图 | 有预缩放和检测尺寸限制，须评估小字损失；推理内存可与主进程分开 | 查询 `MaxImageDimension`，本机为 10000 像素，其他系统运行时读取 | 300 DPI A4 的单份 BGRA 位图约 33.2 MiB，600 DPI 约 132.7 MiB。独立进程仍需限制主程序解码和复制 |
| 更新及维护 | 可固定版本并回退，需维护运行时、模型、字典和许可证清单 | 随系统及语言组件变化，应用额外文件少，跨补丁结果需复查 | Windows OCR 的优势是应用侧体积小；RapidOCR 的优势是版本可控 |
| 识别质量、速度 | 本次仅核实接口、发行元数据和模型资料，项目语料未跑 | 已做第 5 节单机小样及第 6 节写回验证 | 其他机器、模型或语料的公开跑分不参加本项目排名 |

**Windows OCR 的部署选择。** 若将来发行 MSIX，或接受 Windows 10 2004 起的[外部位置身份包](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/grant-identity-to-nonpackaged-apps-overview)，可单独评估签名信任、注册、普通用户安装、搬移目录、升级和卸载。用 `GetCurrentPackageFullName` 判断实际调用进程的包标识，再测引擎和语言。现有 EXE 清单中的 `assemblyIdentity` 不能代替包标识。当前不把未打包调用列为自动后备。

## 4. RapidOCR 的具体选型

### 4.1 首轮验证的固定组合

采用 [RapidOCR v3.10.1](https://github.com/RapidAI/RapidOCR/releases/tag/v3.10.1) 的 Python 实现作为首轮参考，源码快照 `b6aaed1`。在单独的 Windows x64 测试目录使用 CPython 3.14 常规版、ONNX Runtime `1.32.0` CPU。主程序不引用 Python。若进入产品，拟将私有运行时和模型打成一个可选组件，让用户无需自行配置 Python 或修改 `PATH`。**增加该运行时和第三方依赖须先获批准**。

| 职责 | 首轮验证文件 | 上游登记 SHA-256 前 12 位 |
|---|---|---|
| 检测 | `PP-OCRv6_det_small.onnx` | `090f04abcd9d` |
| 方向分类 | `ch_ppocr_mobile_v2.0_cls_mobile.onnx` | `e47acedf6632` |
| 识别 | `PP-OCRv6_rec_small.onnx` | `6f327246b503` |

名称及摘要来自[固定版本的模型清单](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/python/rapidocr/default_models.yaml)和[模型许可说明第 6 节](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/python/MODEL_LICENSES.md)。表中缩写只便于识别，尚未下载或校验文件。验证时核对来源及完整 SHA-256，记录解释器补丁号、每个包的版本和哈希、CPU 指令要求、字典来源及配置快照，离线复建一次。

- **基准参数。** 按[该版配置](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/python/rapidocr/config.yaml)先固定 `Global.text_score=0.5`、`Global.max_side_len=2000`、`Det.limit_side_len=736`、`Det.limit_type=min`。默认不返回词框。另跑 `return_word_box=true` 和加开 `return_single_char_box=true` 两组，记录缺框、错位、耗时和内存。针对 300/600 DPI 小字，单独对比提高分辨率或分块，不能把 2000 当作输入图像的硬上限。
- **识别输出。** [主流程](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/python/rapidocr/main.py)已把检测框映射回传入图片，并按返回信息计算词框。解析 `boxes`、`txts`、`scores`、`word_results`，检查数量、空结果和坐标系。只逆变换本程序额外做的操作，避免再次应用引擎内部缩放。
- **离线验证。** [模型加载](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/python/rapidocr/inference_engine/onnxruntime/main.py)和[字典加载](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/python/rapidocr/ch_ppocr_rec/main.py)存在下载分支。显式传入各模型本地路径，确认内嵌字典或提供匹配的本地字典；禁用可视化和字体下载。缺件、校验失败时在加载前停止。在无缓存、无网络环境执行完整首张识别并检查是否尝试联网；仅构造 `RapidOCR()` 无法覆盖[延迟加载](https://rapidai.github.io/RapidOCRDocs/main/install_usage/rapidocr/usage/)。

### 4.2 体积、原生依赖与许可

按 PyPI 发布元数据，Windows x64、CPython 3.14 下四个候选压缩 wheel 的大小如下。数值用于估算分发成本，**未安装、未验证组合兼容性**。

| 包与元数据 | 字节 |
|---|---:|
| [rapidocr 3.10.1](https://pypi.org/pypi/rapidocr/3.10.1/json) `py3-none-any` | 27,292,350 |
| [onnxruntime 1.32.0](https://pypi.org/pypi/onnxruntime/1.32.0/json) `cp314-cp314-win_amd64` | 17,123,630 |
| [opencv-python-headless 4.13.0.92](https://pypi.org/pypi/opencv-python-headless/4.13.0.92/json) `cp37-abi3-win_amd64` | 40,070,414 |
| [numpy 2.4.6](https://pypi.org/pypi/numpy/2.4.6/json) `cp314-cp314-win_amd64` | 12,450,334 |
| 合计 | 96,936,728（约 92.45 MiB） |

这四项未覆盖解释器、Pillow、Shapely 等全部依赖。打包时逐项清点 wheel 内已有的模型，避免重复计入。最终记录压缩包、展开目录和运行中临时空间三种大小。[Python 3.14 的 Windows 支持范围](https://docs.python.org/3.14/using/windows.html)和 [ONNX Runtime 安装说明](https://onnxruntime.ai/docs/install/)提供初筛依据；两个目标系统都要核实 x64 VC++ 运行库，保留主程序依赖的 x86 运行库。

**为什么不直接给主程序加 C# NuGet 包？** [RapidOCRLib 0.9.5 的发布清单](https://api.nuget.org/v3-flatcontainer/rapidocrlib/0.9.5/rapidocrlib.nuspec)提供 `netstandard2.0` 和 `net8.0`，依赖 Emgu.CV `4.12.0.5764` 和 Microsoft.ML.OnnxRuntime `1.24.4` 等。目标框架与 x86 原生运行库是否齐全是两个问题；[该版 Emgu.CV](https://www.nuget.org/packages/Emgu.CV/4.12.0.5764/License)还涉及 GPLv3 或商业许可。不能将 Python 版的模型、词框能力和实测结果直接移用于 C# 包。若私有运行时的体积不可接受，再把 C# 版作为单独组合重测。

**再分发前必须确认：**

- [RapidOCR 源码](https://github.com/RapidAI/RapidOCR/blob/v3.10.1/LICENSE)及上述登记模型按上游声明适用 Apache-2.0，分别保留代码与模型权利人、来源、许可证、适用的 NOTICE 及修改说明。字典、字体和外部模型不在该模型声明范围内。[ONNX Runtime](https://github.com/microsoft/onnxruntime/blob/v1.32.0/LICENSE)为 MIT，保留其声明并核查所带第三方组件。
- 核对 Python 及每个实际打包的二进制文件。例如 [OpenCV wheel 的 FFmpeg](https://pypi.org/project/opencv-python-headless/4.13.0.92/) 与 [Shapely 的 GEOS](https://pypi.org/project/shapely/2.1.2/) 涉及 LGPL；检查许可文本、相应源代码提供及替换要求。进程隔离不会免除分发义务。
- 结合本仓库 [README](README.md) 和[授权协议](授权协议.txt)核对修改、再分发及第三方条款，禁止自行改写原授权。未完成审查时只做获准的内部实验，不发布组件。Windows 方案只调用系统 API，不复制系统 OCR 文件或语言包。

## 5. Windows OCR 本机实测

### 5.1 条件与方法

Windows 10 家庭中文版 22H2 x64，`10.0.19045.6466`，i5-12600KF，约 32 GiB 内存，.NET Framework `Release=533325`。独立临时 C# 控制台宿主声明 `.NETFramework,Version=v4.8`，编译为 x86，MTA，使用系统 WinRT 元数据。未更改项目引用，未注册身份包。

- `GetCurrentPackageFullName` 返回 `15700`（[APPMODEL_ERROR_NO_PACKAGE](https://learn.microsoft.com/en-us/windows/win32/debug/system-error-codes--12000-15999-)）。仅枚举到 `zh-Hans-CN`，`zh-CN` 同样报告支持；`en-US`、`zh-Hant-TW` 不支持。`MaxImageDimension=10000`。32 位进程未检测到 `MODI.Document`。
- 全部样本使用 `OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"))` 创建的同一引擎。**英文及混排结果反映简中引擎表现，未测独立英文语言包。**
- 七张图均为新生成的黑字白底位图，重建方法见附录 A。将 BGRA8 像素复制进 `SoftwareBitmap`，每图连续执行 `RecognizeAsync` 六次，记录第一次的识别行、词数和角度，取后五次耗时中位数。六次返回的全文一致。计时排除绘图、输入转换、PDF 读写和界面更新。
- 比较首轮 `Lines[].Text` 与参考文本。双方做 Unicode NFC 规范化，去掉空白，保留大小写和标点。字符错误率 CER = 最小编辑距离 ÷ 参考字符数；空白页单看误识别数。此口径会掩盖空格及换行问题，另查阅读顺序和复制效果。

### 5.2 结果

| 输入 | 行 / 词 | 返回角度 | 编辑距离 / 字符数 | CER | 后五次中位数 |
|---|---:|---:|---:|---:|---:|
| 简体中文 | 3 / 35 | 0° | 0 / 35 | 0% | 11.8 ms |
| 英文 | 3 / 20 | 0° | 3 / 81 | 3.70% | 22.6 ms |
| 中英数字混排 | 3 / 40 | 0° | 8 / 65 | 12.31% | 15.5 ms |
| 混排顺时针倾斜 5° | 3 / 40 | 4.8° | 9 / 65 | 13.85% | 25.7 ms |
| 混排顺时针旋转 90° | 0 / 0 | 空 | 65 / 65 | 100% | 10.2 ms |
| 空白图 | 0 / 0 | 空 | 0 个误识别 | 不适用 | 4.1 ms |
| A4 300 DPI，混排重复 12 组 | 36 / 480 | 0° | 96 / 780 | 12.31% | 189.5 ms |

创建引擎用时 1.7 ms，首张首次调用 31.4 ms。整个测试进程峰值工作集 229.9 MiB，包含绘图、缓冲、运行时及 OCR，不能当作引擎独占内存。重复排版的 A4 图只用于观察尺寸和耗时。尚未测真实扫描噪声、大批量、Windows 11 或带包标识的发行环境。

**对产品的影响：** 中文行返回了汉字间空格；`2026-12-30` 去空白后为 `2026一12一30`，`1,234.56` 为 `1，234·56`。直接替换所有“一”或中点会改错正文，应保留原始结果并单独统计关键字段。旋转图与空白图都返回零行，不能将零行自动解释为成功，更不能据此覆盖已有文字层。

## 6. 旧 XML 与 PDF 写回实测

### 6.1 条件与结果

在 `4c3367e` 的 `bin/Release/` 独立副本中，用临时 x86 宿主调用现有 `Worker.ImportOcr`。被测 `PDFPatcher.exe` 的 SHA-256 为 `2F637E2734A7D4EB16EF1A3F0788DD001043A161584D257BA7C2CE4004DE4C36`。分别将中文、混排、英文图嵌入新的 700 × 180 pt 单页 PDF，整页只有一幅 1400 × 360 图片。把第 5 节角度为零的每个 `OcrWord` 写为一个 `内容` 元素，左、上向下取整，右、下向上取整。未调用 `Worker.Ocr`，未经过正式页面。最小结构示例：

```xml
<PDF信息>
  <识别结果 页码="1">
    <图片 宽="1400" 高="360" 矩阵="700 0 0 180 0 0">
      <内容 文本="第" 左="67" 上="70" 右="110" 下="113" />
    </图片>
  </识别结果>
</PDF信息>
```

用 iTextSharp 复读页数、重建标志、内容流和 `Tj` 文本绘制指令；用 MuPDF 读取文字，并比较源与目标在 144 DPI 下的 BMP 字节哈希。测试均另存到新路径。

| 场景 | 实测结果 | 设计结论 |
|---|---|---|
| 三份按词写回 | 各 1 页，无重建；35 / 40 / 20 条 `Tj`，均有 `3 Tr` 隐形文本。去空白后分别与输入 XML 的 35 / 65 / 81 字符一致，渲染一致，源文件哈希不变 | 写回保留了 OCR 识别错误。与 XML 一致只能证明这一步的文本传递 |
| 中文再导入一次 | 仍为 35 条 `Tj`、1 个 `XXOcrResult` 标记，渲染一致 | 继续验证同页多图、多页和已有其他文字层，不能只测首次导入 |
| 中文按词与按行对照 | “一”的词框仅高 4 像素，邻字高约 43 像素。逐词写回后 MuPDF 将“第”“一”“章…”分成多行。按三行分别取并集、拼接中文后，3 条 `Tj` 复读为预期三行，渲染一致 | 保留原始粒度；另测优化行框、标点基线和搜索命中位置，不能只算去空白 CER |
| 从中文 XML 删除 `矩阵` | 输出仍可打开、渲染相同，保留 `XXOcrResult` 和 `3 Tr`，但 `Tj=0`。以已有 35 条文字的 PDF 为输入再做此测试，输出文字也变成 0，原输入副本未变 | **必须在调用写回器之前验证 XML，拒绝缺失矩阵和空替换；生成后必须核对实有文字** |
| 首字改成 `𠮷` | 输出仍有 35 条 `Tj`，该字复读为 `??` | 当前 [GBK 写入逻辑](App/Processor/ContentProcessors/ImportOcrResultProcessor.cs#L203)不能完整承载任意 Unicode。写回前严格检查编码，提供保留 Unicode XML 的选择 |

MuPDF 在本机报告 `STSong-Light` 缺失并回退到 `KaiTi`，另有系统字体解析警告。以上是内容流、文本提取及渲染检查；尚未覆盖阅读器实际搜索、复制、选择框精度、跨系统字体及人工视觉验收。Debug 写回分支不加 `3 Tr`，外观验收使用 Release。

### 6.2 坐标约定

1. 引擎交付**相对于传入位图**的文字四角，原点在左上，向右、向下为正，坐标用浮点像素。Windows 的 [BoundingRect](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrword.boundingrect?view=winrt-26100) 在 `TextAngle` 非零时，先按文档绕图像中心顺时针旋转矩形的四个角，再映射回源图。角度为空保留未知状态。
2. 记录调用方裁剪、补边、旋转、纠斜、缩放和分块的变换，按相反顺序恢复至原图。核对提图器已应用的翻转和页面旋转。旧 XML 只表达矩形及横纵方向，斜框取外接矩形会扩大选区；偏差过大时允许导出文本，阻止未经验证的位置写回。
3. [XML 矩阵](App/Processor/PdfHelper.cs#L524)沿用每个 `ImageDisposition.Ctm` 的 `a b c d e f` 六值，宽高为原始图片像素尺寸。对未额外变换的源像素 `(x,y)`，令 `u=x/宽`、`v=1-y/高`，PDF 点为 `(a·u+c·v+e, b·u+d·v+f)`。这是验算公式；XML 仍存像素坐标，由导入器处理纵轴和矩阵，避免重复翻转。
4. 例：上例“第”的左下基点 `(67,113)` 映射为 `(33.5,123.5)` pt。实测内容流含 `0.5 0 0 0.5 0 0 Tm` 和 `67 247 Td`。编辑器直接按页面位图命中，再映射至视图逻辑单位，不能套用批处理矩阵。[Bound](App/Model/Bound.cs#L34) 的构造顺序为左、下、右、上。

## 7. 拟实施的重构边界

### 7.1 进程与接口

```text
WPF 识别页 / 书签编辑器                         主程序 net48 x86
  ├─ 输入、任务互斥、取消、进度、历史、输出预检
  ├─ 提取图片或渲染页面，保存页码、图像位置、坐标变换
  ├─ 统一识别接口 ──┬─ 原 MODI 适配（已有安装）
  │                └─ 本地进程客户端 ⇄ RapidOCR x64 CPU（可选）
  └─ 原始文字与位置 → 排版整理 → TXT / XML / 编辑器取词
旧 XML 或新 XML → 独立校验 → 原写回器 → 临时 PDF → 复读 → 确认提交
```

拟在 `App/Services/` 增加识别能力查询、识别请求、结果和进程客户端。WPF 页面只读取能力和发起任务。接口最小约定：

| 项 | 内容 |
|---|---|
| 能力查询 | 引擎标识、协议版本、运行时及模型版本、实际语言、输入限制、方向与纠偏能力、可返回的框粒度、不可用原因 |
| 请求 | 任务 ID、请求 ID、位图尺寸、无损 PNG 字节、语言、所需粒度和允许的预处理。文档标识、页码、矩阵、目标路径由主程序保存 |
| 返回 | 相同请求 ID、实际输入尺寸、按阅读顺序的行及可选词项；每项含原文、四角、方向、可空分数。保留原始框与归一化结果，日志默认不输出正文 |
| 结果状态 | 成功有字、无字、语言或能力缺失、取消、超时、进程退出、无效返回、识别失败分别记录。无字不生成会清空已有内容的替换页 |

- 首版按任务启动一个进程，单请求串行，整批复用模型，任务结束释放；编辑器按需启动、闲置退出。先握手校验协议和模型。使用重定向标准输入输出，消息为长度前缀、UTF-8 JSON 头及可选图像字节，标准错误单独异步读取。限制图像像素数、消息长度、返回项数和超时；拒绝未知请求、尺寸不符、非有限值和越界坐标。
- 只能启动安装目录清单内的固定程序，使用独立工作目录。不向子进程交付 PDF 原件、密码或写回路径，不启动本地网络服务，不上传图片。取消时停止派发、请求中止，超过宽限期只结束本任务创建的进程并回收管道。晚到结果按任务 ID 和文档版本丢弃。
- 复用 `OperationRunner`、`Tracker` 和外壳关窗流程。当前阶段显示页/图进度，整批按已提交或已跳过的目标计数；仅预览时按处理完成的输入计数。取消、单页失败、工作进程异常不得补齐进度。切换文档、改变缩放或关闭窗口后禁止写入失效视图。

### 7.2 界面与配置

- T2.6 保留两个独立操作：“识别图像文本”和“写入 PDF 文档”。识别结果路径为空时维持仅分析行为；TXT 明示仅供阅读，写回入口仅接受合格 XML。对多选明确逐份预览 XML 及 PDF 目标。未具备引擎选择能力前不显示虚假可选项。
- `AppConfig.json` 的[文本识别设置](App/ConfigurationSerialization.cs#L46)、语言编号和原有选项含义不变。缺少对应语言时保留原值并提示，不擅自改为列表第一项。新增引擎偏好需单独评审；获批前不新增持久化字段。旧配置首次运行仍尊重已有 MODI 选择。仅在用户明确选择后启用新引擎。
- 原始结果绕过优化；分栏、目录标点、空白压缩和删除汉字间空格仍由主程序处理。保留黑白转换选项，按引擎验证实际输入。能力不支持时说明限制并保留配置；不启用旧版隐藏的尺寸量化和保存处理后图片选项。

### 7.3 数据保护和必须另审的风险

| 现状或风险 | 进入正式实现前的要求 |
|---|---|
| [OcrProcessor](App/Processor/OcrProcessor.cs#L42) 在系统临时目录按 `ocr-*.tif` 批量清理；另有 `SaveOcredImagePath` 删除分支，Debug 存在固定盘符路径 | 禁止在用户共享临时目录直接做旧识别实验。旧引擎先在隔离环境验证；正式改造只清理本次创建的目录和文件，用无关同名样本确认不会误删。涉及处理层的修改按 R05 先审批 |
| [Worker.Ocr](App/Processor/Worker.cs#L825) 在补全目录和扩展名前检查覆盖；[旧多文件写回](App/Functions/OcrControl.cs#L210)向每份输入传入同一目标参数 | 先展开所有实际路径，输入集合包含整批源 PDF 和 XML。复用 `BatchPathPreflight`，拒绝源目标相同、后续输入冲突、同名输出、目录冲突和重解析点。多份目标无法唯一确定时阻止执行 |
| 写回器用 `FileMode.Create` 打开输出；处理到一页时先清除旧识别标记，再读取图片项 | 在同卷独立目录生成，写入前禁止 DTD 和外部资源，限制 XML 大小；检查页码存在且不重复、图片宽高正数、六个有限矩阵值及非退化变换、非空文字、有效矩形及 GBK 严格往返。页图不匹配、缺项、空替换和不可编码字符给出具体页码并停止 |
| `Worker` 可能捕获异常后返回，旧消息判断无法发现没有文字的可读 PDF | 校验导出的 XML/TXT；复读 PDF 的页数、原内容、文字、位置和外观，复测重复导入。确认覆盖后才用 `File.Replace`，新文件用 `File.Move`。失败或取消保留源及旧目标，报告已提交部分，不把临时路径写入历史 |

**需审批的最小变更：** 如复用旧识别流程，拟在 `App/Processor/OcrProcessor.cs` 抽出引擎调用、隔离临时文件及处理位图入口；保留 `ModiOcr.cs` 作为兼容实现。优先在调用方保护 `Worker.Ocr`、`Worker.ImportOcr` 和 `ImportOcrResultProcessor`。独立 x64 组件及其运行时须明确与 R01、R02 的适用边界。涉及 R03 配置、R05 处理层、`App/Model/`、`App/Options/` 或发行脚本时，先列出逐文件差异、测试与回退方案，取得用户确认并更新执行方案第 2.1 节。当前没有上述接入授权。

## 8. 验证计划与采用条件

### 8.1 共用样本和判定方法

首轮先复跑附录 A 的七图，确认接口、语言和坐标。正式比较使用同一批可丢弃合成样本，保留真值、页码、字框、阅读顺序、输入哈希及运行参数。不得用真实原件或将样本发到外部服务。

| 分组 | 最少数量 | 核查重点 |
|---|---:|---|
| 简体中文、英文、中英混排 | 各 12 页 | 不同字体与字号、日期、金额、版本号、连字符、序列号，中英空格单独计分 |
| 版面及图片位置 | 8 页 | 双栏、表格、目录点线、竖排、同页多图、分片、重复引用、裁剪和非零偏移 |
| 变换和降质 | 12 页 | 90°/180°/270°、正负倾斜、低对比度、噪声、黑白与彩色、150/300/600 DPI |
| 对照与异常 | 至少 4 页，另做故障注入 | 空白、纯图、已有文字层、超大页；损坏 XML、缺模型、缺语言、目标锁定、工作进程退出、取消及重试 |

分别记录两种引擎的原始输出和整理后结果。按语言分组汇总 `Σ编辑距离 / Σ真值长度`，另报保留空白的错误率、关键字段整串匹配率、漏行、误识别和阅读顺序。Windows 缺少指定语言包时记“环境缺失”，不能用简中识别英文代替英文组。记录引擎调用与端到端两种耗时，分开冷启动、预热后中位数和 P95；分别记录主进程、子进程及同一时刻合计的峰值工作集。

### 8.2 建议验收线（待评审，非实测成绩）

1. **部署与离线。** 同一套文件和哈希在两套目标系统的普通用户、含中文及空格的目录、无开发工具、无网络、首次启动条件下运行。无自动下载；组件缺失时其他功能和合格 XML 写回正常。记录实际包体、运行库及许可清单。
2. **识别与位置。** 清晰中文、英文各组 CER ≤ 2%，清晰混排 ≤ 3%；预先标注至少 100 个关键字段，整串匹配率 ≥ 98%。清晰横排真值行与预测行一对一匹配，至少 95% 的真值行交并比（IoU）≥ 0.70，漏行计未达标。旋转、竖排、倾斜和降质单列结果，未通过的能力不得默认开启。
3. **写回。** 对支持的样本逐页复读，目标页数、书签、表单和可见渲染符合预期，未选页及原有其他文字不变；核查搜索关键字、复制顺序、框选位置、重复写回、缺矩阵和 GBK 负例。源文件及应保留的旧目标哈希全部相同。任何误删、静默损字、错页、空写回或失败冒充成功都阻止采用。
4. **性能与恢复。** 在记录的参考机上，建议 300 DPI A4 预热后端到端 P95 ≤ 3 秒/页，首次可用 ≤ 10 秒。100 页连续运行并重复三批，记录峰值和批后内存，检查 x86 地址空间、句柄与残留进程。取消后建议 5 秒内停止新识别并回收子进程；文件提交中按已有安全关窗规则等待。超出预算时先定位渲染、传输、推理或写回耗时，再调整模型或参数并重跑。

### 8.3 实施顺序及回退

以下是本评估内部检查项，不新增或替换界面执行方案的 52 个任务。

| 编号 | 状态 | 已有证据 / 下一步 |
|---|---|---|
| OCR-01 调用链 | 已审查 | 识别、写回和编辑器三条路径，见第 2、7 节 |
| OCR-02 部署与许可 | 已初审 | 已核对官方支持、候选版本和许可；实包清单与再分发仍待审 |
| OCR-03 统一样本 | 部分完成 | 原七图、60 张扩展图和第二轮 16 张新模板已测，实际 PDF 裁剪、分片等仍需补测 |
| OCR-04 双引擎实验 | 部分完成 | [双引擎逐图数据](OCR验证/results.csv)；第二轮 RapidOCR 检测长边上限 1280，临时宿主三批各 100 页往返 P95 均低于 1.1 秒。产品端到端、Windows 11、物理断网和对应语言包待测 |
| OCR-05 写回 | 原型部分通过 | [第二轮实验](OCR验证/性能优化与文字层定位实验.md)中，横排分段定位精确框选 156/156 个字段，五页重复导入及变换选区通过。旧写入器仍有截断问题，实际阅读器和编辑器待测 |
| OCR-06 选型 | 接入暂缓 | 保留 RapidOCR x64 CPU 首选。评审复杂版面、字体、旧 XML 兼容性、资源需求和许可后再决定接入 |

**建议下一步：** 按[《RapidOCR 正式接入实施方案》](RapidOCR%20正式接入实施方案.md)第 1、6、8 节评审独立组件、旧 XML 定位复算和处理层变更。该文件为待评审提案。T2.6 可按原范围完成页面设计、引擎缺失提示和 XML 写回验证；保留未测项，禁止将选型结论当作功能验收。进入 T3.2、T3.4 时分别复核阅读器及编辑器的取词入口。

**实验后的决定：** 若 RapidOCR 达到上述标准，提交接入评审。若仅词框或复杂版面不达标，保留相应能力限制，重新评估原始与优化结果，不得将未达标的位置写入用户 PDF。若分发许可、离线要求、基础识别质量或资源预算无法满足，暂停接入；只有 Windows OCR 的部署条件也成立时才改选并重跑全套验收。

**回退：** 新组件未通过时不随发行包启用。接入后允许关闭新引擎，结束自有进程，撤回对应组件和适配提交，恢复旧配置副本，保留既有 XML 和 PDF；验证 MODI 已装与缺失两种状态、独立 XML 写回和非 OCR 功能。禁止自动改选 Windows OCR 或覆盖用户文件。稳定版发行仍遵循执行方案第 8.1 节。

## 附录 A. 七张输入图的重建方法

在新的临时目录使用 .NET Framework `System.Drawing`。`Bitmap` 为 `Format32bppArgb`，白底，黑色 `Microsoft YaHei` 常规字形，字号 `44` **像素**，`TextRenderingHint.AntiAliasGridFit`。用 `Graphics.DrawString` 默认格式逐行绘制，起点 `(60, 60 + 90 × i)`，`i` 从 0 开始。各组行内的空格均为半角。

```text
第一章 文字识别与书签编辑
第二节 扫描文件的图像处理
简体中文测试 日期和金额

Chapter 1 Text recognition
The quick brown fox jumps over the lazy dog.
Invoice No. AB-2026-0189

第 12 页 PDF Patcher 版本 2.0
日期 2026-12-30 金额 1,234.56 元
订单号 AB-2026-0189 合计 99.80 元
```

前三组分别绘制到 1400 × 360、96 DPI 的图，组间空行不绘制。倾斜图绘制前绕中心顺时针转 5°，旋转图绘制后用 `Rotate90FlipNone`，空白图只清底。A4 图为 2480 × 3508、300 DPI，循环混排三行共 36 行。保存为 PNG；字体及系统更新可能改变像素，应在同一轮使用同一批文件。本机 `msyh.ttc` 的 SHA-256 为 `D79C55E68B1131EEA0CC1C47BE4F572D964F28C682E143DB2AD09C1E4CB07A3F`。下列为本次生成的 PNG 的 SHA-256，供复核：

```text
zh.png     B2D733CC80F48F1881D46C59501339367B3926EB8E122DACA3109E59B513B4A7
en.png     B0115E566D9C21E659D06DC032DA59DAAA0A830C117D5B8D552F614271BBD6CF
mix.png    4377E213ACE53F61272A40E0206336DAA24876D3C40DC5669FED84FA09991559
tilt.png   398E4DD8CB7B29D14BDC8BCAF68C2107B386D6B59361A73ACACA72841C58E724
turn.png   346C71163DD1F83566C42422DE7AAA8C0DAC3685BD04082DBBC26EA9739020A0
blank.png  FA3603C80636BA04AE67C1A4B54067F61DC7554AC3EA1A513FC0045EEF97DEB4
a4.png     2DAD303BEAC01262621FA455DEF7E0E95D7A6310B2739B487D30413D2BEAAB6B
```

## 附录 B. 换机复测要点

在 **32 位 Windows PowerShell 5.1** 中可先只读查询系统 OCR 能力：

```powershell
[Environment]::Is64BitProcess  # 预期 False
$ocr = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$ocr::MaxImageDimension
$ocr::AvailableRecognizerLanguages | Select-Object LanguageTag, DisplayName
```

本次临时宿主引用系统 `Windows.Foundation`、`Windows.Globalization`、`Windows.Graphics`、`Windows.Media`、`Windows.Storage` 的 WinMD。使用 `DataWriter.WriteBytes`、`DetachBuffer` 和 `SoftwareBitmap.CreateCopyFromBuffer` 传入 BGRA8，等待 `RecognizeAsync` 完成再取结果。只在临时实验中使用这些本机元数据，不将其复制到主项目或作为发行依赖。

复测顺序：`zh → en → mix → tilt → turn → blank → a4`。每张图保存真值、原始逐行文本、词框、角度、各轮耗时和异常。对照引擎读取相同 PNG，禁止用已识别的文本修正另一引擎的结果。首轮比较完成后，另测调整参数的版本。每次变更参数或模型都重新标记结果来源。
