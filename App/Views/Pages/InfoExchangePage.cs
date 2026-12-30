using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Pages;

public sealed class InfoExchangePage : PdfListPage
{
	InfoExchangeViewModel Model => (InfoExchangeViewModel)DataContext;
	bool Busy => !IsEnabled || AppContext.MainForm.IsTaskBusy;

	internal InfoExchangePage(OperationRunner runner) : base(new InfoExchangeViewModel(runner)) {
		_InfoRow.Visibility = _InfoOptions.Visibility = Visibility.Visible;
		_Choice.Visibility = Visibility.Collapsed;
		_TargetLabel.Content = "目标文件(_M)：";
		_TargetLabel.Width = 116;
		_Target.ToolTip = "导入时生成的 PDF。批量未用替代符时沿用各源文件名；原位修改须逐份确认。";
		_Info.ToolTip = "单份可导出或导入 XML、TXT。批量导出沿用源文件名；批量导入只查找源目录同名 XML，其次 TXT。";
		Model.Files.CollectionChanged += (_, _) => _BatchHint.Visibility = Model.Files.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
		_Info.DropDownOpened += (_, _) => {
			var text = _Info.Text;
			_Info.ItemsSource = AppContext.Recent.InfoDocuments.ToArray();
			_Info.Text = text;
		};
		_Info.PreviewDragOver += (_, e) => {
			if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
			e.Handled = true;
			e.Effects = Busy ? DragDropEffects.None : DragDropEffects.Copy;
		};
		_Info.PreviewDrop += (_, e) => {
			if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
			e.Handled = true;
			if (!Busy && paths.Length == 1 && Path.GetExtension(paths[0]).ToLowerInvariant() is ".xml" or ".txt") _Info.Text = paths[0];
		};
		_BrowseInfo.Click += Browse_Click;
		_Export.Click += (_, _) => Export();
		_Options.Content = "修改 PDF 设置…";
		_Options.Click += (_, _) => ShowOptions();
		_InfoOptions.Click += (_, _) => ShowInfoOptions();
		_Apply.Content = "生成目标文件(_S)";
		_Apply.Click += (_, _) => RunDefaultAction();
	}

	void Browse_Click(object sender, RoutedEventArgs e) {
		if (Busy) return;
		try {
			var file = _Files.Items.Cast<SourceItem.Pdf>().FirstOrDefault();
			var dialog = new OpenFileDialog {
				Title = "选择或指定信息文件", CheckFileExists = false, CheckPathExists = false, DefaultExt = ".xml",
				Filter = "支持的信息文件 (*.xml,*.txt)|*.xml;*.txt|XML 信息文件 (*.xml)|*.xml|简易文本书签文件(*.txt)|*.txt",
				FileName = String.IsNullOrWhiteSpace(_Info.Text) && file != null ? Path.ChangeExtension(file.FilePath, ".xml") : _Info.Text
			};
			if (dialog.ShowDialog(Window.GetWindow(this)) == true) _Info.Text = dialog.FileName;
		}
		catch (Exception ex) { Common.Dialogs.ShowError("无法选择信息文件", ex); }
	}

	internal void ShowInfoOptions() {
		if (!Busy && CommitEdits()) InfoOptionsDialog.Edit(Window.GetWindow(this));
	}
	internal void ShowOptions() {
		if (!Busy && CommitEdits()) PatcherOptionsDialog.Edit(Window.GetWindow(this), (_Files.SelectedItem as SourceItem.Pdf)?.FilePath.ToString());
	}
	internal void Export() => Run(true);
	internal void RunDefaultAction() => Run(false);

	void Run(bool export) {
		if (Busy || !CommitEdits()) return;
		if (!_Files.HasItems) {
			Common.Dialogs.ShowInfo("请添加需要处理的 PDF 文件。");
			return;
		}
		try {
			if (export || PrepareTarget()) Model.Run(_Files.Items.Cast<SourceItem.Pdf>().ToArray(), _Info.Text.Trim(), export);
		}
		catch (Exception ex) { Common.Dialogs.ShowError(ex.Message); }
	}
}
