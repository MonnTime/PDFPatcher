using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.Services.Ocr;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views.Pages;

public partial class OcrPage : UserControl, IResettableControl, IDocumentSource
{
	readonly OperationRunner _Runner;
	OcrViewModel Model => (OcrViewModel)DataContext;
	int _Detection;
	bool _Loading;
	string _RapidError;

	internal OcrPage(OperationRunner runner) {
		_Runner = runner;
		InitializeComponent();
		_Target.SuggestFileName = () => _Source.Files.Length > 1 ? "<源文件名>-识别.pdf" :
			Path.GetFileNameWithoutExtension(_Source.Files.FirstOrDefault()) + "-识别.pdf";
		Reload();
	}

	string IDocumentSource.DocumentPath => _Source.Text;
	internal void SetSource(string path) => _Source.SelectFiles([path]);
	internal void OpenFiles() => _Source.BrowseFile();

	void IResettableControl.Reset() {
		AppContext.Ocr = new OcrOptions();
		Reload();
	}

	public void Reload() {
		_Loading = true;
		DataContext = new OcrViewModel(_Runner);
		var options = Model.Options;
		_Engine.SelectedIndex = (int)Model.Engine;
		var languages = new Dictionary<int, string> { [0] = "不使用" };
		for (int i = 0; i < Constants.Ocr.LangIDs.Length; i++) languages.Add(Constants.Ocr.LangIDs[i], Constants.Ocr.LangNames[i]);
		if (!languages.ContainsKey(options.OcrLangID)) languages.Add(options.OcrLangID, "未支持：" + options.OcrLangID);
		_Language.ItemsSource = languages;
		_Language.SelectedValue = options.OcrLangID;
		_Range.Text = options.PageRanges ?? String.Empty;
		_Direction.SelectedIndex = (int)options.WritingDirection;
		_Mono.IsChecked = !options.PreserveColor;
		_Loading = false;
		Detect_Click(null, null);
	}

	async void Detect_Click(object sender, RoutedEventArgs e) {
		int id = ++_Detection;
		_RapidError = "正在检查离线组件…";
		UpdateAvailability();
		string error = null;
		try { await Task.Run(() => RapidOcrSession.VerifyPackage(false)); }
		catch (Exception ex) { error = ex.Message; }
		if (id != _Detection) return;
		_RapidError = error;
		UpdateAvailability();
	}

	void Selection_Changed(object sender, SelectionChangedEventArgs e) {
		if (_Loading || DataContext is not OcrViewModel || _Language.SelectedValue is not int lang) return;
		Model.Engine = (OcrEngine)_Engine.SelectedIndex;
		Model.Options.OcrLangID = lang;
		UpdateAvailability();
	}

	void UpdateAvailability() {
		bool rapid = Model.Engine == OcrEngine.Rapid;
		int lang = Model.Options.OcrLangID;
		bool available = rapid ? _RapidError == null && lang is 2052 or 1033 :
			Model.Engine == OcrEngine.Modi && OcrEngineCatalog.HasModi(lang);
		_Recognize.IsEnabled = available;
		_Availability.Text = available
			? rapid ? "本次运行使用 RapidOCR，仅支持清晰横排的简体中文、英文及混排。写回建议保留颜色并导出原始结果。" : "本次运行使用已安装的 MODI。"
			: (rapid ? _RapidError ?? "请选择简体中文或英文。" :
				Model.Engine == OcrEngine.Modi ? "未安装 MODI 或所选识别语言。" :
				"未选择识别引擎。" + (_RapidError ?? "已检测到 RapidOCR，请手动选择。")) + " 可直接用已有 XML 写入 PDF。";
	}

	void Source_DragOver(object sender, DragEventArgs e) {
		if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
			e.Handled = true;
			e.Effects = DragDropEffects.Copy;
		}
	}

	void Source_Drop(object sender, DragEventArgs e) {
		if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
		e.Handled = true;
		var files = paths.Where(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(p)).ToArray();
		if (files.Length != 0 && !AppContext.MainForm.IsTaskBusy) _Source.SelectFiles(files);
	}

	void History_Opened(object sender, EventArgs e) {
		var text = _Result.Text;
		_Result.ItemsSource = AppContext.Recent.InfoDocuments.ToArray();
		_Result.Text = text;
	}

	void Result_Drag(object sender, DragEventArgs e) {
		if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
		e.Handled = true;
		e.Effects = DragDropEffects.None;
		if (AppContext.MainForm.IsTaskBusy || (e.AllowedEffects & DragDropEffects.Copy) == 0
			|| e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files
			|| Path.GetExtension(files[0]).ToLowerInvariant() is not (".xml" or ".txt") || !File.Exists(files[0])) return;
		e.Effects = DragDropEffects.Copy;
		if (e.RoutedEvent == PreviewDropEvent) _Result.Text = files[0];
	}

	void Result_Click(object sender, RoutedEventArgs e) {
		var dialog = new SaveFileDialog {
			Filter = "识别结果 (*.xml)|*.xml|纯文本 (*.txt)|*.txt",
			OverwritePrompt = false,
			FileName = String.IsNullOrWhiteSpace(_Result.Text) ? Path.ChangeExtension(_Source.Files.FirstOrDefault(), ".xml") : _Result.Text
		};
		if (dialog.ShowDialog(Window.GetWindow(this)) == true) _Result.Text = dialog.FileName;
	}

	void Recognize_Click(object sender, RoutedEventArgs e) => RunDefaultAction();
	void Import_Click(object sender, RoutedEventArgs e) => WritePdf();
	internal void RunDefaultAction() => Run(false);
	internal void WritePdf() => Run(true);

	void Run(bool import) {
		if (_Runner.IsBusy || AppContext.MainForm.IsTaskBusy) return;
		var files = _Source.Files;
		if (!File.Exists(files.FirstOrDefault())) {
			Common.Dialogs.ShowError(Messages.SourceFileNotFound);
			return;
		}
		if (import && (String.IsNullOrWhiteSpace(_Target.Text) || String.IsNullOrWhiteSpace(_Result.Text))) {
			Common.Dialogs.ShowError("请指定已有识别结果 XML 和另存的 PDF 路径。");
			return;
		}
		if (!import && !_Recognize.IsEnabled) {
			Common.Dialogs.ShowError(_Availability.Text);
			return;
		}
		var o = Model.Options;
		o.WritingDirection = (WritingDirection)_Direction.SelectedIndex;
		o.PageRanges = _Range.Text;
		o.PreserveColor = _Mono.IsChecked != true;
		Model.Run(files, _Result.Text, _Target.Text, import, job => OcrPreview.Confirm(this, job));
	}
}
