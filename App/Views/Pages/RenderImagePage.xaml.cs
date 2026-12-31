using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MuPDF;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using Forms = System.Windows.Forms;

namespace PDFPatcher.Views.Pages;

public partial class RenderImagePage : UserControl, IResettableControl, IDocumentSource
{
	readonly OperationRunner _Runner;
	RenderImageViewModel Model => (RenderImageViewModel)DataContext;

	internal RenderImagePage(OperationRunner runner) {
		InitializeComponent();
		_Runner = runner;
		_Dpi.ItemsSource = new[] { "72", "96", "100", "150", "200", "300", "400", "600", "1200", "2400" };
		_Quality.ItemsSource = new[] { "95", "85", "75", "50", "30" };
		_Mask.ItemsSource = new[] { "0000", "000", "0", "图片0000" };
		Reload();
	}

	string IDocumentSource.DocumentPath => _Source.Text;
	internal void SetSource(string path) => _Source.SelectFiles([path]);
	internal void OpenFiles() => _Source.BrowseFile();

	void IResettableControl.Reset() {
		AppContext.ImageRenderer = new ImageRendererOptions();
		Reload();
	}

	public void Reload() {
		DataContext = new RenderImageViewModel(_Runner);
		var o = Model.Options;
		_Target.Text = o.ExtractImagePath ?? String.Empty;
		_Range.Text = o.ExtractPageRange ?? String.Empty;
		_Mask.Text = o.FileMask ?? String.Empty;
		_Format.SelectedIndex = (int)o.FileFormat;
		_Quality.Text = o.JpegQuality.ToString();
		_Rotation.SelectedIndex = o.Rotation / 90;
		_Dpi.Text = o.Dpi.ToString();
		_Width.Value = o.ImageWidth;
		_Ratio.Value = o.ScaleRatio;
		_ByWidth.IsChecked = o.UseSpecificWidth;
		_ByRatio.IsChecked = !o.UseSpecificWidth;
		_Gray.IsChecked = o.ColorSpace == ColorSpace.Gray;
		_Rgb.IsChecked = !_Gray.IsChecked;
		Preview_Changed(null, null);
	}

	void Source_Selected(object sender, EventArgs e) {
		if (Model.AutoOutput && _Source.Files.FirstOrDefault() is string path) {
			_Target.Text = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path));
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
		using var dialog = new Forms.FolderBrowserDialog();
		if (FileHelper.IsPathValid(path)) {
			dialog.SelectedPath = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
		}
		if (dialog.ShowDialog(new Dialogs.NativeDialogOwner(Window.GetWindow(this))) == Forms.DialogResult.OK) {
			_Target.Text = dialog.SelectedPath;
		}
	}

	void Width_Focus(object sender, KeyboardFocusChangedEventArgs e) => _ByWidth.IsChecked = true;
	void Ratio_Focus(object sender, KeyboardFocusChangedEventArgs e) => _ByRatio.IsChecked = true;

	void Preview_Changed(object sender, RoutedEventArgs e) {
		if (_Preview == null) {
			return;
		}
		try {
			var ext = new ImageRendererOptions { FileFormat = (ImageFormat)_Format.SelectedIndex }.FileFormatExtension;
			_Preview.Text = String.Join("  ", new[] { 1, 2, 3, 11, 12, 13, 100 }.Select(i => i.ToString(_Mask.Text) + ext));
		}
		catch (FormatException) {
			_Preview.Text = "文件名掩码无效。";
		}
	}

	void Render_Click(object sender, RoutedEventArgs e) => RunDefaultAction();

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
		if (!(_Width.Value >= 0 && _Width.Value <= 10000 && _Width.Value == Math.Truncate(_Width.Value))
			|| !(_Ratio.Value >= 0.1 && _Ratio.Value <= 20)) {
			Common.Dialogs.ShowError("宽度必须是 0 到 10000 的整数，比例必须在 0.1 到 20 之间。");
			return;
		}
		var o = Model.Options;
		o.ImageWidth = (int)_Width.Value;
		o.ScaleRatio = (float)_Ratio.Value;
		o.UseSpecificWidth = _ByWidth.IsChecked == true;
		o.Dpi = Single.TryParse(_Dpi.Text, out var dpi) && dpi > 0 ? Math.Min(3000, dpi) : 72;
		o.JpegQuality = Int32.TryParse(_Quality.Text, out var quality) && quality is > 0 and <= 100 ? quality : 75;
		_Dpi.Text = o.Dpi.ToString();
		_Quality.Text = o.JpegQuality.ToString();
		o.ExtractPageRange = _Range.Text;
		o.ExtractImagePath = _Target.Text;
		o.FileMask = _Mask.Text;
		o.FileFormat = (ImageFormat)_Format.SelectedIndex;
		o.ColorSpace = _Gray.IsChecked == true ? ColorSpace.Gray : ColorSpace.Rgb;
		o.Rotation = _Rotation.SelectedIndex * 90;
		Model.Render(files);
	}
}
