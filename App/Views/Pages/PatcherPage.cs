using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Pages;

public sealed class PatcherPage : PdfListPage, IResettableControl
{
	PatcherViewModel Model => (PatcherViewModel)DataContext;

	internal PatcherPage(OperationRunner runner) : base(new PatcherViewModel(runner)) {
		_TargetLabel.Content = "目标文件(_M)：";
		_Target.ToolTip = "多文件可使用替代符；未使用替代符时，保留各源文件名并输出到所选目录。原位保存需逐份确认。";
		_Choice.Content = "批量时导入同名 XML 或 TXT";
		_Choice.ToolTip = "多份 PDF 优先使用同目录同名 XML，其次为 TXT。只需修改文档时可取消勾选。";
		_Choice.SetBinding(CheckBox.IsCheckedProperty, nameof(Model.ImportInfo));
		_Options.Content = "修改设置(_D)…";
		_Options.Click += (_, _) => ShowOptions();
		_Apply.Content = "生成目标文件(_S)";
		_Apply.Click += (_, _) => RunDefaultAction();
	}

	internal void ShowOptions() {
		if (IsEnabled && !AppContext.MainForm.IsTaskBusy && CommitEdits())
			PatcherOptionsDialog.Edit(Window.GetWindow(this), (_Files.SelectedItem as SourceItem.Pdf)?.FilePath.ToString());
	}

	internal void RunDefaultAction() {
		if (!IsEnabled || AppContext.MainForm.IsTaskBusy) return;
		if (!_Files.HasItems) {
			Common.Dialogs.ShowInfo("请添加需要处理的 PDF 文件。");
			return;
		}
		try {
			if (PrepareTarget()) Model.Run(_Files.Items.Cast<SourceItem.Pdf>().ToArray());
		}
		catch (Exception ex) {
			Common.Dialogs.ShowError("无法开始修改 PDF 文档", ex);
		}
	}

	void IResettableControl.Reset() {
		AppContext.Patcher = new PatcherOptions();
		_Choice.SetCurrentValue(CheckBox.IsCheckedProperty, true);
	}

	void IResettableControl.Reload() { } // 每次打开设置和执行时读取当前配置。
}
