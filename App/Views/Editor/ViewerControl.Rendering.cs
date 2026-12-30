using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MuPDF;
using MuPDF.Extensions;
using D = System.Drawing;
using Page = MuPDF.Page;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace PDFPatcher.Views.Editor;

internal sealed partial class ViewerControl
{
	// 后台只处理一页，显示层仅持有可见页的冻结副本。命令在 UI 线程借用单页缓存。
	readonly object _native = new();
	readonly Dictionary<int, FrameworkElement> _frames = [];
	RenderResultCache _cache;
	int _commandPage, _generation;
	Task<BitmapSource> _worker;
	Cookie _cookie;
	bool _queued;
	// 150% DPI 下 A4 的 400% 约为 3206 万像素。限制单页与同屏总量。
	const int MaxPixels = 34_000_000;
	const int MaxVisiblePixels = 40_000_000;

	public bool GrayScale { get; set { if (field != value) { field = value; Invalidate(); } } }
	public bool InvertColor { get; set { if (field != value) { field = value; Invalidate(); } } }
	public bool HideAnnotations { get; set { if (field != value) { field = value; Invalidate(); } } }
	public bool ShowTextBorders { get; set { if (field != value) { field = value; Invalidate(); } } }
	public D.Color TintColor { get; set { if (field != value) { field = value; Invalidate(); } } } = D.Color.Transparent;

	ImageRendererOptions Options() => new() {
		Dpi = (float)(96 * _dpi), ColorSpace = GrayScale ? MuPDF.ColorSpace.Gray : MuPDF.ColorSpace.Rgb,
		InvertColor = InvertColor, HideAnnotations = HideAnnotations, TintColor = TintColor
	};

	static D.Bitmap Render(Page page, D.Rectangle r, ImageRendererOptions options, Cookie cookie) {
		if (r.Width <= 0 || r.Height <= 0 || r.Width > 16384 || r.Height > 16384 || (long)r.Width * r.Height > MaxPixels)
			throw new InvalidOperationException("页面像素尺寸超出阅读器限制，请调整缩放比例。");
		return page.RenderBitmapPage(r.Width, r.Height, options, cookie)
			?? throw new InvalidOperationException("未能生成页面图像。");
	}

	void ClearCommandCache() {
		_ocrLines = null;
		if (_commandPage == 0) return;
		lock (_native) _cache.Clear();
		_commandPage = 0;
	}

	Page CommandPage(int page) {
		if (_commandPage != page) ClearCommandCache();
		_commandPage = page;
		return _cache.LoadPage(page);
	}

	public D.Bitmap GetPageImage(int page) {
		VerifyAccess();
		if (!Valid(page)) throw new ArgumentOutOfRangeException(nameof(page));
		lock (_native) {
			var p = CommandPage(page);
			if (_cache.GetBitmap(page) is D.Bitmap image) return image;
			using var cookie = new Cookie();
			var bitmap = Render(p, PageRect(page), Options(), cookie);
			_cache.SetBitmap(page, bitmap);
			return bitmap;
		}
	}

	public void Invalidate() {
		ClearFrames();
		ClearCommandCache();
		QueueRefresh();
	}

	void ClearFrames() {
		_generation++;
		_cookie?.Cancel();
		foreach (var frame in _frames.Values) Surface.Children.Remove(frame);
		_frames.Clear();
	}

	void Drain() {
		ClearFrames();
		// 工作任务不等待 Dispatcher。关闭或替换文件前必须等到原生页面释放。
		try { _worker?.Wait(); }
		catch (AggregateException) { /* 已过期的渲染错误由 StartFrame 观察。 */ }
	}

	void QueueRefresh() {
		if (_queued) return;
		_queued = true;
		Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
			_queued = false;
			RefreshPages();
		}));
	}

	void RefreshPages() {
		if (!_arranged || !IsVisible || _page == 0 || ViewWidth <= 0 || ViewHeight <= 0) return;
		var view = new D.Rectangle(LeftPixel, TopPixel, ViewWidth, ViewHeight);
		int first = _layout.GetPageNumberFromOffset(IsReversalLayout ? view.Right - 1 : view.Left, view.Top);
		SetPage(first);
		foreach (int n in _frames.Keys.ToArray()) {
			if (view.IntersectsWith(PageRect(n))) continue;
			Surface.Children.Remove(_frames[n]);
			_frames.Remove(n);
		}
		if (_worker != null) return;
		long pixels = 0;
		for (int n = first; n <= TotalPageCount; n++) {
			var r = PageRect(n);
			if (HorizontalFlow ? (IsReversalLayout ? r.Right <= view.Left : r.Left >= view.Right) : r.Top >= view.Bottom) break;
			if (!view.IntersectsWith(r)) continue;
			pixels += (long)r.Width * r.Height;
			if (pixels > MaxVisiblePixels && n > first) {
				Status.Text = "可见页像素总量超出限制，请调整缩放比例。";
				break;
			}
			if (_frames.ContainsKey(n)) continue;
			StartFrame(n, r);
			break;
		}
	}

	async void StartFrame(int n, D.Rectangle r) {
		int generation = _generation;
		var doc = Document;
		var options = Options();
		var borders = ShowTextBorders;
		using var cookie = _cookie = new Cookie();
		FrameworkElement frame;
		try {
			_worker = Task.Run(() => {
				lock (_native) {
					using var page = doc.LoadPage(n - 1);
					using var bitmap = Render(page, r, options, cookie);
					using var rgb = options.ColorSpace == MuPDF.ColorSpace.Gray ? new D.Bitmap(bitmap) : null;
					if (borders) DrawBorders(page, rgb ?? bitmap);
					return ToBitmapSource(rgb ?? bitmap);
				}
			});
			var source = await _worker;
			frame = new Image { Source = source, Stretch = Stretch.Fill };
		}
		catch (Exception ex) {
			frame = new TextBlock { Text = $"第 {n} 页：{ex.Message}", Background = Brushes.White, Foreground = Brushes.DarkRed, TextWrapping = TextWrapping.Wrap };
		}
		finally {
			_worker = null;
			_cookie = null;
			QueueRefresh();
		}
		if (generation != _generation || !IsVisible || !r.IntersectsWith(new D.Rectangle(LeftPixel, TopPixel, ViewWidth, ViewHeight))) return;
		frame.Width = Dip(r.Width);
		frame.Height = Dip(r.Height);
		Canvas.SetLeft(frame, Dip(r.Left));
		Canvas.SetTop(frame, Dip(r.Top));
		_frames.Add(n, frame);
		Surface.Children.Add(frame);
	}

	static void DrawBorders(Page page, D.Bitmap bitmap) {
		using var g = D.Graphics.FromImage(bitmap);
		using var outline = new D.Pen(D.Color.DimGray) { DashStyle = D.Drawing2D.DashStyle.Dash };
		using var span = new D.Pen(D.Color.LightGray) { DashStyle = D.Drawing2D.DashStyle.Dash };
		float x = bitmap.Width / page.Bound.Width, y = bitmap.Height / page.Bound.Height;
		g.ScaleTransform(x, y);
		foreach (var block in page.TextPage) {
			g.DrawRectangle(outline, block.Bound.ToRectangle());
			if (block.Type == BlockType.Image) continue;
			foreach (var line in block) g.DrawRectangle(span, line.Bound.ToRectangle());
		}
	}

	static BitmapSource ToBitmapSource(D.Bitmap bitmap) {
		var handle = bitmap.GetHbitmap();
		try {
			var source = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
			source.Freeze();
			return source;
		}
		finally { DeleteObject(handle); }
	}

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject", ExactSpelling = true)]
	static extern bool DeleteObject(IntPtr handle);
}
