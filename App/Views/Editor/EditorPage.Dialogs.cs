using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using WindowInteropHelper = System.Windows.Interop.WindowInteropHelper;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Editor;

// T4 迁移前的窗体适配。隐藏文档保存时也由主窗口提供 HWND。
public sealed partial class EditorPage
{
	IntPtr IWin32Window.Handle => new WindowInteropHelper(System.Windows.Application.Current.MainWindow).Handle;
	BookmarkSearchDialog _searchForm;
	InsertBookmarkForm _insertForm;
	float _insertX;
	InsertPageLabelForm _labelForm;
	PagePropertyForm _pageForm;
	AutoBookmarkForm _autoBookmarkForm;
	string _imageExtension = Constants.FileExtensions.Png;

	bool IEditView.HasShell => AppContext.MainForm.ShellBridge != null;
	void IEditView.OpenInShell(string path) => AppContext.MainForm.OpenFileWithEditor(path);
	void IEditView.ToggleFullScreen() => AppContext.MainForm.FullScreen = !AppContext.MainForm.FullScreen;
	BackgroundWorker IEditView.PrepareSaveWorker() {
		AppContext.MainForm.ResetWorker();
		return AppContext.MainForm.GetWorker();
	}
	void IEditView.ReportSave(Tracker.Category category, string message) {
		UpdateState();
		AppContext.MainForm.ShellBridge?.ReportSave(category, message);
	}
	string IEditView.ChooseDocument(bool import) {
		using var dialog = new OpenFileDialog {
			DefaultExt = Constants.FileExtensions.Pdf, Filter = Constants.FileExtensions.AllEditableFilter,
			Title = import ? "打开需要导入的书签文件" : "打开需要编辑的文件"
		};
		return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
	}
	string IEditView.ChooseBookmarkFile(string path) {
		var file = new FilePath(path);
		using var dialog = new SaveFileDialog {
			DefaultExt = Constants.FileExtensions.Xml, OverwritePrompt = false,
			Title = "保存书签 XML 或导出简易 TXT", Filter = Constants.FileExtensions.XmlFilter + "|" + Constants.FileExtensions.TxtFilter,
			InitialDirectory = file.Directory, FileName = file.FileNameWithoutExtension
		};
		return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
	}
	DocumentSave IEditView.ChoosePdfSave(out string source, out PdfInfoXmlDocument bookmarks) {
		source = null;
		bookmarks = null;
		if (IsBusy || AppContext.MainForm.IsTaskBusy) return null;
		CloseTools();
		var model = _controller.Model;
		using var form = new SavePdfForm(this, model.GetPdfFilePath(), model.LastSavedPdfPath, model.Document);
		if (form.ShowDialog(this) != DialogResult.OK) return null;
		source = form.SourceFilePath;
		bookmarks = form.Bookmarks;
		return form.Save;
	}
	string IEditView.ChoosePageImage(string name) {
		using var dialog = new SaveFileDialog { FileName = name, DefaultExt = _imageExtension, Filter = Constants.FileExtensions.ImageFilter, OverwritePrompt = false };
		if (dialog.ShowDialog(this) != DialogResult.OK) return null;
		_imageExtension = ((FilePath)dialog.FileName).FileExtension;
		return dialog.FileName;
	}
	string IEditView.ChooseZoom() {
		var dialog = new BookmarkInputDialog(BookmarkInputDialog.Input.Zoom) { Owner = System.Windows.Window.GetWindow(this) };
		return dialog.ShowDialog() == true ? dialog.Zoom : null;
	}
	(string, float, bool, bool)? IEditView.ChooseCoordinates() {
		var dialog = new BookmarkInputDialog(BookmarkInputDialog.Input.Coordinates) { Owner = System.Windows.Window.GetWindow(this) };
		return dialog.ShowDialog() == true ? dialog.Coordinates : null;
	}
	(int, bool)? IEditView.ChoosePageShift(bool following) {
		var dialog = new BookmarkInputDialog(BookmarkInputDialog.Input.Shift, following) { Owner = System.Windows.Window.GetWindow(this) };
		return dialog.ShowDialog() == true ? dialog.Shift : null;
	}
	void IEditView.ShowReaderOptions() {
		using var form = new ReaderOptionForm();
		form.ShowDialog(this);
		AppContext.MainForm.ExecuteCommand(EditorCommands.ApplyOptions);
	}
	void IEditView.ShowDocumentProperties() {
		using var form = new DocumentInfoForm { Document = _controller.Model.PdfDocument, InfoDocument = _controller.Model.Document };
		form.ShowDialog(this);
	}
	Point ScreenPoint(Point point) {
		var origin = _ViewerBox.Viewport.PointToScreen(default);
		return new Point((int)origin.X + point.X, (int)origin.Y + point.Y);
	}
	void IEditView.ShowPageProperties(int page, Point location) {
		using var current = _controller.Model.PdfDocument.LoadPage(page - 1);
		if (_pageForm?.IsDisposed != false) _pageForm = new PagePropertyForm();
		_pageForm.Location = ScreenPoint(location);
		if (!_pageForm.Visible) _pageForm.Show(this);
		_pageForm.LoadPage(_controller.Model.PdfDocument, current);
		_pageForm.Activate();
	}
	void IEditView.ShowSearch() {
		if (_searchForm == null) {
			var document = _controller.Model.Document;
			_searchForm = new BookmarkSearchDialog(_controller, () => IsVisible && IsEnabled && !IsDisposed && !IsBusy
				&& document == _controller.Model.Document && FinishEditing()) { Owner = System.Windows.Window.GetWindow(this) };
			_searchForm.Closed += (_, _) => _searchForm = null;
			_searchForm.Show();
		}
		else _searchForm.Activate();
	}
	void IEditView.ShowAutoBookmark() {
		if (_autoBookmarkForm?.IsDisposed != false) _autoBookmarkForm = new AutoBookmarkForm(_controller);
		if (!_autoBookmarkForm.Visible) {
			_autoBookmarkForm.Location = System.Windows.Forms.Cursor.Position.Transpose(-16, -16);
			_autoBookmarkForm.Show(this);
		}
		_autoBookmarkForm.SetValues(_controller.Model.TitleStyles);
	}
	void IEditView.CloseAutoBookmark() {
		_autoBookmarkForm?.Dispose();
		_autoBookmarkForm = null;
	}
	void IEditView.ShowPageLabel(int page) {
		_labelForm?.Dispose();
		var model = _controller.Model;
		var form = _labelForm = new InsertPageLabelForm {
			Location = System.Windows.Forms.Cursor.Position.Transpose(-16, -16),
			PageNumber = page, Model = model, Viewer = _ViewerBox
		};
		form.FormClosing += (_, _) => {
			if (!IsBusy && !IsDisposed && form.DialogResult is DialogResult.OK or DialogResult.Abort)
				EditorPageLabels.Change(model, _ViewerBox, form.PageLabel, form.DialogResult == DialogResult.Abort);
		};
		form.Show(this);
		var label = model.PageLabels.Find(page);
		if (!label.IsEmpty) form.SetValues(label);
	}
	bool IEditView.InsertWithoutText => Control.ModifierKeys == Keys.Control;
	void IEditView.ShowInsertBookmark(Point point, EditModel.Region region) {
		if (region.Position.Page <= 0) return;
		if (_insertForm?.IsDisposed != false) {
			_insertForm = new InsertBookmarkForm();
			_insertForm.VisibleChanged += (_, _) => _ViewerBox.ShowPinPoint = _insertForm.Visible;
			_insertForm.OkClicked += (_, e) => {
				var f = _insertForm;
				if (IsBusy || IsDisposed || string.IsNullOrEmpty(f.Title) && f.InsertMode != 0) {
					f.Comment = "请确认文档空闲，书签标题不能为空。";
					f.FocusTitleBox();
					e.Cancel = true;
					return;
				}
				_controller.Model.LockDownViewer = true;
				try {
					((IEditView)this).BookmarksVisible = true;
					_controller.InsertBookmark(f.Title, f.TargetPageNumber, f.TargetPosition, f.InsertMode, _insertX);
				}
				finally { _controller.Model.LockDownViewer = false; }
			};
		}
		var form = _insertForm;
		var selection = _ViewerBox.SelectionRegion;
		if (!selection.IsEmpty) point = _ViewerBox.TransposeVirtualImageToClient(
			_ViewerBox.IsReversalLayout ? selection.Right : selection.Left, selection.Top);
		var anchor = ScreenPoint(point);
		var area = Screen.FromPoint(anchor).WorkingArea;
		form.Location = new Point(Math.Max(area.Left, Math.Min(area.Right - form.Width, anchor.X + 20)),
			Math.Max(area.Top, Math.Min(area.Bottom - form.Height, anchor.Y - form.Height)));
		form.TargetPosition = region.Position.PageY;
		_insertX = region.Position.PageX;
		form.Title = Regex.Replace(region.Text ?? "", @"\s{2,}", " ").Trim();
		if (Regex.IsMatch(form.Title, @"^ *[（\(\<【〖]?(?:第一[篇章节部節]|一[、\.，\)） 】〗]|1[\)）、])"))
			form.SetInsertMode(InsertBookmarkPositionType.AsChild);
		form.Comment = region.LiteralTextSource;
		if (!form.Visible) form.Show(this);
		form.TargetPageNumber = region.Position.Page;
	}

	static List<BookmarkElement> _copies;
	void IEditView.CopyText(string text) => Clipboard.SetDataObject(text, true, 10, 100);
	void IEditView.CopyImage(Bitmap image) => Clipboard.SetDataObject(image, true, 10, 100);
	void IEditView.CopyBookmarks(List<BookmarkElement> items, string text) {
		var snapshot = new PdfInfoXmlDocument();
		var copies = items.ConvertAll(item => (BookmarkElement)snapshot.ImportNode(item, true));
		var data = new DataObject(nameof(PDFPatcher), string.Empty);
		if (!string.IsNullOrEmpty(text)) data.SetText(text);
		Clipboard.SetDataObject(data, true, 10, 100);
		_copies = copies;
	}
	void IEditView.PasteBookmarks(XmlElement target, bool asChild) {
		try {
			var data = Clipboard.GetDataObject();
			if (data == null) return;
			bool external = data.GetData(nameof(PDFPatcher), false) == null;
			var items = _copies;
			if (external) {
				var text = data.GetData(DataFormats.UnicodeText) as string;
				if (string.IsNullOrWhiteSpace(text)) return;
				using (var check = new System.IO.StringReader(text)) PatchDocumentBatch.CheckBookmarkText(check, "剪贴板", false);
				var doc = new PdfInfoXmlDocument();
				using var reader = new System.IO.StringReader(text);
				OutlineManager.ImportSimpleBookmarks(reader, doc);
				items = doc.Bookmarks.ToNodeList<BookmarkElement>() as List<BookmarkElement>;
			}
			if (items.HasContent()) _BookmarkBox.CopyOrMoveElement(items, target, asChild, true, true,
				external || _BookmarkBox.AffectsDescendants);
		}
		catch (Exception ex) { Common.Dialogs.ShowError("粘贴书签失败", ex); }
	}
}
