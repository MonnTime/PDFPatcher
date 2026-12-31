using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using D = System.Drawing;

namespace PDFPatcher.Views.Editor;

internal sealed partial class BookmarkEditorView : UserControl, IBookmarkView
{
	// TreeViewItem 会被回收。选区、焦点、展开及编辑状态均跟随当前文档的 XML 节点。
	sealed class Row(BookmarkEditorView owner, BookmarkElement item) : INotifyPropertyChanged
	{
		public BookmarkElement Item => item;
		public List<Row> Children { get; set; } = [];
		public bool Expanded {
			get;
			set {
				if (field == value) return;
				field = value;
				Notify(nameof(Expanded));
				owner.UpdateVisible();
			}
		}
		public bool Selected => owner._selected.Contains(item);
		public bool Current => owner.Focused == item;
		public bool Editing => owner._editing == this;
		public bool EditingPage => Editing && owner._editPage;
		public string Draft { get; set; }
		public string Title => item.Title;
		public string Page => item.Page > 0 ? item.Page.ToString() : "";
		public string Action => item.Action;
		public string Zoom => item.DestinationView == Constants.DestinationAttributes.ViewType.XYZ
			? item.HasAttribute(Constants.Coordinates.ScaleFactor) && item.ScaleFactor > 0 ? item.ScaleFactor.ToString("0.##%") : ""
			: item.DestinationView;
		public Visibility ArrowVisibility => Children.Count == 0 ? Visibility.Hidden : Visibility.Visible;
		public FontWeight Weight => (item.TextStyle & D.FontStyle.Bold) != 0 ? FontWeights.Bold : FontWeights.Normal;
		public FontStyle Style => (item.TextStyle & D.FontStyle.Italic) != 0 ? FontStyles.Italic : FontStyles.Normal;
		public Brush Background => item.MarkerColor != 0
			? BrushFor(D.Color.FromArgb(80, D.Color.FromArgb(item.MarkerColor)), Brushes.Transparent)
			: owner._inView == item ? InViewBrush : Brushes.Transparent;
		static readonly Brush InViewBrush = new SolidColorBrush(Color.FromArgb(60, 255, 210, 0));
		public Brush Ink => BrushFor(item.ForeColor, null);
		static Brush BrushFor(D.Color color, Brush fallback) {
			if (color.A == 0) return fallback;
			var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
			brush.Freeze();
			return brush;
		}
		public event PropertyChangedEventHandler PropertyChanged;
		public void Notify(string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
	}

	readonly Dictionary<BookmarkElement, Row> _rows = [];
	readonly HashSet<BookmarkElement> _selected = [];
	readonly List<BookmarkElement> _visible = [];
	List<Row> _roots = [];
	BookmarkContainer _root;
	BookmarkElement _anchor, _lastFocus;
	Controller _controller;
	int _batch;
	bool _reload, _visibilityChanged;
	internal event Action BookmarkChanged;
	BookmarkElement _inView;
	internal void Follow(ViewerControl viewer) {
		var position = viewer.GetCurrentScrollPosition();
		BookmarkElement nearest = null;
		float distance = float.MaxValue;
		foreach (var item in _visible) {
			if (item.Page <= 0 || item.Page > position.Page) continue;
			if (item.Page != position.Page) {
				if (nearest == null || item.Page > nearest.Page) nearest = item;
				continue;
			}
			var target = viewer.ToDisplay(item);
			float delta = viewer.HorizontalFlow ? Math.Abs(target.PageX - position.PageX) : Math.Abs(target.PageY - position.PageY);
			if (delta >= distance) continue;
			distance = delta;
			nearest = item;
		}
		if (nearest == _inView) return;
		var old = _inView;
		_inView = nearest;
		NotifySelection(old);
		NotifySelection(nearest);
	}
	internal event Action SelectionChanged;
	internal bool AffectsDescendants => IncludeChildren.IsChecked == true;
	public BookmarkElement Focused { get; private set; }
	public BookmarkElement FirstSelected => _visible.FirstOrDefault(_selected.Contains);
	public int SelectedIndex => _visible.FindIndex(_selected.Contains);
	public int SelectionCount => _visible.Count(_selected.Contains);
	public int GetItemCount() => _visible.Count;
	public BookmarkElement GetBookmark(int index) => index >= 0 && index < _visible.Count ? _visible[index] : null;

	public BookmarkEditorView() {
		InitializeComponent();
		Tree.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) => {
			if (e.OriginalSource is ScrollViewer scroll && scroll.TemplatedParent == Tree)
				Header.Width = scroll.ViewportWidth;
		}));
		Tree.ContextMenu = BuildMenu();
	}

	internal void Attach(Controller controller) {
		if (_controller != null || controller.View.Bookmark != this) throw new InvalidOperationException("书签树与编辑器不匹配。");
		_controller = controller;
		LoadBookmarks(controller.Model.Document.Bookmarks);
	}

	public IEnumerable Roots { set => SetObjects(value); }
	public void LoadBookmarks(XmlNodeList items) {
		ClearObjects();
		SetObjects(items);
	}
	public void ClearObjects() {
		CancelCellEdit();
		_inView = null;
		_root = null;
		_rows.Clear();
		_visible.Clear();
		_selected.Clear();
		_anchor = _lastFocus = Focused = null;
		Tree.ItemsSource = _roots = [];
	}
	public void SetObjects(IEnumerable items) {
		var first = items?.OfType<BookmarkElement>().FirstOrDefault();
		_root = first?.Parent;
		Reload();
	}
	public void RemoveObjects(IList items) {
		// 删除命令接下来才从 XML 删除，并逐个刷新父节点。
		var removing = new HashSet<BookmarkElement>(items.OfType<BookmarkElement>());
		Select(_selected.Where(b => !removing.Contains(b)), null);
	}
	public void RefreshObject(XmlNode item) => Reload();
	public void RefreshObjects(IList items) => Reload();
	public void RebuildAll(bool preserveState) {
		if (!preserveState) {
			CancelCellEdit();
			_rows.Clear();
			_selected.Clear();
			_anchor = _lastFocus = Focused = null;
		}
		Reload();
	}
	public void Freeze() => _batch++;
	public void Unfreeze() {
		if (_batch == 0 || --_batch != 0) return;
		if (_reload) Reload();
		else if (_visibilityChanged) UpdateVisible();
	}
	public void BeginUpdate() => Freeze();
	public void EndUpdate() => Unfreeze();
	public void FireBookmarkChanged() => BookmarkChanged?.Invoke();
	public void ActivateEditor() => Window.GetWindow(this)?.Activate();
	public void ShowBookmarkProperties(BookmarkElement item) {
		if (item == null) return;
		var dialog = new Dialogs.ActionEditorDialog(item) { Owner = Window.GetWindow(this) };
		if (dialog.ShowDialog() == true && dialog.Changes.Count > 0) {
			_controller.Model.Undo.AddUndo("更改书签动作属性", dialog.Changes);
			RefreshObject(item);
			FireBookmarkChanged();
		}
	}

	// 仅当子节点顺序或成员发生变化时替换列表，避免样式刷新重置滚动位置。
	void Reload() {
		if (_batch > 0) { _reload = true; return; }
		_reload = false;
		var live = new HashSet<BookmarkElement>();
		List<Row> Read(BookmarkContainer parent, List<Row> previous) {
			List<Row> next = [];
			if (parent != null) foreach (XmlNode child in parent.ChildNodes) {
				if (child is not BookmarkElement element) continue;
				live.Add(element);
				if (!_rows.TryGetValue(element, out var row))
					_rows.Add(element, row = new Row(this, element) { Expanded = element.IsOpen });
				next.Add(row);
				row.Children = Read(element, row.Children);
				row.Notify();
			}
			return previous.SequenceEqual(next) ? previous : next;
		}
		Freeze();
		try {
			_roots = Read(_root, _roots);
			foreach (var item in _rows.Keys.Where(i => !live.Contains(i)).ToList()) _rows.Remove(item);
			_selected.IntersectWith(live);
			if (_editing != null && !live.Contains(_editing.Item)) CancelCellEdit();
			Tree.ItemsSource = _roots;
			_visibilityChanged = true;
		}
		finally { Unfreeze(); }
	}
	void UpdateVisible() {
		if (_batch > 0) { _visibilityChanged = true; return; }
		_visibilityChanged = false;
		_visible.Clear();
		void Visit(List<Row> rows) {
			foreach (var row in rows) {
				_visible.Add(row.Item);
				if (row.Expanded) Visit(row.Children);
			}
		}
		Visit(_roots);
		if (_anchor != null && !_visible.Contains(_anchor)) _anchor = null;
		if (_lastFocus != null && !_rows.ContainsKey(_lastFocus)) _lastFocus = null;
		var current = _lastFocus != null && _visible.Contains(_lastFocus) ? _lastFocus : FirstSelected;
		if (Focused != current) {
			var old = Focused;
			Focused = current;
			NotifySelection(old);
			NotifySelection(Focused);
			SelectionChanged?.Invoke();
		}
	}

	void NotifySelection(BookmarkElement item) {
		if (item != null && _rows.TryGetValue(item, out var row)) {
			row.Notify(nameof(Row.Selected));
			row.Notify(nameof(Row.Current));
			row.Notify(nameof(Row.Background));
		}
	}
	void Select(IEnumerable<BookmarkElement> items, BookmarkElement current, bool keepAnchor = false) {
		var next = new HashSet<BookmarkElement>(items.Where(_rows.ContainsKey));
		var changed = new HashSet<BookmarkElement>(_selected);
		changed.SymmetricExceptWith(next);
		var previous = Focused;
		_selected.Clear();
		_selected.UnionWith(next);
		_lastFocus = Focused = current != null && next.Contains(current) ? current : FirstSelected;
		if (!keepAnchor) _anchor = Focused;
		foreach (var item in changed) NotifySelection(item);
		NotifySelection(previous);
		NotifySelection(Focused);
		if (changed.Count > 0 || previous != Focused) SelectionChanged?.Invoke();
	}
	public IList SelectedObjects {
		get => GetSelectedElements(true);
		set {
			var items = value?.OfType<BookmarkElement>().ToList() ?? [];
			Freeze();
			try { foreach (var item in items) Reveal(item); }
			finally { Unfreeze(); }
			Select(items, items.FirstOrDefault());
			Bring(Focused);
		}
	}
	public List<BookmarkElement> GetSelectedElements(bool selectChildren) {
		List<BookmarkElement> result = [];
		foreach (var item in _visible) {
			if (!_selected.Contains(item)) continue;
			var parent = item.ParentBookmark;
			while (!selectChildren && parent != null && !_selected.Contains(parent)) parent = parent.ParentBookmark;
			if (selectChildren || parent == null) result.Add(item);
		}
		return result;
	}
	public void SelectObject(BookmarkElement item) => SelectedObjects = item == null ? null : new[] { item };
	public void SelectAll() => Select(_visible, Focused);
	public void DeselectAll() => Select([], null);
	public void InvertSelect() => Select(_visible.Where(b => !_selected.Contains(b)), null);
	void Reveal(BookmarkElement item) {
		for (var p = item.ParentBookmark; p != null; p = p.ParentBookmark) Expand(p);
	}
	void SetExpanded(XmlNode item, bool expanded) {
		if (item is BookmarkElement b && _rows.TryGetValue(b, out var row)) row.Expanded = expanded;
	}
	public void Expand(XmlNode item) => SetExpanded(item, true);
	public void Collapse(XmlNode item) => SetExpanded(item, false);
	public void ExpandAll() => ExpandRows(_roots, true);
	public void CollapseAll() => ExpandRows(_roots, false);
	public void ExpandSelection(bool expand) => ExpandRows(GetSelectedElements(false).Select(i => _rows[i]), expand);
	void ExpandRows(IEnumerable<Row> rows, bool expand) {
		Freeze();
		try {
			foreach (var row in rows) {
				row.Expanded = expand;
				if (row.Children.Count > 0) ExpandRows(row.Children, expand);
			}
		}
		finally { Unfreeze(); }
	}

	IEnumerable<BookmarkElement> All => _root?.SelectNodes(".//" + Constants.Bookmark).OfType<BookmarkElement>() ?? [];
	public BookmarkElement SearchBookmark(BookmarkMatcher matcher) {
		var start = FirstSelected;
		var item = All.SkipWhile(b => start != null && b != start).Skip(start == null ? 0 : 1).FirstOrDefault(matcher.Match);
		if (item != null) SelectObject(item);
		return item;
	}
	public List<BookmarkElement> SearchBookmarks(BookmarkMatcher matcher) {
		var items = All.Where(matcher.Match).ToList();
		if (items.Count > 0) SelectedObjects = items;
		return items;
	}
	public bool HasMarker => _rows.Keys.Any(i => i.MarkerColor != 0);
	public void MarkItems(List<BookmarkElement> items, D.Color color) {
		foreach (var item in items) {
			item.MarkerColor = color.ToArgb();
			_rows[item].Notify(nameof(Row.Background));
		}
	}
	public void UnmarkItems(List<BookmarkElement> items) => MarkItems(items, D.Color.Empty);
	public void ClearMarks(bool refresh) {
		if (refresh) UnmarkItems(_rows.Keys.Where(i => i.MarkerColor != 0).ToList());
	}
	public void SelectMarkedItems(D.Color color) => SelectedObjects = All.Where(i => i.MarkerColor == color.ToArgb()).ToList();
}
