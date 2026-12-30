using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Xml;
using BrightIdeasSoftware;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Functions.Editor;

internal sealed class BookmarkViewAdapter(BookmarkEditorView tree) : IBookmarkView
{
	public BookmarkElement Focused => tree.FocusedItem is { } item ? tree.GetBookmark(item.Index) : null;
	public BookmarkElement FirstSelected => tree.GetFirstSelectedModel<BookmarkElement>();
	public int SelectionCount => tree.SelectedIndices.Count;
	public IList SelectedObjects { get => tree.SelectedObjects; set => tree.SelectedObjects = value; }
	public List<BookmarkElement> GetSelectedElements(bool selectChildren) => tree.GetSelectedElements(selectChildren);
	public int SelectedIndex => tree.SelectedIndex;
	public int GetItemCount() => tree.GetItemCount();
	public BookmarkElement GetBookmark(int index) => tree.GetBookmark(index);
	public void SelectObject(BookmarkElement item) => tree.SelectObject(item);
	public void SelectAll() => tree.SelectAll();
	public void DeselectAll() => tree.DeselectAll();
	public void InvertSelect() => tree.InvertSelect();
	public void Expand(XmlNode item) => tree.Expand(item);
	public void Collapse(XmlNode item) => tree.Collapse(item);
	public void ExpandAll() => tree.ExpandAll();
	public void CollapseAll() => tree.CollapseAll();
	public void ExpandSelection(bool expand) {
		if (expand) tree.Expand(tree.SelectedObjects, true);
		else tree.Collapse(tree.SelectedObjects, true);
	}
	public void BeginEdit(BookmarkElement item) {
		tree.EnsureItemsVisible([item]);
		tree.SelectedObjects = new BookmarkElement[] { item };
		tree.FocusedObject = item;
		tree.ModelToItem(item).BeginEdit();
	}
	public void CancelCellEdit() => tree.CancelCellEdit();
	public void Freeze() => tree.Freeze();
	public void Unfreeze() => tree.Unfreeze();
	public void BeginUpdate() => tree.BeginUpdate();
	public void EndUpdate() => tree.EndUpdate();
	public IEnumerable Roots { set => tree.Roots = value; }
	public void LoadBookmarks(XmlNodeList items) => tree.LoadBookmarks(items);
	public void ClearObjects() => tree.ClearObjects();
	public void SetObjects(IEnumerable items) => tree.SetObjects(items);
	public void RemoveObjects(IList items) => tree.RemoveObjects(items);
	public void RefreshObject(XmlNode item) => tree.RefreshObject(item);
	public void RefreshObjects(IList items) => tree.RefreshObjects(items);
	public void RebuildAll(bool preserveState) => tree.RebuildAll(preserveState);
	public void FireBookmarkChanged() => tree.FireBookmarkChanged();
	public void ShowBookmarkProperties(BookmarkElement item) => tree.ShowBookmarkProperties(item);
	public void ActivateEditor() => tree.FindForm()?.Activate();
	public BookmarkElement SearchBookmark(BookmarkMatcher matcher) => tree.SearchBookmark(matcher);
	public List<BookmarkElement> SearchBookmarks(BookmarkMatcher matcher) => tree.SearchBookmarks(matcher);
	public bool HasMarker => tree.HasMarker;
	public void MarkItems(List<BookmarkElement> items, Color color) => tree.MarkItems(items, color);
	public void UnmarkItems(List<BookmarkElement> items) => tree.UnmarkItems(items);
	public void ClearMarks(bool refresh) => tree.ClearMarks(refresh);
	public void SelectMarkedItems(Color color) => tree.SelectMarkedItems(color);
}
