using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Controls;
using MuPDF;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Processor;
using Point = System.Drawing.Point;

namespace PDFPatcher.Views.Editor;

internal sealed partial class ViewerControl : IBookmarkCoordinates
{
	// 阅读器以旋转、裁切后的页面左下角为原点。PDF XYZ 使用未旋转的用户空间。
	int _geometryPage;
	(Box Box, int Rotation) _geometry;
	(Box Box, int Rotation) Geometry(int number) {
		if (number == _geometryPage) return _geometry;
		lock (_native) {
			using var page = Document.LoadPage(number - 1);
			var box = page.CropBox.Intersect(page.MediaBox);
			_geometry = (box.IsEmpty ? page.MediaBox : box, (page.Rotation % 360 + 360) % 360);
			_geometryPage = number;
			return _geometry;
		}
	}
	public PointF ToPdf(int page, float x, float y) {
		var (box, rotation) = Geometry(page);
		var display = GetPageBound(page);
		float u = Math.Max(0, Math.Min(1, x / display.Width));
		float v = Math.Max(0, Math.Min(1, y / display.Height));
		(u, v) = rotation switch { 90 => (1 - v, u), 180 => (1 - u, 1 - v), 270 => (v, 1 - u), _ => (u, v) };
		return new PointF(box.X0 + box.Width * u, box.Y0 + box.Height * v);
	}
	public PagePosition ToDisplay(Model.BookmarkElement item) {
		var (box, rotation) = Geometry(item.Page);
		var display = GetPageBound(item.Page);
		float u = (item.Left - box.X0) / box.Width, v = (item.Top - box.Y0) / box.Height;
		bool left = float.TryParse(item.GetAttribute(Constants.Coordinates.Left), out _);
		bool top = float.TryParse(item.GetAttribute(Constants.Coordinates.Top), out _);
		(u, v) = rotation switch { 90 => (v, 1 - u), 180 => (1 - u, 1 - v), 270 => (1 - v, u), _ => (u, v) };
		if (rotation is 90 or 270) (left, top) = (top, left);
		return new PagePosition(item.Page, left ? display.Width * Math.Max(0, Math.Min(1, u)) : 0,
			top ? display.Height * Math.Max(0, Math.Min(1, v)) : 0, 0, 0, true);
	}

	Rectangle PageRect(int page) => Rectangle.Round(_layout.GetPageRect(page));
	public Point GetVirtualImageOffset(int page) => Valid(page) ? PageRect(page).Location : default;
	public Point PointToImage(Point point) => new(point.X + LeftPixel, point.Y + TopPixel);
	public Point TransposeVirtualImageToClient(float x, float y) => new((int)Math.Round(x) - LeftPixel, (int)Math.Round(y) - TopPixel);
	public PagePosition TransposeClientToPagePosition(int x, int y) => TransposeVirtualImageToPagePosition(x + LeftPixel, y + TopPixel);
	public PagePoint TransposeClientToPageImage(int x, int y) {
		var p = TransposeClientToPagePosition(x, y);
		return p.IsInPage ? new PagePoint(p.Page, p.ImageX, p.ImageY) : default;
	}

	public PagePosition TransposeVirtualImageToPagePosition(int x, int y) {
		if (!_arranged) return default;
		int page = _layout.GetPageNumberFromOffset(x + 0.5f, y + 0.5f);
		return TransposeVirtualImageToPagePosition(page, x, y);
	}

	public PagePosition TransposeVirtualImageToPagePosition(int page, int x, int y) {
		if (!_arranged || !Valid(page)) return default;
		var r = PageRect(page);
		var b = _bounds[page];
		return new PagePosition(page, b.X0 + (x - r.Left) / _scale, b.Y1 - (y - r.Top) / _scale,
			x - r.Left, y - r.Top, r.Contains(x, y));
	}

	Point PagePixel(int page, float x, float y) {
		var o = GetVirtualImageOffset(page);
		var b = _bounds[page];
		return new Point(o.X + (int)Math.Round((x - b.X0) * _scale), o.Y + (int)Math.Round((b.Y1 - y) * _scale));
	}

	internal Point TransposePageToVirtualImage(PagePosition p) => Valid(p.Page) ? PagePixel(p.Page, p.PageX, p.PageY) : default;
	public PagePosition GetCurrentScrollPosition() => TransposeClientToPagePosition(IsReversalLayout ? ViewWidth - 1 : 0, 0);
	public RectangleF MuRectangleToImageRegion(int page, Box box) {
		var o = GetVirtualImageOffset(page);
		return new RectangleF(o.X + box.X0 * _scale, o.Y + box.Y0 * _scale, box.Width * _scale, box.Height * _scale);
	}

	public Point PinPoint {
		get;
		set {
			field = value;
			Canvas.SetLeft(Pin, Dip(value.X) - Pin.Width / 2);
			Canvas.SetTop(Pin, Dip(value.Y) - Pin.Height / 2);
		}
	}
	public bool ShowPinPoint { set => Pin.Visibility = value ? System.Windows.Visibility.Visible : System.Windows.Visibility.Hidden; }
	public bool IsClientPointInSelection(Point point) => SelectionRegion.Contains(PointToImage(point));
	public RectangleF SelectionRegion {
		get;
		set {
			var r = Rectangle.Round(value);
			var p = TransposeVirtualImageToPagePosition(r.X, r.Y);
			if (p.IsInPage) r.Intersect(PageRect(p.Page));
			if (!p.IsInPage || r.Width <= 0 || r.Height <= 0) r = default;
			field = r;
			Canvas.SetLeft(Highlight, Dip(r.Left));
			Canvas.SetTop(Highlight, Dip(r.Top));
			Highlight.Width = Dip(r.Width);
			Highlight.Height = Dip(r.Height);
			SelectionChanged?.Invoke();
		}
	}

	public PageRegion GetSelectionPageRegion() {
		var r = Rectangle.Round(SelectionRegion);
		if (r.IsEmpty) return default;
		var p = TransposeVirtualImageToPagePosition(r.Left, r.Top);
		return new PageRegion(p, TransposeVirtualImageToPagePosition(p.Page, r.Right, r.Bottom));
	}

	public Selection GetSelection() {
		var s = GetSelectionPageRegion();
		if (s.Page == 0) return default;
		var o = GetVirtualImageOffset(s.Page);
		var r = SelectionRegion;
		r.Offset(-o.X, -o.Y);
		GetPageImage(s.Page);
		return new Selection(_cache, s.Page, s.Region, r);
	}

	public TextInfo FindTextLines(PagePosition position) {
		if (!Valid(position.Page)) return default;
		lock (_native) return ReaderText.At(CommandPage(position.Page), position);
	}

	public List<TextLine> FindTextLines(PageRegion region) {
		if (!Valid(region.Page)) return null;
		lock (_native) {
			var lines = ReaderText.In(CommandPage(region.Page), region);
			return lines?.Count > 0 ? lines : null;
		}
	}

	public OcrOptions OcrOptions { get; } = new() { CompressWhiteSpaces = true };
	public int OcrLanguage { get => OcrOptions.OcrLangID; set => OcrOptions.OcrLangID = value; }
	internal bool CanOcr => ModiOcr.ModiInstalled && OcrLanguage != Constants.Ocr.NoLanguage && ModiOcr.IsLanguageInstalled(OcrLanguage);
	List<Model.TextLine> _ocrLines;
	(int page, int language, bool orient, bool stretch, Model.WritingDirection direction) _ocrKey;
	public List<Model.TextLine> OcrPage(int page, bool cached) {
		if (!Valid(page) || !CanOcr) return [];
		var key = (page, OcrLanguage, OcrOptions.OrientPage, OcrOptions.StretchPage, OcrOptions.WritingDirection);
		if (cached && key == _ocrKey && _ocrLines != null) return _ocrLines;
		_ocrLines = null;
		try {
			var result = OcrProcessor.OcrBitmap(GetPageImage(page), OcrOptions);
			_ocrKey = key;
			return _ocrLines = result;
		}
		catch (Exception ex) {
			Common.Dialogs.ShowError("识别页面时出错。", ex);
			return [];
		}
	}
	public string[] CleanUpOcrResult(List<Model.TextLine> result) =>
		result.ConvertAll(t => OcrProcessor.CleanUpText(t.Text, OcrOptions)).ToArray();
}
