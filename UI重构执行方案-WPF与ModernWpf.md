# PDF 补丁丁 UI 重构执行方案（WPF + ModernWpf）

> 文档版本：1.1　　编写日期：2026-12-29
> 适用对象：**负责执行重构的 AI 模型或开发者**。本文档假设执行者没有本项目的先验知识。
> 配套文档：《PDFPatcher项目分析与Rust重构评估报告.md》（背景与选型依据）。

---

## 0. 给执行者的工作守则（必读）

1. **严格按阶段和任务编号顺序执行**，一次只做一个任务。不要合并任务，不要跳任务。
2. 每个任务结束时必须同时满足以下"完成标准"，缺一不可：
   - 解决方案**编译通过**（Debug 与 Release 两种配置都要过）。
   - 程序**能启动**，且该任务"验收步骤"中列出的操作全部通过。
   - 用 `git commit` 单独提交，提交信息格式：`[UI-T<任务号>] <一句话说明>`，例如 `[UI-T1.3] 旧页面通过 WindowsFormsHost 显示在 WPF 外壳中`。
3. **遇到下列任一情况立即停止并在回复中报告，不要自行猜测**：同一编译错误连续 3 次未能解决；需要修改第 2 节"红线"列出的文件或设置；某个旧控件的行为无法从源码推断。
4. 修改代码前**先完整阅读**被修改的文件；禁止凭文件名猜内容。
5. 新写的代码放在本文档指定的目录。**不要删除任何旧文件**，删除操作统一安排在任务 T4.6（唯一的例外是 T1.2 中明确允许删除的 `Program.cs`）。
6. 不要添加本文档未提及的第三方库，不要升级任何已有 NuGet 包。
7. 新代码沿用项目现有风格：中文注释、Tab 缩进、`PascalCase` 命名。
8. 每完成一个任务，在本文档末尾"进度记录"表中填写一行。

---

## 1. 目标与范围

### 1.1 目标

把 PDF 补丁丁的界面从 WinForms 迁移到 **WPF + ModernWpf**，获得 Fluent 风格外观、高分屏清晰显示、浅色/深色主题，同时**完整保留全部现有功能**。

### 1.2 范围

| 范围内（允许修改） | 范围外（禁止改动） |
|---|---|
| `App/Functions/`（界面层，约 1.4 万行 + Designer） | `App/Processor/`（PDF 处理算法），仅允许 T0.4 与 T4.1 列出的替换 |
| `App/MainForm*.cs`、`App/Program.cs`、`App/ShellHelper.cs`、`App/Toolkit.cs` | `App/Model/`、`App/Options/`（选项类的属性名关系到配置文件兼容） |
| `App/Common/` 中与界面相关的部分（`FormHelper.cs`、`CustomButton/`、`ImageBox/`、`ObjectListViewHelper.cs`） | `App/Lib/`（第三方 DLL 二进制） |
| `App/PDFPatcher.csproj`、`App/App.xaml`、`App/Common/app.manifest`、`App/app.config`、`App/ILRepack.targets` | 授权协议、更新历史、许可证相关文本 |
| 新建 `App/Views/`、`App/ViewModels/`、`App/Services/` | `App/Processor/ContentParser/`、`App/Processor/Imaging/` |

### 1.3 最终验收标准

- 所有功能页和对话框都是 WPF 实现，`App/` 目录（`Lib/` 除外）中不再出现 `System.Windows.Forms`。
- 在 100%、150%、200% 缩放的显示器上，以及跨不同缩放比例的显示器拖动窗口时，文字和图标清晰。
- 浅色与深色主题可切换。
- 用旧版本生成的 `AppConfig.json` 可以被新版本直接读取，所有设置值保持不变。
- 1.4 节冒烟测试清单 S01～S14 全部通过。

### 1.4 冒烟测试清单

准备 3 个测试文件：`测试A.pdf`（10 页以上、含书签）、`测试B.pdf`（扫描版、纯图片）、`测试C.pdf`（加密或含表单）。

| 编号 | 操作 | 预期结果 |
|---|---|---|
| S01 | 启动程序 | 主窗口出现，左侧导航可用，无报错 |
| S02 | 依次点击左侧每个导航项 | 对应页面显示，不空白、不崩溃 |
| S03 | "提取页面"：源文件选 `测试A.pdf`，页码范围填 `1-3`，输出到临时目录，执行 | 生成 3 页的 PDF，日志显示成功 |
| S04 | "合并文件"：添加 `测试A.pdf` 与 `测试B.pdf`，执行 | 生成合并后的 PDF，页数为两者之和 |
| S05 | "修改 PDF 文档"：对 `测试A.pdf` 勾选"删除书签"，执行 | 输出文件无书签 |
| S06 | "提取图片"：源文件选 `测试B.pdf`，执行 | 输出目录中有图片文件 |
| S07 | "转换页面为图片"：对 `测试A.pdf` 执行 | 输出目录中有逐页图片 |
| S08 | 打开书签编辑器并载入 `测试A.pdf` | 页面可翻页、可缩放，显示书签树 |
| S09 | 在书签编辑器中修改一个书签标题后保存 | 重新打开后修改仍在 |
| S10 | 打开文档结构探查器并载入 `测试A.pdf` | 显示文档结构树 |
| S11 | 执行任一耗时操作时点击"取消" | 操作中止，日志显示"已经取消操作" |
| S12 | 退出后重新启动 | 上次的窗口位置、最近文件、各页设置均保留 |
| S13 | 把 `测试A.pdf` 拖入主窗口 | 在书签编辑器中打开该文件 |
| S14 | 程序运行中再次启动它 | 不出现第二个实例，第一个实例被激活 |

---

## 2. 硬性约束（红线）

违反任意一条都会导致项目无法运行或失去兼容性，**任何任务中都不得触碰**。

| 编号 | 约束 | 原因 |
|---|---|---|
| R01 | 目标框架只能是 `.NET Framework 4.8`（`net48`）。**不得**改为 .NET 6/7/8 或任何 `net6.0-windows` 形式 | `Lib/MuPDFLib.dll` 是为 .NET Framework 编译的 C++/CLI 混合程序集，在 .NET 8 上无法加载 |
| R02 | 平台保持 `x86`，不得改为 AnyCPU 或 x64 | MuPDFLib.dll 只有 x86 版本 |
| R03 | 不修改 `App/Options/*.cs` 中任何**已有的**属性名和字段名 | `AppConfig.json` 由 PowerJson 按名字反射序列化，改名会让旧配置丢失（允许新增属性） |
| R04 | 不删除、不替换 `App/Lib/` 下任何文件 | MuPDFLib、iTextSharp、FreeImage 等核心依赖 |
| R05 | 不改动 `App/Processor/` 中的算法逻辑；允许的改动只有 T0.4 与 T4.1 列出的对话框调用替换 | 保证 PDF 处理行为不变 |
| R06 | 不删除 `App/Properties/AssemblyInfo.cs`，不在 csproj 中开启 `GenerateAssemblyInfo` | 否则产生重复的程序集特性，编译失败 |
| R07 | ModernWpf 只使用 NuGet 包 `ModernWpfUI` 的 **1.0.0-rc.1** 或更高的 1.0.x 版本；**禁止使用 0.9.x** | 0.9.x 已被官方标记为停止维护；1.0 系列仍支持 .NET Framework 4.6.2+ |
| R08 | 保留 `App/app.config` 文件 | 其中承载 DPI 配置 |
| R09 | 保留程序的单实例互斥逻辑（`Mutex`）与窗口标题格式 `PDF 补丁丁 [版本号]` | 第二个实例靠窗口标题前缀找到第一个实例并转发参数 |
| R10 | 不引入 Avalonia、WinUI、MAUI、Blazor 等其他 UI 框架 | 与本方案冲突 |

---

## 3. 阶段 0：基线准备与解耦（仍是纯 WinForms）

> 目的：在不改变外观的前提下，把运行时升级到 net48、修复高分屏模糊、切断处理层对界面弹窗的直接依赖。本阶段结束后程序外观与现在基本一致。

### T0.1 建立基线

**操作：**

1. 确认工作目录为 `D:/project/PDFPatcher`，执行 `git status`，确认除两份 `.md` 文档外没有其他未提交的改动。
2. 创建并切换到新分支：`git checkout -b feature/wpf-ui`。
3. 用 Visual Studio 2022 打开 `PDFPatcher.slnx`，分别以 Debug 和 Release 配置生成解决方案。
4. 把 Release 输出目录（`bin/Release/`）的完整内容复制到 `D:/project/PDFPatcher/baseline/`。**这是整个重构过程中用来对照行为的"旧版本"**。在 `.gitignore` 末尾追加一行 `baseline/`。
5. 运行 `baseline/PDFPatcher.exe`，执行 1.4 节冒烟测试 S01～S14，把结果记入本文档末尾"进度记录"表。

**完成标准：** 分支已创建；两种配置编译成功；基线副本已保存；冒烟结果已记录（失败项也要记录，那是旧版本的既有问题，不需要修复）。若基线本身编译失败，停止并报告。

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

**不要处理：** `App/Functions/` 下的任何调用（界面层，迁移页面时自然消失）；`PdfHelper.cs` 与 `MuPdfHelper.cs` 中弹出密码框的代码（T4.1 处理）；`Worker.cs` 第 613 行中用到的 `Application.ProductVersion`（它来自第 4 行被删掉的 `using`，需改为完整写法 `System.Windows.Forms.Application.ProductVersion`，这一处保留 WinForms 引用是允许的）。

**验收步骤：**

1. 编译通过。
2. 执行 S03；再在"提取页面"中故意填一个不存在的文件名并执行，确认仍能弹出错误提示。

---

## 4. 阶段 1：WPF 外壳上线（新旧并存）

> 本阶段结束后的程序形态：**可见的主窗口是 WPF**；尚未迁移的旧页面通过 `WindowsFormsHost` 嵌入显示；旧的 `MainForm` 类继续存在但不再显示，只作为旧页面的"服务宿主"。阶段 1 结束时，冒烟测试 S01～S14 应全部通过。

### 4.1 过渡架构说明（理解后再动手）

旧页面全部通过静态属性 `AppContext.MainForm` 访问主窗体，调用统计如下：

| `AppContext.MainForm` 的成员 | 调用次数 | 过渡期处理方式 |
|---|---:|---|
| `SetTooltip` | 75 | 挂在隐藏的旧 `MainForm` 上，调用仍成功，用户看不到提示 |
| `ErrorBox` / `ConfirmYesBox` | 32 | 沿用，仍弹出 WinForms 消息框 |
| `GetWorker` / `ResetWorker` / `IsWorkerBusy` | 25 | 沿用，旧页面继续使用旧 `MainForm` 的后台任务 |
| `SelectFunctionList` / `OpenFileWithEditor` / `ExecuteCommand` | 18 | `SelectFunctionList` 与 `OpenFileWithEditor` 需要桥接到 WPF 外壳（T1.4） |
| `Enabled` / `FullScreen` / `StatusText` / `FunctionControlChanged` | 14 | `Enabled` 由 WPF 外壳在任务运行期间自行处理；`StatusText` 在 T1.4 桥接 |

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
					.FirstOrDefault(p => p.MainWindowTitle.Prefix($"{Constants.AppName} ["))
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
3. S14：程序运行中再次启动它，不出现第二个窗口。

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

**第 3 步：新建 `App/Functions/FunctionControlFactory.cs`。** 先阅读旧 `MainForm.cs` 第 134～162 行的 `GetFunctionControl` 方法，然后用下面的代码原样复刻其分支（页面类的命名空间以 `using` 为准，`EditorControl` 在 `PDFPatcher.Functions.Editor`）：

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

2. **页面缓存与切换。** 新增字段 `readonly Dictionary<Function, object> _Pages = new();`。在 `Navigation_SelectionChanged` 中：取出选中项的 `Function`；若 `_Pages` 中没有该功能的页面，则调用 `FunctionControlFactory.Create(function)`，结果非空时用 `new LegacyPageHost(page)` 包装后存入字典；最后把 `_ContentHost.Content` 设为字典中的对象，并把 `_HeaderTitle.Text` 设为导航项的 `Title`。`FunctionControlFactory.DocumentChanged` 事件触发时，把 `_StatusText.Text` 设为事件参数中的 `Path`（参照旧 `MainForm.cs` 第 164～182 行）。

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

5. **关闭逻辑。** 订阅 `Closing` 事件：把窗口位置写回 `AppContext.WindowStatus`（该类的构造函数只接受 WinForms 窗体，因此直接给它的 `Left`、`Top`、`Width`、`Height`、`State` 属性赋值，`State` 取 `WindowState == WindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal`）；然后调用 `AppContext.Save`，参数参照旧 `MainForm.cs` 中的 `MainForm_FormClosed` 方法。

6. **日志面板。** 新建 `App/Views/Controls/LogView.xaml(.cs)`：一个 `ListBox`，每行显示"时间 + 消息"，按消息类别使用不同前景色：`Error` 用红色，`Alert` 用绿色，`InputFile` 与 `OutputFile` 用蓝色，其余默认色。提供三个方法：`Clear()`、`Append(Tracker.Category category, string message)`、`Complete()`（参照旧 `Functions/ReportControl.cs` 的行为）。把 `LogView` 放入 XAML 中的 `_LogPanel`；`_LogToggleButton` 点击时在"`_LogPanel.Height = 160` 且 `Visibility = Visible`"与"`Height = 0` 且 `Visibility = Collapsed`"之间切换。

7. **取消按钮。** `_CancelButton_Click` 中依次执行：`AppContext.Abort = true;`、`AppContext.MainForm.GetWorker()?.CancelAsync();`、`_Runner.Cancel();`（`_Runner` 是 `MainWindow` 持有的 `OperationRunner` 实例）。取消按钮只在任务运行期间显示：收到 `Started` 事件时显示，收到 `Finished` 事件时隐藏。

**验收步骤：**

1. 编译通过。
2. 执行 S01、S02：每个导航项都能显示旧页面。
3. 执行 S03～S07、S11：在旧页面中执行任务时，进度条与日志面板有显示，"取消"按钮可用。
4. 执行 S12：重启后窗口位置保留。

**已知陷阱：**

- `WindowsFormsHost` 有"空域"限制：WPF 元素不能覆盖在它上面。WPF 的 `ToolTip`、右键菜单在旧页面区域内不起作用。这是过渡期的正常现象，不要尝试绕过。
- 旧页面使用的是旧 `MainForm` 自己的 `BackgroundWorker`（通过 `AppContext.MainForm.GetWorker()`），它的进度事件不会进入 `OperationRunner`。为了让旧页面的任务也能显示在新状态栏与日志面板中，在 `MainWindow` 构造函数中调用一次 `AppContext.MainForm.GetWorker()`，并给返回的 `BackgroundWorker` 订阅 `ProgressChanged` 与 `RunWorkerCompleted` 事件，处理逻辑与 `OperationRunner` 中对这两个事件的处理完全相同（可以把这段处理提取成一个共用的静态方法）。
- 旧页面在任务运行期间会把 `AppContext.MainForm.Enabled` 设为 `false`，但那是一个隐藏窗体，不会产生可见效果。无需处理。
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
2. 执行 1.4 节**全部** S01～S14。阶段 1 到此结束，此时所有项目都应通过；若 `baseline/` 中的旧版本在某一项目上本来就失败，该项目可以标记为"基线即失败"。

---

## 5. 阶段 2：迁移普通功能页

> 阶段 1 结束后，所有页面仍是旧 WinForms 页面，只是显示在 WPF 外壳中。本阶段逐页替换为 WPF，**每次只迁移一个页面**，顺序按难度从易到难。

### 5.1 页面迁移的统一流程

每个页面的迁移都由以下 6 步组成，**不得省略任何一步**：

1. **阅读。** 完整阅读该页面的 `.cs` 与 `.Designer.cs`，列出页面上所有控件、每个控件读写的 `AppContext.Xxx` 选项属性、"执行"按钮的处理逻辑。
2. **设计。** 用 XAML 重写布局。只做迁移，**不新增功能**，所有文案保持中文原文。
3. **接入。** 新建 ViewModel（放在 `App/ViewModels/`，命名 `<页面名>ViewModel`）。ViewModel 负责：从 `AppContext` 的选项对象读取数据到界面属性；执行前把界面属性写回选项对象；通过 `OperationRunner.Run` 启动后台任务，任务体**直接调用** `Processor.Worker` 中对应的方法，调用方式与旧页面 `DoWork` 代码块中的完全一致。提示框一律使用 `Dialogs.ShowError` / `Dialogs.ConfirmYesNo`。
4. **切换。** 在 `MainWindow` 的页面切换逻辑中，让该 `Function` 对应的页面变为新的 WPF 页面（做法：新建页面后存入 `_Pages` 字典，并从 `FunctionControlFactory.Create` 中删除对应分支）。
5. **验证。** 执行该页面对应的冒烟测试项，并与 `baseline/PDFPatcher.exe` 对比输出文件是否一致。
6. **提交。**

本方案不强制使用 MVVM 工具包。ViewModel 用普通 C# 类实现 `INotifyPropertyChanged` 即可；简单的页面允许把逻辑直接写在 XAML 的 code-behind 中。

### 5.2 迁移顺序与任务编号

#### T2.1 公共控件：文件选择框

旧页面的 `App/Functions/SourceFileControl.cs` 与 `App/Functions/TargetFileControl.cs` 是几乎每个页面都要用的文件路径输入框，带有"浏览…""最近文件""文件名替代符"功能。

**新建：** `App/Views/Controls/FilePickerBox.xaml(.cs)`

要求：

- 一行布局：可编辑的 `ComboBox`（`IsEditable="True"`，`IsEditable` 用于显示历史记录）+ "浏览…"按钮 + "替代符"下拉按钮（用属性 `IsTarget` 控制是否显示）。
- 公开依赖属性：`Text`（`string`）、`IsTarget`（`bool`）、`FileFilter`（`string`）。
- "浏览…"按钮：`IsTarget` 为 `false` 时显示 `Microsoft.Win32.OpenFileDialog`，为 `true` 时显示 `Microsoft.Win32.SaveFileDialog`；过滤器使用 `FileFilter` 指定的字符串，各页面传入的值与旧 Designer 文件中对应对话框的 `Filter` 相同（例如 `Constants.FileExtensions.PdfOrXmlFilter`）。
- "替代符"下拉：菜单项与旧 `App/Functions/MacroMenu.cs` 一致，点击后把 `{名称}` 形式的替代符插入光标位置。
- 历史记录：旧控件通过 `HistoryComboBox` 把输入过的路径写入 `AppContext.Recent`。新控件在下拉列表中显示 `AppContext.Recent` 中的内容，具体读写方法参照旧 `App/Functions/HistoryComboBox.cs`。

**验收：** T2.2 迁移的页面中能弹出文件对话框、能选择最近文件；T2.3 迁移的页面中目标文件框能插入替代符。

#### T2.2 ～ T2.10 功能页

| 任务 | 页面 | 旧文件 | 使用的选项对象 | 后台调用（`Processor.Worker` 的方法） | 冒烟项 |
|---|---|---|---|---|---|
| T2.2 | 批量重命名 | `Functions/RenameControl.cs`、`Functions/RenamePreviewForm.cs` | `AppContext.Exporter` | `RenameFiles` | S02 |
| T2.3 | 提取页面 | `Functions/ExtractPageControl.cs` | `AppContext.ExtractPage`、`AppContext.Exporter` | `ExtractPages` | S03 |
| T2.4 | 转换页面为图片 | `Functions/RenderImageControl.cs` | `AppContext.ImageRenderer` | `RenderPages` | S07 |
| T2.5 | 提取图片 | `Functions/ExtractImageControl.cs` | `AppContext.ImageExtracter` | `ExtractImages` | S06 |
| T2.6 | 识别图片文本 | `Functions/OcrControl.cs` | `AppContext.Ocr` | `Ocr` | S02 |
| T2.7 | 修改 PDF 文档 | `Functions/PatcherControl.cs`、`Functions/PatcherOptionsControl.cs` | `AppContext.Patcher` | `PatchDocument` | S05 |
| T2.8 | 自动生成书签 | `Functions/AutoBookmarkControl.cs` 及 `Functions/AutoBookmark/` 下 6 个文件 | `AppContext.AutoBookmarker` | `CreateBookmark` | S02 |
| T2.9 | 导出/导入信息文件 | `Functions/InfoExchangerControl.cs`、`Functions/InfoFileOptionControl.cs` | `AppContext.Exporter`、`AppContext.Importer` | `ExportInfo`、`ConvertBookmark` | S02 |
| T2.10 | 合并文件 | `Functions/MergerControl.cs`、`Functions/MergerOptionForm.cs` | `AppContext.Merger` | `MergeDocuments` | S04 |

**T2.7 说明：** `PatcherOptionForm`（修改文档的选项对话框）随本页一起迁移，改为页面内的可折叠选项区或独立对话框均可。

**T2.10 说明：** 旧页面用 ObjectListView 显示文件列表（多选、拖入、排序、显示页数与大小）。WPF 中用 `DataGrid` 实现，列定义参照旧 `MergerControl.cs`；拖放文件通过 `DataGrid` 的 `Drop` 事件实现，文件列表的处理逻辑复用 `App/Common/FileListHelper.cs` 中与界面无关的方法（该文件引用了 WinForms，只复用纯数据处理的部分，不要把它整个搬到新页面）。

---

## 6. 阶段 3：迁移书签编辑器与文档结构探查器

> 难度最高的阶段。两个页面都深度绑定第三方控件（Cyotek ImageBox、ObjectListView），视图层必须完全重写；但业务逻辑（`Controller`、`EditModel`、24 个命令类、`IPdfInfoXmlProcessor`）**保持不变**。

### T3.1 重写编辑器视图接口

**修改文件：** `App/Functions/Editor/IEditView.cs`

旧接口直接暴露 WinForms 类型。新接口只暴露 WPF 类型或布尔开关：

```csharp
internal interface IEditView
{
	bool AffectsDescendantBookmarks { get; }
	/// <summary>撤销按钮是否可用。</summary>
	bool IsUndoEnabled { get; set; }
	/// <summary>自动书签面板。</summary>
	AutoBookmarkWindow AutoBookmark { get; }
	/// <summary>书签树视图。</summary>
	BookmarkEditorView Bookmark { get; }
	/// <summary>页面阅读器。</summary>
	ViewerControl Viewer { get; }
	string DocumentPath { get; set; }
}
```

**操作：**

1. 阅读全部 24 个命令类（`App/Functions/Editor/Commands/*.cs`）与 `App/Functions/Editor/Controller.cs`，逐一列出它们对 `IEditView` 成员的使用。
2. 旧成员与新成员的对应关系：

| 旧成员 | 新写法 |
|---|---|
| `UndoButton.Enabled = true`（`Controller.cs` 约第 29 行） | `IsUndoEnabled = true` |
| `ViewerToolbar`、`BookmarkToolbar`、`MainPanel`（`SplitContainer`） | 从接口中删除。命令类中若有直接操作它们的代码，把该段逻辑移到新的 WPF 视图类中 |
| `AutoBookmark`（`AutoBookmarkForm`，可拖动的 WinForms 窗体） | 改为 WPF 窗口 `PDFPatcher.Views.Editor.AutoBookmarkWindow`（在 T4.3 中实现，本任务先声明类型） |

3. 本任务完成后 `EditorControl` 会因未实现新接口而编译失败，这是预期的。**本任务与 T3.2、T3.3、T3.4 合并为一次提交**，提交信息 `[UI-T3.1～T3.4] 书签编辑器迁移到 WPF`。

### T3.2 新建 WPF 阅读器

**新建：** `App/Views/Editor/ViewerControl.xaml(.cs)`，命名空间 `PDFPatcher.Views.Editor`

**必须实现的行为**（对照旧 `App/Functions/Editor/ViewerControl.cs`，1231 行）：

- 显示当前页的位图；鼠标滚轮缩放；拖动平移；快捷键翻页；显示当前页码与缩放比例；鼠标点击页面时向 `Controller` 报告页面坐标（书签定位依赖它）。
- 阅读方向（从左到右、从右到左）的排版逻辑复用 `App/Functions/Editor/Parts/PageLayoutProvider.cs`。该文件若引用了 WinForms 类型，把用到的纯计算部分提取到 `App/ViewModels/` 下的新类中，**不要复制整份文件**。

**位图转换。** MuPDF 的渲染结果目前是 `System.Drawing.Bitmap`（由 `Processor/Mupdf/MuPDFExtensions.cs` 中的 `ToBitmap()` 扩展方法得到）。WPF 需要 `BitmapSource`，转换代码如下：

```csharp
/// <summary>把 GDI+ 位图转换为 WPF 位图。调用后，原 GDI+ 位图仍由调用方负责释放。</summary>
static System.Windows.Media.Imaging.BitmapSource ToBitmapSource(System.Drawing.Bitmap bitmap) {
	var hBitmap = bitmap.GetHbitmap();
	try {
		return System.Windows.Media.Imaging.Imaging.CreateBitmapSourceFromHBitmap(
			hBitmap, IntPtr.Zero, System.Windows.Int32Rect.Empty,
			System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
	}
	finally {
		_DeleteObject(hBitmap);
	}
}

	[System.Runtime.InteropServices.DllImport("gdi32.dll")]
	static extern bool _DeleteObject(IntPtr hObject);
```

**验收：** S08 通过；150% 缩放下页面清晰；缩放与翻页流畅。

### T3.3 新建 WPF 书签树

**新建：** `App/Views/Editor/BookmarkEditorView.xaml(.cs)`

WPF 没有内置的"树形表格"控件。按以下方案实现，**不要引入第三方库**：

- 外层是 `TreeView`，`ItemsSource` 绑定书签根节点集合；`ItemContainerStyle` 中把 `HorizontalContentAlignment` 设为 `Stretch`，并在 `ItemsPanel` 中启用虚拟化（`VirtualizingStackPanel`，`VirtualizationMode="Recycling"`）。
- 节点用 `HierarchicalDataTemplate`，内部是一个 `Grid`，三列：标题（宽度 `*`）、页码（60）、缩放（50）。
- 为让所有行的列对齐：把 `TreeView` 放在一个设置了 `Grid.IsSharedSizeScope="True"` 的 `Grid` 里，各列宽用 `SharedSizeGroup`；表头用同样的列定义放在 `TreeView` 上方。
- 双击标题行内编辑：显示 `TextBox`，逻辑参照旧 `App/Functions/Editor/Parts/BookmarkTitleEditHandler.cs`。
- 右键菜单与工具栏按钮绑定到编辑器命令，命令名称沿用 `App/Commands.cs` 中的常量。
- 撤销/重做、复制粘贴、多选、按条件快速选择：复用 `Controller`、`BookmarkSelectionCommand` 等现有类。

**验收：** S08、S09 通过；书签数量在 500 以上时滚动流畅；批量修改页码、颜色、样式的功能正常。

### T3.4 迁移编辑器主页面

**新建：** `App/Views/Editor/EditorPage.xaml(.cs)`

- 替换旧 `EditorControl`，实现新的 `IEditView` 与 `IDocumentEditor`（`IDocumentEditor` 定义在 `App/Functions/IDocumentEditor.cs`，先阅读）。
- 布局：上方工具栏，中间左右分栏（`Grid` + `GridSplitter`，左阅读器右书签树），下方状态栏。
- 把 `MainWindow` 的 `_Pages` 中 `Function.Editor` 对应的页面换成 `EditorPage`，并从 `FunctionControlFactory.Create` 中删除 `Editor` 分支。

**验收：** S08、S09、S13 通过。

### T3.5 迁移文档结构探查器

**旧文件：** `App/Functions/DocumentInspector/DocumentInspectorControl.cs`（847 行）、`AddPdfObjectForm.cs`、`TextViewerForm.cs`、`ImageViewerForm.cs`、`App/Functions/PdfContentBox.cs`

**新建：** `App/Views/Inspector/InspectorPage.xaml(.cs)` 及配套对话框

**实现要点：**

- 左侧结构树：`TreeView` + `HierarchicalDataTemplate`，数据来源与旧代码相同（`App/Model/DocumentObject.cs`）。
- 右侧属性表：`DataGrid`，两列（名称、值），支持编辑，对应旧 `AddPdfObjectForm` 的功能。
- 内容流查看器：旧 `PdfContentBox.cs` 是自绘的语法着色文本框。WPF 中用 `RichTextBox` + `FlowDocument`，按 `Processor/ContentParser` 产出的 token 类型着色。
- 旧 `DocumentInspectorControl.cs` 中有 14 处通过 `AppContext.MainForm` 弹出提示框的调用，迁移后全部改为 `Dialogs.ShowError` 等。
- 图片查看器：`Image` 控件 + 缩放，替换旧 `ImageViewerForm`。
- 迁移完成后从 `FunctionControlFactory.Create` 中删除 `Inspector` 分支。

**验收：** S10 通过；能查看流内容、编辑对象属性、导出 XML。

---

## 7. 阶段 4：迁移对话框与收尾清理

### 7.1 对话框迁移清单

旧项目共有 28 个继承自 `Form` 的类，分四批迁移为 WPF `Window`。统一要求：标题、控件、默认按钮、返回值语义与旧版一致；功能相近的简单对话框合并为一个可复用的通用对话框（例如"输入一个数字""输入一段文本"）。

| 任务 | 类别 | 旧文件（相对 `App/Functions/`） | 说明 |
|---|---|---|---|
| T4.1 | 密码输入 | `PasswordEntryForm.cs` | **最优先**，见 7.2 |
| T4.2 | 简单输入类（8 个） | `Editor/ZoomRateEntryForm`、`Editor/NewCoordinateEntryForm`、`Editor/ShiftPageNumberEntryForm`、`Editor/CustomPatternForm`、`Editor/SearchBookmarkForm`、`AutoBookmark/EditAdjustmentForm`、`AutoBookmark/FontFilterForm`、`DocumentOption/FontCharSubstitutionForm` | 每个迁移为独立的 WPF 窗口 |
| T4.3 | 编辑器浮动面板（4 个） | `Editor/AutoBookmarkForm`、`Editor/InsertBookmarkForm`、`Editor/InsertPageLabelForm`、`Editor/PagePropertyForm` | 旧类继承自可拖动的 `DraggableForm`。迁移为无标题栏、可用鼠标拖动的 WPF 窗口（`WindowStyle="None"`，拖动逻辑参照旧 `App/Functions/DraggableForm.cs`） |
| T4.4 | 其余对话框（15 个） | `AppOptionForm`、`MergerOptionForm`、`PatcherOptionForm`、`InfoFileOptionControl`、`ReaderOptionForm`、`SourceImageOptionForm`、`SourcePdfOptionForm`、`RenamePreviewForm`、`UpdateForm`、`Editor/DocumentInfoForm`、`Editor/SavePdfForm`、`DocumentOption/DocumentFontListForm`、`DocumentInspector/AddPdfObjectForm`、`DocumentInspector/TextViewerForm`、`DocumentInspector/ImageViewerForm` | 逐个迁移。其中 `CustomizeToolbarForm`（自定义工具栏）在新导航设计下没有意义，**不迁移**，T4.6 删除 |

15 个 `UserControl` 子类（`BookmarkControl`、`PatcherOptionsControl`、`ViewerPreferenceEditor`、`ReportControl`、`DocumentOption/` 下 5 个、`AutoBookmark/` 下 5 个条件编辑器）随使用它们的页面或对话框一起迁移，不单独列任务。

### 7.2 T4.1 密码框迁移与处理层去除 WinForms

**操作：**

1. 新建 `App/Views/Dialogs/PasswordEntryDialog.xaml(.cs)`，功能与旧 `App/Functions/PasswordEntryForm.cs` 一致：显示文件路径、密码输入框、"确定"与"取消"按钮；提供只读属性 `Password`。
2. 在 `App/Common/Dialogs.cs` 的 `IDialogService` 中新增方法，并在 `Dialogs` 与 `WinFormsDialogService` 中同步补齐：

```csharp
		/// <summary>询问用户输入打开 PDF 文件所需的密码。</summary>
		/// <param name="filePath">需要密码的文件路径。</param>
		/// <param name="password">用户输入的密码；用户取消时为 null。</param>
		/// <returns>用户点击"确定"时返回 true。</returns>
		bool TryGetPassword(string filePath, out string password);
```

   `WinFormsDialogService` 中用旧的 `PasswordEntryForm` 实现，保证本任务之前的行为不变。
3. 修改 `App/Processor/PdfHelper.cs`（约第 60～90 行）与 `App/Processor/MuPdfHelper.cs`（约第 42～57 行）中弹出密码框的代码：把 `new PasswordEntryForm(...)` + `ShowDialog()` 替换为 `Dialogs.TryGetPassword(sourceFile, out var password)`，密码的缓存与校验循环逻辑保持不变。完成后删除这两个文件中对 `System.Windows.Forms` 的引用。
4. 新建 `App/Services/WpfDialogService.cs`，实现 `IDialogService`（含 `TryGetPassword`）。所有方法必须通过 `System.Windows.Application.Current.Dispatcher.Invoke(...)` 切换到界面线程后再显示窗口，因为这些方法会被后台线程调用。
5. 在 `App.xaml.cs` 的 `OnStartup` 开头加入 `Dialogs.Current = new PDFPatcher.Services.WpfDialogService();`。

**验收：** 打开 `测试C.pdf`（加密文件）时弹出 WPF 密码框；后台任务中的错误提示（例如提取页面时指定不存在的文件）显示为 WPF 窗口。

### 7.3 T4.6 清理 WinForms 依赖

**前提：** S01～S14 全部通过，且 `App/Views/` 之外不再有界面代码被使用。

**操作，按顺序执行：**

1. 在 `App/` 下（排除 `Lib/`）全局搜索 `System.Windows.Forms`，逐一消除剩余引用。预期残留位置：`Processor/DocInfoExporter.cs` 第 116 行（`Application.ProductName`，改为读取程序集的 `AssemblyTitle` 或直接使用 `Constants.AppName`）、`Processor/PdfPageExtractor.cs` 第 4 行的 `using`、`Options/WindowStatus.cs`（**保留不改**，它属于 `Options/`，其中的 `FormWindowState` 在 .NET Framework 下始终可用）。
2. 删除旧文件：`App/MainForm.cs`、`App/MainForm.Designer.cs`、`App/MainForm.resx`、整个 `App/Functions/` 目录、`App/Common/CustomButton/`、`App/Common/ImageBox/`、`App/Common/ObjectListViewHelper.cs`。删除前对每个文件做一次全局搜索，确认没有新代码引用它。
3. 删除 `AppContext` 中的 `MainForm` 属性，并修正所有剩余引用（此时应只剩 `Dialogs.cs` 的 `WinFormsDialogService`，整个 `WinFormsDialogService` 类也一并删除，`Dialogs.Current` 的默认值改为 `null`，由 `App.OnStartup` 设置）。
4. 修改 csproj：删除 `<UseWindowsForms>true</UseWindowsForms>`；删除 `ObjectListView.Official` 包引用；删除 `Cyotek.Windows.Forms.ImageBox`、`HtmlRenderer`、`HtmlRenderer.WinForms`、`JacksonSoft.CustomTabControl`、`ColorPicker` 这几个 `<Reference>`（删除前确认无引用）。**保留** `itextsharp`、`itextAsian`、`MuPDFLib`、`FreeImageNET`、`PowerJson`、`CLR`。
5. 修改 `App/ILRepack.targets`：从 `<InputAssemblies>` 中删除已不再引用的 DLL 条目。ILRepack 合并含 XAML 资源的 WPF 程序集可能失败，因此**不要**把 `ModernWpfUI.dll` 加入合并列表。若 Release 构建仍报错，给 `ILRepacker` 目标添加 `Condition="false"` 禁用它，并在进度记录中注明。
6. 把 T0.3 中可能回退为 `SystemAware` 的 DPI 设置改回 `PerMonitorV2`，并删除 `app.config` 中的 `System.Windows.Forms.ApplicationConfigurationSection` 节点（此时已无 WinForms 控件）。

**验收：** Debug 与 Release 编译通过；`App/` 下（排除 `Lib/`）搜索 `System.Windows.Forms` 的结果只剩 `Options/WindowStatus.cs`；S01～S14 通过；在 150% 缩放下界面清晰。

---

## 8. 阶段 5：视觉打磨

| 任务 | 内容 |
|---|---|
| T5.1 | **设置页与主题切换。** 新建"设置"导航项（`Function.Options`）与对应页面。页面提供"浅色/深色/跟随系统"选项，该选项作为**新增**属性保存到 `AppContext`（不得修改已有属性名）。切换主题调用 ModernWpf 的 `ThemeManager`，具体 API 以所安装版本的文档为准 |
| T5.2 | **图标。** 全部使用 `ui:FontIcon`；逐个确认 `App/Properties/Resources/` 中的位图资源不再被引用后删除 |
| T5.3 | **统一间距与字号。** 页面内边距 16，区块间距 12，区块标题用 `SubtitleTextBlockStyle`，正文 14 |
| T5.4 | **空状态提示。** 文件列表为空时显示引导文字（如"将 PDF 文件拖到此处，或点击'添加文件'"） |
| T5.5 | **拖放与快捷键。** 拖放 PDF 到主窗口时在编辑器中打开（给 `MainWindow` 加 `DragEnter`/`Drop` 事件，判断逻辑参照旧 `MainForm.cs` 第 233～234 行及其用到的扩展方法）；`Ctrl+O` 打开文件，`F11` 全屏，`Esc` 取消任务 |
| T5.6 | **全屏模式。** 复刻旧 `MainForm.FullScreen` 属性的行为：隐藏导航栏与状态栏，窗口最大化；再按 `F11` 恢复 |
| T5.7 | **关于页与更新检查。** 用原生 WPF 页面替换 HTML 首页与关于页（显示版本号、作者、主页链接 `Constants.AppHomePage`、授权协议摘要）。把旧 `MainForm.CheckUpdate` 方法（约第 304～329 行）的逻辑搬到 `MainWindow`，更新提示使用 WPF 窗口 |

---

## 9. 新目录结构（最终状态）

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
├─ ViewModels/                       ViewModel、NavigationItem
├─ Services/                         OperationRunner、ShellBridge、WpfDialogService
├─ Common/Dialogs.cs                 对话框服务抽象（T0.4 新增）
├─ Processor/  Model/  Options/  Lib/    保持不变
```

---

## 10. 已知陷阱汇总

| 编号 | 陷阱 | 应对 |
|---|---|---|
| P01 | `Application` 类在 WPF 与 WinForms 中同名 | 同时出现两个命名空间时写全名 |
| P02 | `System.Drawing.Color` 与 `System.Windows.Media.Color` 同名 | `ImageRendererOptions.TintColor` 等旧属性使用 GDI 颜色，不要改类型；WPF 界面需要转换时用 `System.Windows.Media.Color.FromArgb` 从 A/R/G/B 四个分量构造 |
| P03 | `WindowsFormsHost` 空域限制 | 过渡期接受；T4.6 后自然消失 |
| P04 | ModernWpf 资源键不存在会导致窗口空白 | 只使用本文档出现的资源键；遇到空白立即去掉对应属性 |
| P05 | 旧 `MainForm` 从不显示，其 `OnLoad` 不会执行 | 所有启动逻辑放在 `MainWindow` 中 |
| P06 | `AppContext.MainForm` 是静态引用 | 过渡期保留；T4.6 删除 |
| P07 | GDI 位图转换后的句柄泄漏 | T3.2 的转换方法中 `_DeleteObject` 不能省略 |
| P08 | 旧页面在任务运行期间禁用的是隐藏窗体 | 无可见效果，无需处理 |
| P09 | 旧主菜单独有的命令在过渡期不可用 | 已知限制，页面迁移后由新页面提供 |
| P10 | 新旧页面行为不一致时难以判断 | 随时运行 `baseline/PDFPatcher.exe` 做对照 |

---

## 11. 进度记录（执行者填写）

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
| T2.4 ～ T2.10 | ☐ | | | |
| T3.1 ～ T3.4 | ☐ | | | |
| T3.5 | ☐ | | | |
| T4.1 | ☐ | | | |
| T4.2 ～ T4.4 | ☐ | | | |
| T4.6 | ☐ | | | ILRepack 是否禁用： |
| T5.1 ～ T5.7 | ☐ | | | |

**每完成一个任务，立即在上表填写一行。**
