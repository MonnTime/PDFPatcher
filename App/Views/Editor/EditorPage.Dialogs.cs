using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Windows.Input;
using Clipboard = System.Windows.Clipboard;
using DataObject = System.Windows.DataObject;
using DataFormats = System.Windows.DataFormats;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Editor;

// 隐藏文档保存时也由主窗口拥有保存框。
public sealed partial class EditorPage
{
	System.Windows.Window DialogOwner => System.Windows.Window.GetWindow(this) ?? System.Windows.Application.Current.MainWindow;
	BookmarkSearchDialog _searchForm;
	InsertBookmarkWindow _insertForm;
	PageLabelWindow _labelForm;
	PagePropertyWindow _pageForm;
	AutoBookmarkWindow _autoBookmarkForm;
	(bool Merge, bool Keep)? _autoOptions;
	string _imageExtension = Constants.FileExtensions.Png;

	bool IEditView.HasShell => AppContext.Shell != null;
	void IEditView.OpenInShell(string path) => AppContext.Shell.OpenFileInEditor(path);
	void IEditView.ToggleFullScreen() => AppContext.Shell.ExecutePageCommand(Commands.FullScreenDisplay);
	BackgroundWorker IEditView.PrepareSaveWorker() => AppContext.Shell.PrepareSaveWorker();
	void IEditView.ReportSave(Tracker.Category category, string message) {
		UpdateState();
		AppContext.Shell?.ReportSave(category, message);
	}
	internal static OpenFileDialog DocumentDialog(bool import) => new() {
		DefaultExt = Constants.FileExtensions.Pdf, Filter = Constants.FileExtensions.AllEditableFilter,
		Title = import ? "打开需要导入的书签文件" : "打开需要编辑的文件"
	};
	string IEditView.ChooseDocument(bool import) {
		var dialog = DocumentDialog(import);
		return dialog.ShowDialog(DialogOwner) == true ? dialog.FileName : null;
	}
	string IEditView.ChooseBookmarkFile(string path) {
		var file = new FilePath(path);
		var dialog = new SaveFileDialog {
			DefaultExt = Constants.FileExtensions.Xml, OverwritePrompt = false,
			Title = "保存书签 XML 或导出简易 TXT", Filter = Constants.FileExtensions.XmlFilter + "|" + Constants.FileExtensions.TxtFilter,
			InitialDirectory = file.Directory, FileName = file.FileNameWithoutExtension
		};
		return dialog.ShowDialog(DialogOwner) == true ? dialog.FileName : null;
	}
	DocumentSave IEditView.ChoosePdfSave(out string source, out PdfInfoXmlDocument bookmarks) {
		source = null;
		bookmarks = null;
		if (IsBusy || AppContext.Shell.IsTaskBusy) return null;
		CloseTools();
		var model = _controller.Model;
		var form = new SavePdfDialog(this, model.GetPdfFilePath(), model.LastSavedPdfPath, model.Document) {
			Owner = System.Windows.Application.Current.MainWindow
		};
		if (form.ShowDialog() != true) return null;
		source = form.SourceFilePath;
		bookmarks = form.Bookmarks;
		return form.Save;
	}
	string IEditView.ChoosePageImage(string name) {
		var dialog = new SaveFileDialog { FileName = name, DefaultExt = _imageExtension, Filter = Constants.FileExtensions.ImageFilter, OverwritePrompt = false };
		if (dialog.ShowDialog(DialogOwner) != true) return null;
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
		if (new ReaderOptionsDialog { Owner = System.Windows.Window.GetWindow(this) }.ShowDialog() == true)
			AppContext.Shell.ExecutePageCommand(EditorCommands.ApplyOptions);
	}
	void IEditView.ShowDocumentProperties() {
		var model = _controller.Model;
		var dialog = new DocumentInfoDialog(model) { Owner = System.Windows.Window.GetWindow(this) };
		if (dialog.ShowDialog() == true && dialog.Changes != null) model.Undo.AddUndo("更改文档属性", dialog.Changes);
	}
	Point ScreenPoint(Point point) {
		var origin = _ViewerBox.Viewport.PointToScreen(default);
		return new Point((int)origin.X + point.X, (int)origin.Y + point.Y);
	}
	T Own<T>(T tool, Action clear) where T : EditorToolWindow {
		var document = _controller.Model.Document;
		var pdf = _controller.Model.PdfDocument;
		tool.Owner = System.Windows.Window.GetWindow(this);
		tool.ReturnFocus = _ViewerBox;
		tool.Current = () => IsVisible && IsEnabled && !IsDisposed && !IsBusy && document == _controller.Model.Document
			&& pdf == _controller.Model.PdfDocument && pdf is { IsDisposed: false } && FinishEditing();
		tool.Closed += (_, _) => {
			tool.Current = null;
			clear();
		};
		return tool;
	}
	void IEditView.ShowPageProperties(int page, Point location) {
		_pageForm?.Close();
		_pageForm = Own(new PagePropertyWindow(_controller, page), () => _pageForm = null);
		_pageForm.ShowAt(ScreenPoint(location));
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
		if (_autoBookmarkForm == null) {
			_autoBookmarkForm = Own(new AutoBookmarkWindow(_controller), () => _autoBookmarkForm = null);
			if (_autoOptions is { } options) {
				_autoBookmarkForm.MergeTitles = options.Merge;
				_autoBookmarkForm.KeepBookmarks = options.Keep;
				_autoOptions = null;
			}
		}
		_autoBookmarkForm.RefreshRows();
		if (!_autoBookmarkForm.IsVisible) _autoBookmarkForm.ShowAt(EditorToolWindow.CursorPosition.Transpose(-16, -16));
	}
	void IEditView.CloseAutoBookmark() {
		_autoOptions = null;
		_autoBookmarkForm?.Close();
	}
	void IEditView.ShowPageLabel(int page) {
		_labelForm?.Close();
		var model = _controller.Model;
		if (model.PdfDocument == null || page < 1 || page > model.PdfDocument.PageCount) return;
		_labelForm = Own(new PageLabelWindow(page, model.PageLabels.Find(page),
			(label, remove) => EditorPageLabels.Change(model, _ViewerBox, label, remove)), () => _labelForm = null);
		_labelForm.ShowAt(EditorToolWindow.CursorPosition.Transpose(-16, -16));
	}
	bool IEditView.InsertWithoutText => Keyboard.Modifiers == ModifierKeys.Control;
	void IEditView.ShowInsertBookmark(Point point, EditModel.Region region) {
		if (region.Position.Page <= 0) return;
		if (_insertForm == null) {
			_insertForm = Own(new InsertBookmarkWindow((title, page, y, mode, x) => {
				_controller.Model.LockDownViewer = true;
				try {
					((IEditView)this).BookmarksVisible = true;
					_controller.InsertBookmark(title, page, y, mode, x);
				}
				finally { _controller.Model.LockDownViewer = false; }
			}), () => _insertForm = null);
			_insertForm.IsVisibleChanged += (_, e) => _ViewerBox.ShowPinPoint = (bool)e.NewValue;
		}
		var selection = _ViewerBox.SelectionRegion;
		if (!selection.IsEmpty) point = _ViewerBox.TransposeVirtualImageToClient(
			_ViewerBox.IsReversalLayout ? selection.Right : selection.Left, selection.Top);
		var title = Regex.Replace(region.Text ?? "", @"\s{2,}", " ").Trim();
		_insertForm.Open(ScreenPoint(point), region.Position.Page, region.Position.PageX, region.Position.PageY, title,
			Regex.IsMatch(title, @"^ *[（\(\<【〖]?(?:第一[篇章节部節]|一[、\.，\)） 】〗]|1[\)）、])"), region.LiteralTextSource);
	}

	static List<BookmarkElement> _copies;
	[System.Runtime.InteropServices.DllImport("ole32.dll", PreserveSig = false)]
	static extern void OleFlushClipboard();

	static void Copy(DataObject data) {
		// 分开设置和持久化，避免重试时反复通知剪贴板监听器。
		RetryClipboard(() => Clipboard.SetDataObject(data, false));
		RetryClipboard(OleFlushClipboard);
	}
	static void RetryClipboard(Action operation) {
		for (int retry = 0; ; retry++) {
			try { operation(); return; }
			catch (System.Runtime.InteropServices.ExternalException ex) when (ex.ErrorCode == unchecked((int)0x800401D0) && retry < 10) {
				// STA 等待期间仍需处理其他进程读取延迟格式发来的同步消息。
				System.Threading.Thread.CurrentThread.Join(100);
			}
		}
	}
	void IEditView.CopyText(string text) {
		var data = new DataObject();
		data.SetText(text);
		Copy(data);
	}
	void IEditView.CopyImage(Bitmap image) {
		using var stream = new System.IO.MemoryStream();
		image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
		stream.Position = 0;
		var bitmap = System.Windows.Media.Imaging.BitmapFrame.Create(stream,
			System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
		bitmap.Freeze();
		var data = new DataObject();
		data.SetImage(bitmap);
		Copy(data);
	}
	void IEditView.CopyBookmarks(List<BookmarkElement> items, string text) {
		var snapshot = new PdfInfoXmlDocument();
		var copies = items.ConvertAll(item => (BookmarkElement)snapshot.ImportNode(item, true));
		using var marker = new System.IO.MemoryStream(new byte[] { 1 });
		var data = new DataObject();
		data.SetData(nameof(PDFPatcher), marker, false);
		if (!string.IsNullOrEmpty(text)) data.SetText(text);
		Copy(data);
		_copies = copies;
	}
	void IEditView.PasteBookmarks(XmlElement target, bool asChild) {
		try {
			System.Windows.IDataObject data = null;
			RetryClipboard(() => data = Clipboard.GetDataObject());
			if (data == null) return;
			// OLE 延迟读取格式和内容时仍可能遇到占用。重试同一个数据对象，避免重新选择粘贴来源。
			bool external = false;
			RetryClipboard(() => external = !data.GetDataPresent(nameof(PDFPatcher), false));
			var items = _copies;
			if (external) {
				string text = null;
				RetryClipboard(() => text = data.GetData(DataFormats.UnicodeText) as string);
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
