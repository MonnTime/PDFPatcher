using System;
using System.Windows;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views.Dialogs;

public partial class SavePdfDialog : Window
{
	readonly IDocumentEditor _editor;
	PatcherOptions _options;
	internal DocumentSave Save { get; private set; }
	internal PdfInfoXmlDocument Bookmarks { get; } = new();
	internal string SourceFilePath => _SourceFileBox.Text;

	internal SavePdfDialog(IDocumentEditor editor, string source, string target, PdfInfoXmlDocument document) {
		InitializeComponent();
		_editor = editor;
		using var reader = document.CreateNavigator().ReadSubtree();
		Bookmarks.Load(reader);
		_options = PatcherViewModel.Copy(AppContext.Editor);
		_options.MetaData.SpecifyMetaData = false;
		_SourceFileBox.Text = source ?? "";
		_SourceFileBox.IsEnabled = String.IsNullOrEmpty(source);
		_TargetFileBox.Text = target ?? "";
		_TargetFileBox.SuggestFileName = () => SourceFilePath;
		_OverwriteBox.Checked += (_, _) => _TargetFileBox.IsEnabled = false;
		_OverwriteBox.Unchecked += (_, _) => _TargetFileBox.IsEnabled = true;
		_OverwriteBox.IsChecked = _options.DefaultOverwriteDocument;
	}

	void Options_Click(object sender, RoutedEventArgs e) {
		try { _options = PatcherOptionsDialog.EditSaveOptions(this, SourceFilePath, _options); }
		catch (Exception ex) { Common.Dialogs.ShowError("无法打开保存选项", ex); }
	}

	void Accept(object sender, RoutedEventArgs e) {
		var source = SourceFilePath;
		bool overwrite = _OverwriteBox.IsChecked == true;
		var target = overwrite ? source : _TargetFileBox.Text;
		try {
			if (String.IsNullOrWhiteSpace(source)) throw new ArgumentException(Messages.SourceFileNotFound);
			if (String.IsNullOrWhiteSpace(target)) throw new ArgumentException(Messages.TargetFileNotSpecified);
			if (!AppContext.Importer.ImportDocProperties && Bookmarks.DocumentElement[Constants.Info.ThisName]?.HasAttributes == true) {
				Common.Dialogs.ShowError("当前信息文件包含文档属性。请在信息文件设置中启用“导入文档属性”后重试。");
				return;
			}
			if ((Functions.Editor.EditorPageLabels.Cleared(Bookmarks) || Bookmarks.PageLabels.Count > 0)
				&& (_options.PageLabels.Count > 0 || !AppContext.Importer.ImportViewerPreferences)) {
				Common.Dialogs.ShowError("页码标签与保存设置冲突。请清除保存设置中的替代页码标签，并启用导入阅读器设置后重试。");
				return;
			}
			if (FileHelper.HasFileNameMacro(target)) {
				using var pdf = PdfHelper.OpenPdfFile(source, true, false);
				if (pdf == null) return;
				var info = new DocInfoImporter(AppContext.Importer, Bookmarks).ImportDocumentInformation()
					?? DocInfoExporter.RewriteDocInfoWithEncoding(pdf, AppContext.Encodings.DocInfoEncoding);
				DocInfoImporter.ImportDocumentInformation(info, pdf, source);
				target = Worker.ReplaceTargetFileNameMacros(source, target, pdf);
			}
			target = FileHelper.MakePathRootedAndWithExtension(target, source, Constants.FileExtensions.Pdf, true);
			Save = DocumentSave.Confirm(_editor, source, target, overwrite);
			if (Save == null) return;
			_options.DefaultOverwriteDocument = AppContext.Editor.DefaultOverwriteDocument;
			AppContext.Editor = _options;
			DialogResult = true;
		}
		catch (Exception ex) { Common.Dialogs.ShowError("无法保存 PDF 文件", ex); }
	}
}
