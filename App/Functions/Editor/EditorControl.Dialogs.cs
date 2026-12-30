using System.Drawing;
using System.Windows.Forms;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.Functions;

public sealed partial class EditorControl
{
	PagePropertyForm _pageForm;
	string _imageExtension = Constants.FileExtensions.Png;

	bool IEditView.HasShell => AppContext.MainForm.ShellBridge != null;
	void IEditView.OpenInShell(string path) => AppContext.MainForm.OpenFileWithEditor(path);

	string IEditView.ChooseZoom() {
		using var form = new ZoomRateEntryForm();
		return form.ShowDialog(this) == DialogResult.OK ? form.ZoomRate : null;
	}

	(string, float, bool, bool)? IEditView.ChooseCoordinates() {
		using var form = new NewCoordinateEntryForm();
		return form.ShowDialog(this) == DialogResult.OK
			? (form.CoordinateName, form.AdjustmentValue, form.IsAbsolute, form.IsProportional) : null;
	}

	(int, bool)? IEditView.ChoosePageShift(bool following) {
		using var form = new ShiftPageNumberEntryForm { TakeFollowing = following };
		return form.ShowDialog(this) == DialogResult.OK ? (form.ShiftNumber, form.TakeFollowing) : null;
	}

	string IEditView.ChooseBookmarkFile(string path) {
		using var dialog = new SaveFileDialog {
			DefaultExt = Constants.FileExtensions.Xml,
			OverwritePrompt = false, // DocumentSave 按最终扩展名确认。
			Title = "指定保存文件的路径",
			Filter = Constants.FileExtensions.XmlFilter + "|" + Constants.FileExtensions.TxtFilter
		};
		var file = new FilePath(path);
		if (file.ExistsFile) {
			dialog.InitialDirectory = file.Directory;
			dialog.FileName = file.FileNameWithoutExtension;
		}
		return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
	}

	DocumentSave IEditView.ChoosePdfSave(out string source, out PdfInfoXmlDocument bookmarks) {
		source = null;
		bookmarks = null;
		if (IsBusy || AppContext.MainForm.IsTaskBusy) return null;
		var model = _controller.Model;
		using var form = new SavePdfForm(this, model.GetPdfFilePath(), model.LastSavedPdfPath, model.Document);
		if (form.ShowDialog(this) != DialogResult.OK) return null;
		source = form.SourceFilePath;
		bookmarks = form.Bookmarks;
		return form.Save;
	}

	System.ComponentModel.BackgroundWorker IEditView.PrepareSaveWorker() {
		AppContext.MainForm.ResetWorker();
		return AppContext.MainForm.GetWorker();
	}
	void IEditView.ReportSave(Tracker.Category category, string message) =>
		AppContext.MainForm.ShellBridge?.ReportSave(category, message);

	string IEditView.ChooseDocument(bool import) {
		using var dialog = new OpenFileDialog {
			DefaultExt = import ? Constants.FileExtensions.Xml : Constants.FileExtensions.Pdf,
			Title = import ? "打开需要导入的书签文件" : "打开需要编辑的文件",
			Filter = Constants.FileExtensions.AllEditableFilter
		};
		return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
	}

	string IEditView.ChoosePageImage(string name) {
		using var dialog = new SaveFileDialog {
			FileName = name, DefaultExt = _imageExtension, Filter = Constants.FileExtensions.ImageFilter
		};
		if (dialog.ShowDialog(this) != DialogResult.OK) return null;
		_imageExtension = ((FilePath)dialog.FileName).FileExtension;
		return dialog.FileName;
	}

	void IEditView.ShowDocumentProperties() {
		using var form = new DocumentInfoForm {
			Document = _controller.Model.PdfDocument, InfoDocument = _controller.Model.Document
		};
		form.ShowDialog(this);
	}

	void IEditView.ShowPageProperties(int page, Point location) {
		using var current = _controller.Model.PdfDocument.LoadPage(page - 1);
		if (_pageForm?.IsDisposed != false) _pageForm = new PagePropertyForm();
		_pageForm.Location = _ViewerBox.PointToScreen(location);
		if (!_pageForm.Visible) _pageForm.Show(this);
		_pageForm.LoadPage(_controller.Model.PdfDocument, current);
		_pageForm.Activate();
	}
}
