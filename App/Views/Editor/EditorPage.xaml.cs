using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Processor;
using D = System.Drawing;

namespace PDFPatcher.Views.Editor;

public sealed partial class EditorPage : UserControl, IEditView, IDisposable
{
	readonly Controller _controller;
	GridLength _bookmarkWidth = new(2, GridUnitType.Star);
	public event EventHandler<DocumentChangedEventArgs> DocumentChanged;
	public event EventHandler Deselected;
	public bool IsDisposed { get; private set; }
	public bool IsBusy => _controller.IsBusy || IsRecognizing;
	public bool IsDirty => _controller.Model.Undo.IsDirty;
	internal bool IsSaving => _controller.IsSaving;
	internal string PdfPath => _controller.Model.PdfDocument?.FilePath;
	public string DocumentPath {
		get => _controller.Model.DocumentPath;
		set {
			_controller.Model.DocumentPath = value;
			_BookmarkBox.IsEnabled = SaveButton.IsEnabled = !string.IsNullOrEmpty(value);
			DocumentChanged?.Invoke(this, new DocumentChangedEventArgs(value));
		}
	}

	public EditorPage() {
		InitializeComponent();
		_controller = new Controller(this);
		_BookmarkBox.Attach(_controller);
		_BookmarkBox.IsEnabled = false;
		_BookmarkBox.BookmarkChanged += Follow;
		_BookmarkBox.SelectionChanged += UpdateState;
		_ViewerBox.CommandRequested += command => ExecuteCommand(command);
		_ViewerBox.DocumentLoaded += (_, _) => {
			_controller.ExecuteCommand(EditorCommands.ApplyOptions);
			PageTotal.Text = "/ " + _ViewerBox.TotalPageCount;
			_CurrentPageBox.Text = "1";
			Zoom.Text = _ViewerBox.LiteralZoom;
		};
		_ViewerBox.PageChanged += page => {
			_CurrentPageBox.Text = page.ToString();
			CancelOcr();
		};
		_ViewerBox.Viewport.ScrollChanged += (_, _) => Follow();
		_ViewerBox.ZoomChanged += () => {
			Zoom.Text = _ViewerBox.LiteralZoom;
			CancelOcr();
		};
		_ViewerBox.PageClicked += ShowPosition;
		_ViewerBox.MouseMove += (_, e) => {
			var p = e.GetPosition(_ViewerBox.Surface);
			var dpi = VisualTreeHelper.GetDpi(_ViewerBox);
			ShowPosition(_ViewerBox.TransposeVirtualImageToPagePosition((int)(p.X * dpi.DpiScaleX), (int)(p.Y * dpi.DpiScaleY)));
		};
		Zoom.ItemsSource = ReaderOptions.ZoomModes;
		CreateMenus();
	}

	void ShowPosition(PagePosition p) {
		if (!p.IsInPage || IsBusy) { Position.Text = ""; return; }
		try {
			var text = _ViewerBox.FindTextLines(p);
			var font = text.Spans.HasContent() ? $"　字体：{string.Join(";", text.GetFontNames())} {text.Spans[0].Size}" : "";
			Position.Text = $"第 {p.Page} 页　位置：{p.PageX:0.##} × {p.PageY:0.##}{font}　{text}";
		}
		catch (Exception ex) { Position.Text = "无法读取此处文字：" + ex.Message; }
	}
	void Follow() {
		if (!IsDisposed && _ViewerBox.Document is { IsDisposed: false } && _ViewerBox.TotalPageCount > 0)
			_BookmarkBox.Follow(_ViewerBox);
	}
	void UpdateState() {
		State.Text = (IsDirty ? "未保存　" : "") + (_BookmarkBox.SelectionCount > 0 ? $"选中 {_BookmarkBox.SelectionCount} 项" : "");
	}
	internal void OpenDocument(string path) => _controller.LoadDocument(path, false);
	public bool FinishEditing() => _BookmarkBox.FinishEditing();
	public void SaveForClose() => ExecuteCommand(new FilePath(DocumentPath).HasExtension(Constants.FileExtensions.Pdf)
		? Commands.EditorSavePdf : Commands.SaveAsInfoFile);
	public void CloseDocument() {
		CloseTools();
		_ViewerBox.CloseFile();
	}
	public void Reopen() => _ViewerBox.Reopen();
	internal void CloseWhenIdle(Action done) {
		CloseTools();
		_controller.DetachLoader();
		_ViewerBox.StopRendering(() => {
			_controller.Model.PdfDocument = null;
			done();
		});
	}
	public void Dispose() {
		if (IsDisposed) return;
		IsDisposed = true;
		CloseTools();
		_ViewerBox.Dispose();
		_controller.Model.PdfDocument = null;
		_controller.Destroy();
	}
	internal void OnDeselected() {
		CancelOcr();
		CloseTools();
		Deselected?.Invoke(this, EventArgs.Empty);
	}
	void CloseTools() {
		_searchForm?.Close();
		_insertForm?.Close();
		_pageForm?.Close();
		_labelForm?.Close();
		if (_autoBookmarkForm != null) _autoOptions = (_autoBookmarkForm.MergeTitles, _autoBookmarkForm.KeepBookmarks);
		_autoBookmarkForm?.Close();
	}

	IBookmarkView IEditView.Bookmark => _BookmarkBox;
	IEditorReader IEditView.Viewer => _ViewerBox;
	bool IEditView.AffectsDescendantBookmarks => _BookmarkBox.AffectsDescendants || Keyboard.Modifiers == ModifierKeys.Shift;
	bool IEditView.InsertBeforeCurrent => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
	bool IEditView.CanUndo { set { _UndoButton.IsEnabled = value; UpdateState(); } }
	void IEditView.ResetUndoMenu() => _UndoButton.IsEnabled = false;
	bool IEditView.EditingEnabled {
		set {
			if (!value) CloseTools();
			IsEnabled = value;
		}
	}
	bool IEditView.ReaderEnabled {
		set {
			ReaderTools.IsEnabled = _ViewerBox.IsEnabled = value;
			if (value) _ViewerBox.PageLabels = _controller.Model.PageLabels;
		}
	}
	bool IEditView.BookmarksVisible {
		get => _BookmarkBox.Visibility == Visibility.Visible;
		set {
			if (value == (_BookmarkBox.Visibility == Visibility.Visible)) return;
			if (!value) _bookmarkWidth = BookmarkColumn.Width;
			BookmarkColumn.Width = value ? _bookmarkWidth : new GridLength(0);
			_BookmarkBox.Visibility = Splitter.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
		}
	}
	void IEditView.ApplyBookmarkFont(string name, float size) {
		if (!string.IsNullOrWhiteSpace(name)) _BookmarkBox.Tree.FontFamily = new FontFamily(name);
		else _BookmarkBox.Tree.ClearValue(Control.FontFamilyProperty);
		_BookmarkBox.Tree.FontSize = size == 0 ? SystemFonts.MessageFontSize : Math.Max(7, Math.Min(72, size)) * 96d / 72;
	}

	public void ExecuteCommand(string command, params string[] parameters) {
		if (IsDisposed || IsBusy && command != EditorCommands.ApplyOptions || !FinishEditing()) return;
		if (string.IsNullOrEmpty(DocumentPath) && command is not (Commands.Open or Commands.OpenFile or EditorCommands.ApplyOptions
			or EditorCommands.Options or EditorCommands.ShowBookmarks or EditorCommands.FullScreen)) return;
		try {
			if (command is "_InsertBookmark" or Commands.ImportBookmark or Commands.Paste or "_SearchReplace")
				((IEditView)this).BookmarksVisible = true;
			if (TryRecognize(command)) return;
			switch (command) {
				case EditorCommands.ApplyOptions:
					_ViewerBox.ApplyOptions(AppContext.Reader);
					_controller.ExecuteCommand(command);
					break;
				case "_AutoBookmark" when _ViewerBox.Document == null: break;
				case "_Undo": case "_InsertBookmark": case "_MergeBookmark": _BookmarkBox.Run(command); break;
				case "_AutoBookmark": _controller.ShowAutoBookmarkForm(); break;
				case "_InsertWithOcrOnly": _controller.Model.InsertBookmarkWithOcrOnly = !_controller.Model.InsertBookmarkWithOcrOnly; break;
				case Commands.DocumentProperties when _ViewerBox.Document == null: break;
				case string name when name.StartsWith("_AutoBookmarkLevel", StringComparison.Ordinal):
					var p = _ViewerBox.PinPoint;
					_controller.ConfigAutoBookmarkTextStyles(name.Substring("_AutoBookmarkLevel".Length).ToInt32(),
						_ViewerBox.FindTextLines(_ViewerBox.TransposeVirtualImageToPagePosition(p.X, p.Y)));
					break;
				default: _controller.ExecuteCommand(command, parameters); break;
			}
			UpdateState();
			Follow();
		}
		catch (Exception ex) { Common.Dialogs.ShowError("编辑操作失败", ex); }
	}

	void ToolClick(object sender, RoutedEventArgs e) {
		if (e.OriginalSource is FrameworkElement { Tag: string command }) ExecuteCommand(command);
	}
	void FileDrag(object sender, DragEventArgs e) {
		if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
		if (IsBusy || AppContext.Shell.IsTaskBusy) {
			e.Handled = true;
			e.Effects = DragDropEffects.None;
			return;
		}
		var files = paths.Where(path => System.IO.File.Exists(path) &&
			Constants.FileExtensions.PdfAndAllBookmarkExtension.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)).ToArray();
		e.Handled = true;
		e.Effects = files.Length > 0 ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
		if (e.RoutedEvent == DragDrop.PreviewDropEvent && e.Effects == DragDropEffects.Copy)
			foreach (var path in files) ((IEditView)this).OpenInShell(path);
	}
	void EditorKey(object sender, KeyEventArgs e) {
		if (e.OriginalSource is TextBox) return;
		if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) && e.SystemKey == Key.W) {
			ExecuteCommand(Commands.EditorBookmarkSetCurrentCoordinates);
			if (_BookmarkBox.GetBookmark(_BookmarkBox.SelectedIndex + 1) is { } next) _BookmarkBox.SelectObject(next);
			e.Handled = true;
			return;
		}
		if (Keyboard.Modifiers != ModifierKeys.Control) return;
		var command = e.Key switch {
			Key.S => Commands.Action, Key.Q => Commands.SaveBookmark,
			Key.R => Commands.ImportBookmark, Key.Z => "_Undo", Key.F => "_SearchReplace",
			Key.B => Commands.EditorBookmarkBold, Key.I => Commands.EditorBookmarkItalic,
			Key.W => Commands.EditorBookmarkSetCurrentCoordinates, _ => null
		};
		if (command == null) return;
		e.Handled = true;
		ExecuteCommand(command);
	}
	void PageWheel(object sender, MouseWheelEventArgs e) {
		_ViewerBox.CurrentPageNumber -= Math.Sign(e.Delta);
		e.Handled = true;
	}
	void PageKey(object sender, KeyEventArgs e) {
		int.TryParse(_CurrentPageBox.Text, out int page);
		switch (e.Key) {
			case Key.Enter: break;
			case Key.Up: case Key.Subtract: case Key.OemMinus: page--; break;
			case Key.Down: case Key.Add: page++; break;
			case Key.Home: page = 1; break;
			case Key.End: page = _ViewerBox.TotalPageCount; break;
			default: return;
		}
		_ViewerBox.CurrentPageNumber = page;
		_CurrentPageBox.Text = _ViewerBox.CurrentPageNumber.ToString();
		_CurrentPageBox.SelectAll();
		e.Handled = true;
	}
	void ZoomKey(object sender, KeyEventArgs e) {
		if (e.Key != Key.Enter) return;
		_ViewerBox.LiteralZoom = Zoom.Text.Trim();
		Zoom.Text = _ViewerBox.LiteralZoom;
		e.Handled = true;
	}
	void ZoomSelected(object sender, SelectionChangedEventArgs e) {
		if (Zoom.SelectedItem is string value && _ViewerBox != null) _ViewerBox.LiteralZoom = value;
	}
	void RecentOpened(object sender, RoutedEventArgs e) {
		var menu = (MenuItem)sender;
		menu.Items.Clear();
		foreach (var path in AppContext.Recent.SourcePdfFiles.Concat(AppContext.Recent.InfoDocuments)) {
			var item = new MenuItem { Header = FileHelper.GetEllipticPath(path, 50), ToolTip = path, IsEnabled = System.IO.File.Exists(path) };
			item.Click += (_, _) => ExecuteCommand(Commands.OpenFile, path);
			menu.Items.Add(item);
		}
		if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "暂无记录", IsEnabled = false });
	}
	void UndoOpened(object sender, RoutedEventArgs e) {
		_UndoButton.Items.Clear();
		foreach (var name in _controller.Model.Undo.GetActionNames(int.MaxValue).Take(16)) {
			int count = _UndoButton.Items.Count + 1;
			var item = new MenuItem { Header = name };
			item.Click += (_, _) => { if (FinishEditing()) _controller.Undo(count); };
			_UndoButton.Items.Add(item);
		}
	}
	void CreateMenus() {
		MenuItem Add(MenuItem menu, string label, string command) {
			var item = new MenuItem { Header = label, Tag = command };
			item.Click += ToolClick;
			menu.Items.Add(item);
			return item;
		}
		Add(BookmarkMenu, "显示书签栏", "_ShowBookmarks");
		Add(BookmarkMenu, "插入书签", "_InsertBookmark");
		Add(BookmarkMenu, "合并书签", "_MergeBookmark");
		Add(BookmarkMenu, "编辑动作…", "_BookmarkAction");
		Add(BookmarkMenu, "清除横纵坐标", "_ClearPositionXY");
		Add(BookmarkMenu, "清除横坐标", "_ClearPositionX");
		Add(BookmarkMenu, "清除纵坐标", "_ClearPositionY");
		Add(BookmarkMenu, "打开页首", "_SetGotoTop");
		Add(BookmarkMenu, "强制内部链接", "_ForceInternalLink");
		Add(BookmarkMenu, "折叠子书签", Commands.CollapseChildren);
		Add(BookmarkMenu, "保持目标视图不变", Constants.Coordinates.Unchanged);
		var color = new MenuItem { Header = "文字颜色…" };
		color.Click += (_, _) => {
			if (Dialogs.NativeDialogs.SelectColor(Window.GetWindow(this), D.Color.Black) is D.Color color && IsVisible && !IsBusy)
				_controller.ProcessBookmarks(new SetTextColorProcessor(color));
		};
		BookmarkMenu.Items.Add(color);
		var casing = new MenuItem { Header = "转换大小写" };
		BookmarkMenu.Items.Add(casing);
		foreach (SetCaseProcessor.LetterCase mode in Enum.GetValues(typeof(SetCaseProcessor.LetterCase))) {
			var entry = new MenuItem { Header = SetCaseProcessor.CaseNames[(int)mode] };
			entry.Click += (_, _) => _controller.ProcessBookmarks(new SetCaseProcessor(mode));
			casing.Items.Add(entry);
		}
		Add(ReaderMenu, "从上到下", "_ScrollVertical");
		Add(ReaderMenu, "从右到左", "_ScrollHorizontal");
		Add(ReaderMenu, "从左到右", "_ScrollHorizontalLeftToRight");
		Add(ReaderMenu, "彩色", "_TrueColorSpace");
		Add(ReaderMenu, "灰度", "_GrayColorSpace");
		Add(ReaderMenu, "反色", "_InvertColor");
		Add(ReaderMenu, "深色背景", "_DarkMode");
		Add(ReaderMenu, "绿色背景", "_GreenMode");
		Add(ReaderMenu, "移动模式", "_MoveMode");
		Add(ReaderMenu, "选区模式", "_SelectionMode");
		Add(ReaderMenu, "整页滚动", "_FullPageScroll");
		Add(ReaderMenu, "显示文字边界", "_ShowTextBorders");
		Add(ReaderMenu, "显示批注", "_ShowAnnotations");
		Add(ReaderMenu, "自动生成书签…", "_AutoBookmark");
		Add(ReaderMenu, "全屏", "_FullScreen");
		Add(ReaderMenu, "阅读器设置…", "_Option");
		ReaderMenu.SubmenuOpened += (_, _) => {
			var v = _ViewerBox;
			foreach (MenuItem item in ReaderMenu.Items) item.IsChecked = item.Tag switch {
				"_ScrollVertical" => !v.HorizontalFlow, "_ScrollHorizontal" => v.IsReversalLayout,
				"_ScrollHorizontalLeftToRight" => v.HorizontalFlow && !v.IsReversalLayout,
				"_TrueColorSpace" => !v.GrayScale, "_GrayColorSpace" => v.GrayScale, "_InvertColor" => v.InvertColor,
				"_DarkMode" => v.TintColor == D.Color.DarkGray, "_GreenMode" => v.TintColor == D.Color.FromArgb(204,255,204),
				"_MoveMode" => v.MouseMode == MouseMode.Move, "_SelectionMode" => v.MouseMode == MouseMode.Selection,
				"_FullPageScroll" => v.FullPageScroll, "_ShowTextBorders" => v.ShowTextBorders, "_ShowAnnotations" => !v.HideAnnotations,
				_ => false
			};
		};
		CreateOcrMenu();
	}
}
