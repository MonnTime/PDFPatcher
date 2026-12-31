using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using Forms = System.Windows.Forms;

namespace PDFPatcher.Views.Pages;

public partial class ExtractImagePage : UserControl, IResettableControl, IDocumentSource
{
	readonly OperationRunner _Runner;
	ExtractImageViewModel Model => (ExtractImageViewModel)DataContext;

	internal ExtractImagePage(OperationRunner runner) {
		InitializeComponent();
		_Runner = runner;
		_Mask.ItemsSource = new[] { "0000", "000", "0", "图片0000" };
		Reload();
	}

	string IDocumentSource.DocumentPath => _Source.Text;
	internal void SetSource(string path) => _Source.SelectFiles([path]);
	internal void OpenFiles() => _Source.BrowseFile();

	void IResettableControl.Reset() {
		AppContext.ImageExtracter = new ImageExtracterOptions();
		Reload();
	}

	public void Reload() {
		DataContext = new ExtractImageViewModel(_Runner);
		var o = Model.Options;
		_Target.Text = o.OutputPath ?? String.Empty;
		_Range.Text = o.PageRange ?? String.Empty;
		_Mask.Text = o.FileMask ?? String.Empty;
		_Width.Value = o.MinWidth;
		_Height.Value = o.MinHeight;
		_Tiff.IsChecked = !o.MonoPng;
		_Png.IsChecked = o.MonoPng;
		Preview_Changed(null, null);
	}

	void Source_Selected(object sender, EventArgs e) {
		if (Model.AutoOutput && _Source.Files.FirstOrDefault() is string path) {
			_Target.Text = Path.ChangeExtension(path, null);
		}
	}

	void Source_DragOver(object sender, DragEventArgs e) {
		if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
			e.Handled = true;
			e.Effects = DragDropEffects.Copy;
		}
	}

	void Source_Drop(object sender, DragEventArgs e) {
		if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) {
			e.Handled = true;
			var files = paths.Where(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).ToArray();
			if (files.Length > 0 && !AppContext.MainForm.IsTaskBusy) {
				_Source.SelectFiles(files);
			}
		}
	}

	void Target_Opened(object sender, EventArgs e) {
		var path = _Target.Text;
		_Target.ItemsSource = AppContext.Recent.Folders.ToArray();
		_Target.Text = path;
	}

	void Browse_Click(object sender, RoutedEventArgs e) {
		var path = FileHelper.IsPathValid(_Target.Text) ? _Target.Text : _Source.Files.FirstOrDefault();
		using var dialog = new Forms.FolderBrowserDialog { Description = "请选择保存图片的文件夹" };
		if (FileHelper.IsPathValid(path)) {
			dialog.SelectedPath = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
		}
		if (dialog.ShowDialog(new Dialogs.NativeDialogOwner(Window.GetWindow(this))) == Forms.DialogResult.OK) {
			_Target.Text = dialog.SelectedPath;
		}
	}

	void Preview_Changed(object sender, RoutedEventArgs e) {
		if (_Preview == null) {
			return;
		}
		try {
			_Preview.Text = String.Join("  ", new[] { 1, 2, 3, 11, 12, 13, 100 }.Select(i => i.ToString(_Mask.Text) + ".jpg"));
		}
		catch (FormatException) {
			_Preview.Text = "文件名掩码无效。";
		}
	}

	void Extract_Click(object sender, RoutedEventArgs e) => RunDefaultAction();

	internal void RunDefaultAction() {
		if (_Runner.IsBusy || AppContext.MainForm.IsTaskBusy) {
			return;
		}
		var files = _Source.Files;
		if (!File.Exists(files.FirstOrDefault())) {
			Common.Dialogs.ShowError(Messages.SourceFileNotFound);
			return;
		}
		if (String.IsNullOrWhiteSpace(_Target.Text)) {
			Browse_Click(null, null);
			if (String.IsNullOrWhiteSpace(_Target.Text)) {
				return;
			}
		}
		static bool Valid(double n) => n is >= 0 and <= 10000 && n == Math.Truncate(n);
		if (!Valid(_Width.Value) || !Valid(_Height.Value)) {
			Common.Dialogs.ShowError("最小宽度和高度必须是 0 到 10000 的整数。");
			return;
		}
		var o = Model.Options;
		o.MinWidth = (int)_Width.Value;
		o.MinHeight = (int)_Height.Value;
		o.MonoPng = _Png.IsChecked == true;
		o.PageRange = _Range.Text;
		o.OutputPath = _Target.Text;
		o.FileMask = _Mask.Text;
		Model.Extract(files.ToArray());
	}
}
