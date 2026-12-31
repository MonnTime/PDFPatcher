using System;
using System.Windows.Forms;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;

namespace PDFPatcher.Functions
{
	sealed partial class SavePdfForm : Form
	{
		readonly PdfInfoXmlDocument _bookmarkDocument;
		readonly IDocumentEditor _Owner;
		internal DocumentSave Save { get; private set; }
		internal PdfInfoXmlDocument Bookmarks => _bookmarkDocument;

		public string SourceFilePath => _SourceFileBox.Text;

		SavePdfForm() {
			InitializeComponent();
			_OptionsBox.Options = AppContext.Editor;
			_OptionsBox.ForEditor = true;
		}

		public SavePdfForm(IDocumentEditor owner, string sourcePath, string targetPath, PdfInfoXmlDocument bookmarkDocument) : this() {
			_Owner = owner;
			if (!String.IsNullOrEmpty(sourcePath)) {
				_SourceFileBox.Text = sourcePath;
				_SourceFileBox.Enabled = false;
			}
			if (!String.IsNullOrEmpty(targetPath)) {
				_TargetFileBox.Text = targetPath;
			}
			else {
				targetPath = sourcePath;
			}
			if (!targetPath.IsNullOrWhiteSpace()) {
				var p = new FilePath(targetPath);
				_TargetFileBox.FileDialog.FileName = p.FileName;
				_TargetFileBox.FileDialog.InitialDirectory = p.Directory;
			}
			_bookmarkDocument = new PdfInfoXmlDocument();
			using (var r = bookmarkDocument.CreateNavigator().ReadSubtree()) {
				_bookmarkDocument.Load(r);
			}

			_OverwriteBox.CheckedChanged += (s, args) => _TargetFileBox.Enabled = !_OverwriteBox.Checked;
			if (AppContext.Editor.DefaultOverwriteDocument) {
				_OverwriteBox.Checked = true;
			}
		}

		void ImportBookmarkForm_Load(object sender, EventArgs e) {
			_TargetFileBox.FileMacroMenu.LoadStandardSourceFileMacros();
			_OptionsBox.OnLoad();
		}

		void _OkButton_Click(object source, EventArgs args) {
			var s = _SourceFileBox.Text;
			var t = _OverwriteBox.Checked ? _SourceFileBox.Text : _TargetFileBox.Text;
			if (String.IsNullOrEmpty(s)) {
				FormHelper.ErrorBox(Messages.SourceFileNotFound);
				return;
			}
			if (String.IsNullOrEmpty(t)) {
				FormHelper.ErrorBox(Messages.TargetFileNotSpecified);
				return;
			}
			try {
				_OptionsBox.Apply();
				if ((Editor.EditorPageLabels.Cleared(_bookmarkDocument) || _bookmarkDocument.PageLabels.Count > 0)
					&& (AppContext.Editor.PageLabels.Count > 0 || !AppContext.Importer.ImportViewerPreferences)) {
					Dialogs.ShowError("页码标签与保存设置冲突。请清除保存设置中的替代页码标签，并启用导入阅读器设置后重试。");
					return;
				}
				if (FileHelper.HasFileNameMacro(t)) {
					using var pdf = PdfHelper.OpenPdfFile(s, true, false);
					if (pdf == null) {
						return;
					}
					// 与 Worker.PatchDocument 一致，先应用导入的文档属性，再展开替代符。
					var info = AppContext.Editor.MetaData.SpecifyMetaData ? AppContext.Editor.MetaData
						: new DocInfoImporter(AppContext.Importer, _bookmarkDocument).ImportDocumentInformation()
							?? DocInfoExporter.RewriteDocInfoWithEncoding(pdf, AppContext.Encodings.DocInfoEncoding);
					DocInfoImporter.ImportDocumentInformation(info, pdf, s);
					t = Worker.ReplaceTargetFileNameMacros(s, t, pdf);
				}
				t = FileHelper.MakePathRootedAndWithExtension(t, s, Constants.FileExtensions.Pdf, true);
				Save = DocumentSave.Confirm(_Owner, s, t, _OverwriteBox.Checked);
				if (Save == null) {
					return;
				}
			}
			catch (Exception ex) {
				Dialogs.ShowError("无法保存 PDF 文件", ex);
				return;
			}

			DialogResult = DialogResult.OK;
			Close();
		}

		void _CancelButton_Click(Object source, EventArgs args) {
			DialogResult = DialogResult.Cancel;
			_OptionsBox.Apply();
			Close();
		}
	}
}
