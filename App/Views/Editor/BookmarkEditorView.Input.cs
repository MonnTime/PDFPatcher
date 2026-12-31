using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Views.Editor;

internal sealed partial class BookmarkEditorView
{
	Row _editing;
	bool _editPage;
	Point? _dragStart;
	BookmarkElement _pendingSingle;

	static T Find<T>(DependencyObject parent, string name = null) where T : FrameworkElement {
		if (parent == null) return null;
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
			var child = VisualTreeHelper.GetChild(parent, i);
			if (child is T match && (name == null || match.Name == name)) return match;
			if (Find<T>(child, name) is T nested) return nested;
		}
		return null;
	}

	TreeViewItem Bring(BookmarkElement item) {
		if (item == null || !IsVisible || _batch != 0) return null;
		var path = new Stack<BookmarkElement>();
		for (var p = item; p != null; p = p.ParentBookmark) path.Push(p);
		ItemsControl host = Tree;
		while (path.Count > 0) {
			if (!_rows.TryGetValue(path.Pop(), out var row)) return null;
			host.UpdateLayout();
			int index = host.Items.IndexOf(row);
			if (index < 0) return null;
			if (host.ItemContainerGenerator.ContainerFromIndex(index) == null) {
				Find<VirtualizingStackPanel>(host)?.BringIndexIntoViewPublic(index);
				host.UpdateLayout();
			}
			if (host.ItemContainerGenerator.ContainerFromIndex(index) is not TreeViewItem container) return null;
			host = container;
		}
		host.BringIntoView(new Rect(0, 0, 1, 26));
		return (TreeViewItem)host;
	}

	public void BeginEdit(BookmarkElement item) => StartEdit(item, false);
	void StartEdit(BookmarkElement item, bool page) {
		if (item == null || !_rows.TryGetValue(item, out var row) || !FinishEditing()) return;
		SelectObject(item);
		_editPage = page;
		_editing = row;
		row.Draft = page ? row.Page : row.Title;
		row.Notify();
		if (!page && AppContext.Reader.LocateBookmarkOnEdit) Run(Commands.EditorViewerScrollToBookmark, false);
		var container = Bring(item);
		container?.UpdateLayout();
		var text = Find<TextBox>(container, "Input");
		if (text == null || text.DataContext != row) { CancelCellEdit(); return; }
		text.Focus();
		text.SelectAll();
	}
	public void CancelCellEdit() {
		var row = _editing;
		_editing = null;
		row?.Notify();
	}
	internal bool FinishEditing() {
		var row = _editing;
		if (row == null) return true;
		var text = row.Draft;
		var item = row.Item;
		int number = 0;
		if (_editPage && (!int.TryParse(text, out number) || number < 1)) return false;
		CancelCellEdit();
		if (string.IsNullOrEmpty(text) || text == (_editPage ? row.Page : row.Title)) return true;
		IUndoAction undo = _editPage ? new ChangePageNumberProcessor(number, true, false).Process(item)
			: UndoAttributeAction.GetUndoAction(item, Constants.BookmarkAttributes.Title, text);
		if (undo != null) {
			_controller.Model.Undo.AddUndo(_editPage ? "更改目标页码" : "编辑书签文本", undo);
			row.Notify();
			FireBookmarkChanged();
		}
		return true;
	}
	void EditLostFocus(object sender, KeyboardFocusChangedEventArgs e) {
		if (_editing != null && ((TextBox)sender).DataContext == _editing && !FinishEditing()) CancelCellEdit();
	}
	void EditKeyDown(object sender, KeyEventArgs e) {
		if (_editing == null) return;
		if (!_editPage && InlineTextEdit.HandleEnter(e)) return;
		if (e.Key == Key.Escape) CancelCellEdit();
		else if (e.Key == Key.Enter || e.Key == Key.Tab) {
			var item = _editing.Item;
			bool next = !_editPage && item.Title != Constants.Bookmark && item.Title != _editing.Draft
				&& !string.IsNullOrEmpty(_editing.Draft) && AppContext.Reader.ContinuousBookmarkEdit
				&& Keyboard.Modifiers != ModifierKeys.Control;
			e.Handled = true;
			if (!FinishEditing()) { ((TextBox)sender).SelectAll(); return; }
			if (next) {
				Expand(item);
				if (GetBookmark(_visible.IndexOf(item) + 1) is BookmarkElement following) {
					BeginEdit(following);
					return;
				}
			}
		}
		else return;
		e.Handled = true;
		Tree.Focus();
	}

	void ToolClick(object sender, RoutedEventArgs e) {
		if (e.OriginalSource is Button { Tag: string command }) Run(command);
	}
	internal void Run(string command, bool finish = true) {
		if (_controller == null || _controller.IsBusy || finish && !FinishEditing()) return;
		switch (command) {
			case "_Undo": _controller.Undo(1); break;
			case "_InsertBookmark": _controller.InsertBookmark(); break;
			case "_EditTitle": BeginEdit(Focused); break;
			case "_EditPage": StartEdit(Focused, true); break;
			case "_MergeBookmark": _controller.MergeBookmark(GetSelectedElements(true)); break;
			default:
				try { _controller.ExecuteCommand(command); }
				catch (Exception ex) { Common.Dialogs.ShowError("书签操作失败", ex); }
				break;
		}
	}
	ContextMenu BuildMenu() {
		var menu = new ContextMenu();
		void Add(ItemsControl parent, string label, string command) {
			var entry = new MenuItem { Header = label, Tag = command };
			entry.Click += (_, _) => Run(command);
			parent.Items.Add(entry);
		}
		MenuItem Group(string label) {
			var group = new MenuItem { Header = label };
			menu.Items.Add(group);
			return group;
		}
		Add(menu, "插入书签", "_InsertBookmark");
		Add(menu, "编辑标题", "_EditTitle");
		Add(menu, "编辑动作", "_BookmarkAction");
		Add(menu, "粗体", Commands.EditorBookmarkBold);
		Add(menu, "斜体", Commands.EditorBookmarkItalic);
		Add(menu, "复制", Commands.Copy);
		Add(menu, "粘贴", Commands.Paste);
		Add(menu, "删除", Commands.EditorBookmarkDelete);
		Add(menu, "合并书签", "_MergeBookmark");
		Add(menu, "查找和替换", "_SearchReplace");
		var pages = Group("目标页码");
		Add(pages, "编辑页码", "_EditPage");
		Add(pages, "增加一页", Commands.EditorBookmarkPageNumberIncrement);
		Add(pages, "减少一页", Commands.EditorBookmarkPageNumberDecrement);
		Add(pages, "批量调整…", Commands.EditorBookmarkPageNumberShift);
		Add(pages, "连带后续书签调整…", Commands.EditorBookmarkPageNumberShiftTakeFollowing);
		var zoom = Group("目标视图");
		foreach (var name in Constants.DestinationAttributes.ViewType.Names) Add(zoom, name, name);
		Add(zoom, "设为当前位置", Commands.EditorBookmarkSetCurrentCoordinates);
		Add(zoom, "调整坐标…", "_ChangeCoordinates");
		var choose = Group("选择");
		Add(choose, "全选", Commands.SelectAllItems);
		Add(choose, "取消选择", Commands.SelectNone);
		Add(choose, "反选", Commands.InvertSelection);
		Add(choose, "选择子书签", Commands.SelectChildren);
		foreach (var pattern in QuickSelectCommand.Patterns) Add(choose, pattern.Name, pattern.Name);
		var expand = Group("展开和折叠");
		Add(expand, "全部展开", Commands.ExpandAll);
		Add(expand, "全部折叠", Commands.CollapseAll);
		Add(expand, "展开所选", Commands.ExpandSelection);
		Add(expand, "折叠所选", Commands.CollapseSelection);
		Add(expand, "默认打开", "_SetOpenStatusTrue");
		Add(expand, "默认关闭", "_SetOpenStatusFalse");
		var marks = Group("标记");
		foreach (var (label, key) in new[] { ("红","Red"), ("黄","Yellow"), ("绿","Green"), ("蓝","Blue"), ("青","Cyan"), ("紫","Purple") }) {
			Add(marks, "标为" + label + "色", "_MarkBookmark" + key);
			Add(marks, "选择" + label + "色", "_Select" + key + "Marks");
		}
		Add(marks, "取消标记", "_UnmarkBookmark");
		Add(marks, "清除全部标记", "_ClearBookmarkMarks");
		return menu;
	}

	void TreeKeyDown(object sender, KeyEventArgs e) {
		if (e.OriginalSource is TextBox || _controller == null || _controller.IsBusy) return;
		var mod = Keyboard.Modifiers;
		string command = mod switch {
			ModifierKeys.Control => e.Key switch {
				Key.A => Commands.SelectAllItems, Key.C => Commands.Copy, Key.V => Commands.Paste,
				Key.B => Commands.EditorBookmarkBold, Key.I => Commands.EditorBookmarkItalic,
				Key.Z => "_Undo", Key.F => "_SearchReplace", Key.W => Commands.EditorBookmarkSetCurrentCoordinates,
				_ => null
			},
			ModifierKeys.Shift when e.Key == Key.Tab => Commands.EditorBookmarkLevelUp,
			ModifierKeys.Shift when e.Key == Key.Enter => Commands.EditorViewerScrollToBookmark,
			ModifierKeys.Shift when e.Key == Key.D8 => Commands.EditorBookmarkPageNumberShift,
			ModifierKeys.Shift when e.Key == Key.Left => Commands.CollapseSelection,
			ModifierKeys.Shift when e.Key == Key.Right => Commands.ExpandSelection,
			ModifierKeys.None => e.Key switch {
				Key.F2 => "_EditTitle", Key.P => "_EditPage", Key.Insert => "_InsertBookmark",
				Key.Tab => Commands.EditorBookmarkLevelDown, Key.Delete => Commands.EditorBookmarkDelete,
				Key.Add or Key.OemPlus => Commands.EditorBookmarkPageNumberIncrement,
				Key.Subtract or Key.OemMinus => Commands.EditorBookmarkPageNumberDecrement,
				Key.Multiply => Commands.EditorBookmarkPageNumberShift,
				Key.OemOpenBrackets => EditorCommands.PreviousPage,
				Key.OemCloseBrackets => EditorCommands.NextPage, _ => null
			},
			_ => null
		};
		if (command != null) Run(command);
		else if (e.Key == Key.Space && mod == ModifierKeys.None) {
			if (Focused != null && _controller.Model.PdfDocument != null) _controller.View.Viewer.CurrentPageNumber = Focused.Page;
		}
		else if (mod == ModifierKeys.Control && e.Key is Key.Up or Key.Down or Key.Left or Key.Right) {
			_controller.InsertBookmark(e.Key switch {
				Key.Up => InsertBookmarkPositionType.BeforeCurrent, Key.Down => InsertBookmarkPositionType.AfterCurrent,
				Key.Left => InsertBookmarkPositionType.AfterParent, _ => InsertBookmarkPositionType.AsChild
			});
		}
		else if (mod is ModifierKeys.None or ModifierKeys.Shift && e.Key is Key.Up or Key.Down or Key.Home or Key.End) {
			int index = e.Key switch {
				Key.Home => 0, Key.End => _visible.Count - 1,
				_ => _visible.IndexOf(Focused) + (e.Key == Key.Up ? -1 : 1)
			};
			if (GetBookmark(Math.Max(0, index)) is BookmarkElement target) {
				Pick(target, mod);
				Bring(target);
			}
		}
		else if (e.Key == Key.Left) Collapse(Focused);
		else if (e.Key == Key.Right) Expand(Focused);
		else return;
		e.Handled = true;
	}
	void Pick(BookmarkElement item, ModifierKeys mod) {
		if ((mod & ModifierKeys.Shift) != 0 && _anchor != null) {
			int a = _visible.IndexOf(_anchor), b = _visible.IndexOf(item);
			IEnumerable<BookmarkElement> range = _visible.GetRange(Math.Min(a, b), Math.Abs(a - b) + 1);
			Select((mod & ModifierKeys.Control) == 0 ? range : _selected.Concat(range), item, true);
		}
		else if ((mod & ModifierKeys.Control) != 0) {
			var next = new HashSet<BookmarkElement>(_selected);
			if (!next.Add(item)) next.Remove(item);
			Select(next, item);
		}
		else Select([item], item);
	}
	void RowDown(object sender, MouseButtonEventArgs e) {
		var grid = (Grid)sender;
		for (var p = e.OriginalSource as Visual; p != null && p != grid; p = VisualTreeHelper.GetParent(p) as Visual)
			if (p is TextBox or ToggleButton) return;
		var item = ((Row)grid.DataContext).Item;
		Tree.Focus();
		e.Handled = true;
		_pendingSingle = null;
		_dragStart = null;
		if (e.ChangedButton == MouseButton.Right) {
			if (!_selected.Contains(item)) Pick(item, ModifierKeys.None);
			return;
		}
		if (e.ChangedButton != MouseButton.Left) return;
		var mod = Keyboard.Modifiers;
		if (mod == ModifierKeys.None && _selected.Contains(item) && SelectionCount > 1) _pendingSingle = item;
		else Pick(item, mod);
		if (mod == ModifierKeys.None && e.ClickCount == 2) {
			var x = e.GetPosition(grid).X;
			if (x >= grid.ActualWidth - grid.ColumnDefinitions[2].ActualWidth) Run("_BookmarkAction");
			else StartEdit(item, x >= grid.ColumnDefinitions[0].ActualWidth);
			return;
		}
		_dragStart = e.GetPosition(Tree);
	}
	void RowUp(object sender, MouseButtonEventArgs e) {
		if (!_dragStart.HasValue || e.ChangedButton != MouseButton.Left) return;
		_dragStart = null;
		if (_pendingSingle != null) Pick(_pendingSingle, ModifierKeys.None);
		if (Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1) Run(Commands.EditorViewerScrollToBookmark);
	}
	void RowMove(object sender, MouseEventArgs e) {
		if (_dragStart == null || e.LeftButton != MouseButtonState.Pressed) return;
		var delta = e.GetPosition(Tree) - _dragStart.Value;
		if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
		_dragStart = null;
		var items = GetSelectedElements(false);
		if (items.Count > 0) DragDrop.DoDragDrop(Tree, new DragItems(this, items), DragDropEffects.Move | DragDropEffects.Copy);
	}
	sealed record DragItems(BookmarkEditorView Owner, List<BookmarkElement> Items);
	void RowDragOver(object sender, DragEventArgs e) {
		if (e.Data.GetDataPresent(DataFormats.FileDrop)) return;
		e.Handled = true;
		e.Effects = DragDropEffects.None;
		if (e.Data.GetData(typeof(DragItems)) is not DragItems drag || _controller == null || _controller.IsBusy) return;
		var target = ((Row)((Grid)sender).DataContext).Item;
		if (drag.Owner == this && IsInside(drag.Items, target)) return;
		e.Effects = drag.Owner != this || (e.KeyStates & DragDropKeyStates.ControlKey) != 0 ? DragDropEffects.Copy : DragDropEffects.Move;
	}
	void RowDrop(object sender, DragEventArgs e) {
		if (e.Data.GetDataPresent(DataFormats.FileDrop)) return;
		RowDragOver(sender, e);
		if (e.Effects == DragDropEffects.None) return;
		var grid = (Grid)sender;
		var point = e.GetPosition(grid);
		var drag = (DragItems)e.Data.GetData(typeof(DragItems));
		CopyOrMoveElement(drag.Items, ((Row)grid.DataContext).Item, point.X > grid.ActualWidth / 2,
			point.Y > grid.ActualHeight / 2, e.Effects == DragDropEffects.Copy, AffectsDescendants || (e.KeyStates & DragDropKeyStates.ShiftKey) != 0);
	}
	static bool IsInside(List<BookmarkElement> source, XmlElement target) {
		for (var p = target as BookmarkElement; p != null; p = p.ParentBookmark)
			if (source.Contains(p)) return true;
		return false;
	}
	internal void CopyOrMoveElement(List<BookmarkElement> source, XmlElement target, bool child, bool after, bool copy, bool deepCopy) {
		if (source.Count == 0 || _controller.IsBusy || !FinishEditing()) return;
		var doc = _controller.Model.Document;
		if (target != doc.BookmarkRoot && (target is not BookmarkElement b || !_rows.ContainsKey(b))) return;
		if (!child && target == doc.BookmarkRoot || IsInside(source, target)) return;
		if (!copy && source.Any(i => !_rows.ContainsKey(i))) return;
		var items = copy ? source.ConvertAll(i => (BookmarkElement)doc.ImportNode(i, deepCopy)) : source;
		var undo = new UndoActionGroup();
		var parent = child ? target : target.ParentNode;
		try {
			// 前插子项或在固定目标之后插入时，反向遍历以保持原顺序。
			var ordered = items.AsEnumerable();
			if (child != after) ordered = ordered.Reverse();
			foreach (var item in ordered) {
				if (!copy) undo.AddElement(item);
				if (child && after) parent.AppendChild(item);
				else if (child) parent.PrependChild(item);
				else if (after) parent.InsertAfter(item, target);
				else parent.InsertBefore(item, target);
				undo.RemoveElement(item);
			}
		}
		catch {
			undo.Undo();
			throw;
		}
		_controller.Model.Undo.AddUndo(copy ? "复制书签" : "移动书签", undo);
		Roots = doc.Bookmarks;
		SelectedObjects = items;
		FireBookmarkChanged();
	}
}
