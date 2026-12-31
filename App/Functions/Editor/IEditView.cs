using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Xml;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;

namespace PDFPatcher.Functions.Editor;

// 每个控制器只持有所属文档的视图。后台任务完成后也必须使用原视图。
internal interface IEditView : IDocumentEditor
{
	new string DocumentPath { get; set; }
	bool AffectsDescendantBookmarks { get; }
	bool InsertBeforeCurrent { get; }
	bool CanUndo { set; }
	void ResetUndoMenu();
	bool EditingEnabled { set; }
	bool ReaderEnabled { set; }
	bool BookmarksVisible { get; set; }
	IBookmarkView Bookmark { get; }
	IEditorReader Viewer { get; }
	void ApplyBookmarkFont(string name, float size);
	void ShowAutoBookmark();
	void CloseAutoBookmark();
	void ShowSearch();
	void ShowReaderOptions();
	void ShowInsertBookmark(Point point, EditModel.Region region);
	bool InsertWithoutText { get; }
	void ShowPageProperties(int page, Point location);
	void ShowPageLabel(int page);
	void ShowDocumentProperties();
	string ChoosePageImage(string name);
	string ChooseDocument(bool import);
	void OpenInShell(string path);
	bool HasShell { get; }
	string ChooseZoom();
	(string Name, float Value, bool Absolute, bool Proportional)? ChooseCoordinates();
	(int Shift, bool Following)? ChoosePageShift(bool following);
	string ChooseBookmarkFile(string path);
	DocumentSave ChoosePdfSave(out string source, out PdfInfoXmlDocument bookmarks);
	BackgroundWorker PrepareSaveWorker();
	void ReportSave(Tracker.Category category, string message);
	void ToggleFullScreen();
	void CopyText(string text);
	void CopyImage(Bitmap image);
	void CopyBookmarks(List<BookmarkElement> items, string text);
	void PasteBookmarks(XmlElement target, bool asChild);
}

internal interface IBookmarkView
{
	BookmarkElement Focused { get; }
	BookmarkElement FirstSelected { get; }
	int SelectionCount { get; }
	IList SelectedObjects { get; set; }
	List<BookmarkElement> GetSelectedElements(bool selectChildren);
	int SelectedIndex { get; }
	int GetItemCount();
	BookmarkElement GetBookmark(int index);
	void SelectObject(BookmarkElement item);
	void SelectAll();
	void DeselectAll();
	void InvertSelect();
	void Expand(XmlNode item);
	void Collapse(XmlNode item);
	void ExpandAll();
	void CollapseAll();
	void ExpandSelection(bool expand);
	void BeginEdit(BookmarkElement item);
	void CancelCellEdit();
	void Freeze();
	void Unfreeze();
	void BeginUpdate();
	void EndUpdate();
	IEnumerable Roots { set; }
	void LoadBookmarks(XmlNodeList items);
	void ClearObjects();
	void SetObjects(IEnumerable items);
	void RemoveObjects(IList items);
	void RefreshObject(XmlNode item);
	void RefreshObjects(IList items);
	void RebuildAll(bool preserveState);
	void FireBookmarkChanged();
	void ShowBookmarkProperties(BookmarkElement item);
	void ActivateEditor();
	BookmarkElement SearchBookmark(BookmarkMatcher matcher);
	List<BookmarkElement> SearchBookmarks(BookmarkMatcher matcher);
	bool HasMarker { get; }
	void MarkItems(List<BookmarkElement> items, Color color);
	void UnmarkItems(List<BookmarkElement> items);
	void ClearMarks(bool refresh);
	void SelectMarkedItems(Color color);
}

internal interface IBookmarkCoordinates
{
	PointF ToPdf(int page, float x, float y);
	PagePosition ToDisplay(BookmarkElement item);
}

internal interface IEditorReader
{
	MuPDF.Document Document { get; set; }
	MuPDF.PageLabelCollection PageLabels { get; set; }
	int CurrentPageNumber { get; set; }
	string LiteralZoom { get; set; }
	void ExecuteCommand(string command);
	void Invalidate();
	void ReplaceFile(Action commit);
	void StopRendering(Action dispose);
	ContentDirection ContentDirection { get; set; }
	MouseMode MouseMode { get; set; }
	bool HorizontalFlow { get; }
	bool IsReversalLayout { get; }
	bool GrayScale { get; set; }
	bool InvertColor { get; set; }
	bool FullPageScroll { get; set; }
	bool ShowTextBorders { get; set; }
	bool HideAnnotations { get; set; }
	Color TintColor { get; set; }
	bool UseWaitCursor { set; }
	Point PinPoint { get; set; }
	bool ShowPinPoint { set; }
	RectangleF SelectionRegion { get; set; }
	bool IsClientPointInSelection(Point point);
	Point PointToImage(Point point);
	Point GetVirtualImageOffset(int page);
	Point TransposeVirtualImageToClient(float x, float y);
	PagePoint TransposeClientToPageImage(int x, int y);
	PagePosition TransposeClientToPagePosition(int x, int y);
	PagePosition TransposeVirtualImageToPagePosition(int x, int y);
	PagePosition TransposeVirtualImageToPagePosition(int page, int x, int y);
	RectangleF MuRectangleToImageRegion(int page, MuPDF.Box box);
	PagePosition GetCurrentScrollPosition();
	void ScrollToPosition(PagePosition position);
	MuPDF.Box GetPageBound(int page);
	Bitmap GetPageImage(int page);
	Selection GetSelection();
	PageRegion GetSelectionPageRegion();
	TextInfo FindTextLines(PagePosition position);
	List<MuPDF.TextLine> FindTextLines(PageRegion region);
	int OcrLanguage { get; }
	OcrOptions OcrOptions { get; }
	List<Model.TextLine> OcrPage(int page, bool cached);
	string[] CleanUpOcrResult(List<Model.TextLine> result);
}
