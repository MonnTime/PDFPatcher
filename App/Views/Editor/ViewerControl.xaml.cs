using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MuPDF;
using MuPDF.Extensions;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Functions.Editor.Parts;
using D = System.Drawing;
using Point = System.Windows.Point;
using FitMode = PDFPatcher.Constants.DestinationAttributes.ViewType;

namespace PDFPatcher.Views.Editor;

internal sealed partial class ViewerControl : UserControl, IEditorReader, IDisposable
{
	PageLayoutProvider _layout = PageLayoutProvider.Get(ContentDirection.TopToDown);
	Box[] _bounds = [default];
	float _maxWidth, _maxHeight, _scale = 1;
	double _dpi = 1;
	int _page;
	bool _disposed;
	bool _dragging;
	D.Point _start;
	int _selectionPage;

	internal event EventHandler DocumentLoaded;
	internal event Action<PagePosition> PageClicked;
	internal event Action<string> CommandRequested;
	internal event Action<int> PageChanged;
	internal event Action SelectionChanged;
	internal event Action ZoomChanged;

	public ViewerControl() {
		InitializeComponent();
		Pin.Visibility = Visibility.Hidden;
		Viewport.ScrollChanged += (_, e) => {
			if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0) ArrangePages();
			else RefreshPages();
		};
		IsVisibleChanged += (_, _) => {
			if (IsVisible) QueueRefresh();
			else {
				ClearFrames();
				ClearCommandCache();
			}
		};
		Viewport.PreviewMouseWheel += Wheel;
		Surface.MouseDown += BeginDrag;
		Surface.ContextMenu = new ContextMenu();
		Surface.ContextMenuOpening += OpenMenu;
		Surface.MouseMove += Drag;
		Surface.MouseLeftButtonUp += (_, _) => Surface.ReleaseMouseCapture();
		Surface.LostMouseCapture += (_, _) => _dragging = false;
	}

	void OpenMenu(object sender, ContextMenuEventArgs e) {
		var menu = Surface.ContextMenu;
		menu.Items.Clear();
		var position = TransposeVirtualImageToPagePosition(PinPoint.X, PinPoint.Y);
		if (!position.IsInPage) {
			e.Handled = true;
			return;
		}
		void Add(string title, string command, bool enabled = true) {
			var item = new MenuItem { Header = title, IsEnabled = enabled && CommandRequested != null };
			item.Click += (_, _) => CommandRequested?.Invoke(command);
			menu.Items.Add(item);
		}
		Add("在此插入书签", Commands.EditorInsertBookmark);
		Add("设置页码标签…", "_InsertPageLabel");
		for (int i = 1; i <= 7; i++) Add($"设为 {i} 级标题样式", "_AutoBookmarkLevel" + i);
		Add("复制选区", "_CopySelection", SelectionRegion.Contains(PinPoint));
		Add("保存页面图像", Commands.EditorSavePageImage);
		Add("识别本页文字并复制", Commands.EditorOcrPage, CanOcr || RapidEnabled);
		Add("复制此处文字", "_CopyLine", RapidEnabled);
		Add("页面属性", Commands.EditorPageProperties);
	}

	public Document Document {
		get;
		set {
			VerifyAccess();
			if (ReferenceEquals(field, value)) return;
			if (_disposed) throw new ObjectDisposedException(nameof(ViewerControl));
			Reset();
			field?.Dispose();
			field = value;
			if (value == null) return;
			try {
				_cache = new RenderResultCache(value);
				LoadBounds();
				ApplyOptions(AppContext.Reader);
			}
			catch {
				Reset();
				field = null;
				value.Dispose();
				throw;
			}
			DocumentLoaded?.Invoke(this, EventArgs.Empty);
		}
	}

	internal bool RapidEnabled { get; set; }
	internal int ContentVersion => _generation;
	internal D.Size PageImageSize(int page) => PageRect(page).Size;

	void LoadBounds() {
		_geometryPage = 0;
		var bounds = new Box[Document.PageCount + 1];
		_maxWidth = _maxHeight = 0;
		for (int i = 1; i < bounds.Length; i++) {
			var b = bounds[i] = Document.BoundPage(i - 1);
			if (!(b.Width > 0 && b.Height > 0 && b.Width < 1e7 && b.Height < 1e7))
				throw new InvalidOperationException($"第 {i} 页尺寸无效。");
			_maxWidth = Math.Max(b.Width, _maxWidth);
			_maxHeight = Math.Max(b.Height, _maxHeight);
		}
		_bounds = bounds;
		_page = Math.Min(TotalPageCount, Math.Max(1, _page));
	}

	void Reset() {
		Surface.ContextMenu.IsOpen = false;
		Surface.ReleaseMouseCapture();
		Drain();
		ClearCommandCache();
		_cache?.Dispose();
		_cache = null;
		_bounds = [default];
		_arranged = false;
		_page = 0;
		PageLabels = default;
		SelectionRegion = default;
		ShowPinPoint = false;
		PinPoint = default;
		Surface.Width = Surface.Height = 0;
		Status.Text = "";
	}

	public void Dispose() {
		if (_disposed) return;
		Document = null;
		_disposed = true;
	}

	public void StopRendering(Action dispose) {
		Dispose();
		dispose();
	}

	public void ReplaceFile(Action commit) {
		CloseFile();
		try { commit(); }
		finally { Reopen(); }
	}

	internal void CloseFile() {
		VerifyAccess();
		if (Document == null || Document.IsDisposed) return;
		Drain();
		ClearCommandCache();
		Document.CloseFile();
	}

	internal void Reopen() {
		if (Document != null && Document.IsDisposed) {
			_arranged = false;
			try {
				Document.Reopen();
				LoadBounds();
			}
			catch {
				Reset();
				throw;
			}
			SelectionRegion = default;
			ArrangePages();
		}
	}

	public PageLabelCollection PageLabels {
		get;
		set {
			field = value;
			if (_page > 0) UpdateStatus();
		}
	}
	public int TotalPageCount => _bounds.Length - 1;
	bool Valid(int page) => page > 0 && page <= TotalPageCount;
	public Box GetPageBound(int page) => _bounds[page];
	public bool HorizontalFlow => _layout.IsHorizontal;
	public bool IsReversalLayout => _layout.IsReverse;
	public bool FullPageScroll { get; set; }
	public MouseMode MouseMode {
		get;
		set {
			Surface.ReleaseMouseCapture();
			field = value;
			Surface.Cursor = value == MouseMode.Move ? Cursors.Hand : Cursors.Cross;
		}
	}
	public bool UseWaitCursor { set => Cursor = value ? Cursors.Wait : null; }
	public int CurrentPageNumber {
		get => _page;
		set {
			if (!Valid(value)) return;
			SetPage(value);
			GoToPage();
		}
	}

	void SetPage(int page) {
		if (_page == page) return;
		_page = page;
		UpdateStatus();
		PageChanged?.Invoke(page);
	}

	void UpdateStatus() {
		string label = PageLabels?.Format(_page);
		Status.Text = $"第 {_page} / {TotalPageCount} 页　{ZoomFactor:P0}" + (string.IsNullOrEmpty(label) ? "" : "　页码：" + label);
	}
	public float ZoomFactor => (float)(_scale * 72 / (96 * _dpi));
	public string LiteralZoom {
		get;
		set {
			if (value == field || !ValidZoom(value)) return;
			field = value;
			ArrangePages();
		}
	} = FitMode.FitH;

	static bool ValidZoom(string value) => value is FitMode.Fit or FitMode.FitH or FitMode.FitV
		|| int.TryParse(value?.TrimEnd('%'), out int percent) && percent is >= 1 and <= 400;

	public ContentDirection ContentDirection {
		get => _layout.ContentDirection;
		set {
			if (value == ContentDirection.Auto) {
				lock (_native) {
					var name = (Document?.Trailer.Get<PdfDictionary>(PdfNames.Root)?[new PdfName("PageLayout")] as PdfName)?.Name;
					value = name is "TwoColumnRight" or "TwoPageRight" ? ContentDirection.RightToLeft : ContentDirection.TopToDown;
				}
			}
			if (value == ContentDirection) return;
			if (_page == 0) _layout = PageLayoutProvider.Get(value);
			else ArrangePages(value);
		}
	}

	internal void ApplyOptions(ReaderOptions options) {
		FullPageScroll = options.FullPageScroll;
		ShowTextBorders = options.ShowTextBoder;
		HideAnnotations = options.HideAnnotation;
		GrayScale = options.GrayScale;
		ContentDirection = options.ContentDirection;
		LiteralZoom = ValidZoom(options.Zoom) ? options.Zoom : FitMode.FitH;
		ArrangePages();
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) {
		base.OnDpiChanged(oldDpi, newDpi);
		ArrangePages();
	}

	// 布局和 IEditorReader 使用设备像素，只有 WPF 控件、鼠标和滚动偏移使用 DIP。
	int Pixels(double dip) => (int)Math.Round(dip * _dpi);
	double Dip(double pixels) => pixels / _dpi;
	int LeftPixel => Pixels(Viewport.HorizontalOffset);
	int TopPixel => Pixels(Viewport.VerticalOffset);
	int ViewWidth => Pixels(Viewport.ViewportWidth);
	int ViewHeight => Pixels(Viewport.ViewportHeight);
	bool _arranged;
	void ArrangePages(ContentDirection? direction = null) {
		if (_page == 0) return;
		var old = _arranged ? GetSelectionPageRegion() : default;
		var anchor = _arranged ? GetCurrentScrollPosition() : default;
		var pin = _arranged ? TransposeVirtualImageToPagePosition(PinPoint.X, PinPoint.Y) : default;
		if (direction.HasValue) _layout = PageLayoutProvider.Get(direction.Value);
		Surface.ReleaseMouseCapture();
		ClearFrames();
		ClearCommandCache();
		_dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
		_layout.Margin = Pixels(12);
		float x = Math.Max(1, ViewWidth - 2 * _layout.Margin) / _maxWidth;
		float y = Math.Max(1, ViewHeight - 2 * _layout.Margin) / _maxHeight;
		_scale = LiteralZoom switch {
			FitMode.Fit => Math.Min(x, y),
			FitMode.FitH => x,
			FitMode.FitV => y,
			_ => (float)(int.Parse(LiteralZoom.TrimEnd('%')) * 0.01 * 96 * _dpi / 72)
		};
		_layout.PerformLayout(_bounds, _scale, new D.Size(ViewWidth, ViewHeight));
		_arranged = true;
		Surface.Width = Dip(Math.Ceiling(_layout.VirtualSize.Width));
		Surface.Height = Dip(Math.Ceiling(_layout.VirtualSize.Height));
		if (old.Page > 0) {
			var r = old.Region;
			var a = PagePixel(old.Page, r.Left, Math.Max(r.Y0, r.Y1));
			var b = PagePixel(old.Page, r.Right, Math.Min(r.Y0, r.Y1));
			SelectionRegion = D.Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y);
		}
		if (pin.IsInPage) PinPoint = TransposePageToVirtualImage(pin);
		UpdateStatus();
		if (anchor.Page == _page && !direction.HasValue && anchor.IsInPage) {
			ScrollToPosition(anchor);
			QueueRefresh();
		}
		else GoToPage();
		ZoomChanged?.Invoke();
	}

	void Scroll(double x, double y) {
		Viewport.ScrollToHorizontalOffset(Dip(Math.Max(0, x)));
		Viewport.ScrollToVerticalOffset(Dip(Math.Max(0, y)));
	}

	void GoToPage() {
		var r = _layout.GetPageRect(_page);
		Scroll(IsReversalLayout ? r.Right + _layout.Margin - ViewWidth : r.Left - _layout.Margin, r.Top - _layout.Margin);
		QueueRefresh();
	}

	public void ScrollToPosition(PagePosition position) {
		if (!Valid(position.Page)) return;
		var p = TransposePageToVirtualImage(position);
		var r = _layout.GetPageRect(position.Page);
		SetPage(position.Page);
		Scroll(position.PageX == 0 ? (IsReversalLayout ? r.Right + _layout.Margin - ViewWidth : r.Left - _layout.Margin)
			: p.X - (IsReversalLayout ? ViewWidth - 1 : 0), position.PageY == 0 ? r.Top - _layout.Margin : p.Y);
	}

	public void ExecuteCommand(string command) {
		switch (command) {
			case EditorCommands.FirstPage: CurrentPageNumber = 1; break;
			case EditorCommands.PreviousPage: CurrentPageNumber--; break;
			case EditorCommands.NextPage: CurrentPageNumber++; break;
			case EditorCommands.LastPage: CurrentPageNumber = TotalPageCount; break;
			case EditorCommands.ScrollVertical: ContentDirection = ContentDirection.TopToDown; break;
			case EditorCommands.ScrollHorizontal: ContentDirection = ContentDirection.RightToLeft; break;
			case EditorCommands.ScrollHorizontalLeftToRight: ContentDirection = ContentDirection.LeftToRight; break;
			case EditorCommands.TrueColorSpace: GrayScale = false; break;
			case EditorCommands.GrayColorSpace: GrayScale = true; break;
			case EditorCommands.InvertColor: InvertColor = !InvertColor; break;
			case "_Refresh": Invalidate(); break;
		}
	}

	protected override void OnPreviewKeyDown(KeyEventArgs e) {
		base.OnPreviewKeyDown(e);
		if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && !SelectionRegion.IsEmpty && CommandRequested != null) {
			CommandRequested("_CopySelection");
			e.Handled = true;
			return;
		}
		if (_page == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
		switch (e.Key) {
			case Key.Home: CurrentPageNumber = 1; break;
			case Key.End: CurrentPageNumber = TotalPageCount; break;
			case Key.OemOpenBrackets: CurrentPageNumber--; break;
			case Key.OemCloseBrackets: CurrentPageNumber++; break;
			case Key.Space:
			case Key.PageDown:
			case Key.PageUp:
				int step = e.Key == Key.PageUp ? -1 : 1;
				if (FullPageScroll) CurrentPageNumber += step;
				else Advance(step * _layout.PageDelta);
				break;
			default: return;
		}
		e.Handled = true;
	}

	void Advance(int delta) => Scroll(LeftPixel + (HorizontalFlow ? delta : 0), TopPixel + (HorizontalFlow ? 0 : delta));
	void Wheel(object sender, MouseWheelEventArgs e) {
		if (_page == 0) return;
		if (Keyboard.Modifiers == ModifierKeys.Control)
			LiteralZoom = Math.Max(10, Math.Min(400, Math.Round(ZoomFactor * 100) + Math.Sign(e.Delta) * 10)) + "%";
		else Advance(IsReversalLayout ? e.Delta : -e.Delta);
		e.Handled = true;
	}

	void BeginDrag(object sender, MouseButtonEventArgs e) {
		Focus();
		var p = e.GetPosition(Surface);
		_start = new D.Point(Pixels(p.X), Pixels(p.Y));
		var pos = TransposeVirtualImageToPagePosition(_start.X, _start.Y);
		PinPoint = _start;
		if (e.ChangedButton == MouseButton.Right && !SelectionRegion.Contains(_start)) SelectionRegion = default;
		if (pos.IsInPage) PageClicked?.Invoke(pos);
		if (e.ChangedButton != MouseButton.Left) return;
		if (MouseMode == MouseMode.Selection) {
			SelectionRegion = default;
			if (!pos.IsInPage) return;
			_selectionPage = pos.Page;
		}
		_dragging = Surface.CaptureMouse();
		e.Handled = true;
	}

	void Drag(object sender, MouseEventArgs e) {
		if (!_dragging || e.LeftButton != MouseButtonState.Pressed) return;
		if (MouseMode == MouseMode.Move) {
			var p = e.GetPosition(Viewport);
			Scroll(_start.X - Pixels(p.X), _start.Y - Pixels(p.Y));
			return;
		}
		var end = e.GetPosition(Surface);
		int x = Pixels(end.X), y = Pixels(end.Y);
		var area = D.Rectangle.FromLTRB(Math.Min(_start.X, x), Math.Min(_start.Y, y), Math.Max(_start.X, x), Math.Max(_start.Y, y));
		SelectionRegion = D.Rectangle.Intersect(area, PageRect(_selectionPage));
	}
}
