using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using MuPDF.Extensions;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Services.Ocr;

namespace PDFPatcher.Views.Editor;

public sealed partial class EditorPage
{
	// 一份文档只保留最后一页的行框。版本随文档、替换、显示参数、布局及 DPI 变化。
	readonly record struct RecognitionKey(MuPDF.Document Document, int Version, int Page, Size Size,
		ContentDirection Direction, int Language, string Model, bool Gray, bool Inverted, bool HideAnnotations, Color Tint);
	RecognitionKey _key;
	List<TextLine> _lines;
	int _rapidLanguage;
	internal bool IsRecognizing { get; private set; }
	internal event Action RecognitionFinished;
	static bool HasRapid => Environment.Is64BitOperatingSystem && File.Exists(Path.Combine(RapidOcrSession.Root, "manifest.json"));

	void CreateOcrMenu() {
		var v = _ViewerBox;
		v.OcrLanguage = Constants.Ocr.NoLanguage;
		void Choice(MenuItem parent, string label, int language, bool rapid, bool enabled) {
			var item = new MenuItem { Header = label, IsEnabled = enabled };
			parent.Items.Add(item);
			item.Click += (_, _) => {
				CancelOcr();
				_lines = null;
				v.RapidEnabled = rapid;
				_rapidLanguage = rapid ? language : 0;
				v.OcrLanguage = rapid ? 0 : language;
				if (language == 0) _controller.Model.InsertBookmarkWithOcrOnly = false;
			};
			OcrMenu.SubmenuOpened += (_, _) => item.IsChecked = v.RapidEnabled == rapid
				&& (rapid ? _rapidLanguage : v.OcrLanguage) == language;
		}
		Choice(OcrMenu, "关闭文字识别", 0, false, true);
		Choice(OcrMenu, "RapidOCR · 简体中文及混排", 2052, true, HasRapid);
		Choice(OcrMenu, "RapidOCR · 英文", 1033, true, HasRapid);
		var modi = new MenuItem { Header = "MODI 语言", IsEnabled = Processor.ModiOcr.ModiInstalled };
		OcrMenu.Items.Add(modi);
		for (int i = 0; i < Constants.Ocr.LangIDs.Length; i++) {
			int id = Constants.Ocr.LangIDs[i];
			Choice(modi, Constants.Ocr.LangNames[i], id, false, OcrEngineCatalog.HasModi(id));
		}
		var punctuation = new MenuItem { Header = "MODI 识别标点", Tag = "_OcrDetectPunctuation" };
		var only = new MenuItem { Header = "插入书签时仅使用识别文字", Tag = "_InsertWithOcrOnly" };
		var page = new MenuItem { Header = "识别当前页并复制", Tag = Commands.EditorOcrPage };
		foreach (var item in new[] { punctuation, only, page }) OcrMenu.Items.Add(item);
		punctuation.Click += ToolClick;
		only.Click += ToolClick;
		page.Click += (_, _) => {
			var n = v.CurrentPageNumber;
			if (n < 1) return;
			v.PinPoint = v.GetVirtualImageOffset(n);
			ExecuteCommand(Commands.EditorOcrPage);
		};
		OcrMenu.SubmenuOpened += (_, _) => {
			punctuation.IsEnabled = v.CanOcr;
			punctuation.IsChecked = v.OcrOptions.DetectContentPunctuations;
			only.IsEnabled = v.CanOcr || v.RapidEnabled;
			only.IsChecked = _controller.Model.InsertBookmarkWithOcrOnly;
			page.IsEnabled = only.IsEnabled && v.Document != null;
		};
	}

	void CancelRecognitionClick(object sender, System.Windows.RoutedEventArgs e) => CancelOcr();
	internal void CancelOcr() {
		if (IsRecognizing) AppContext.Abort = true;
	}
	RecognitionKey KeyFor(int page) {
		var v = _ViewerBox;
		return new(v.Document, v.ContentVersion, page, v.PageImageSize(page), v.ContentDirection,
			_rapidLanguage, "RapidOCR/1/PP-OCRv6-small", v.GrayScale, v.InvertColor, v.HideAnnotations, v.TintColor);
	}

	bool TryRecognize(string command) {
		var v = _ViewerBox;
		if (!v.RapidEnabled || command is not (Commands.EditorOcrPage or Commands.EditorInsertBookmark or "_CopySelection" or "_CopyLine")) return false;
		bool insert = command == Commands.EditorInsertBookmark;
		if (insert && ((IEditView)this).InsertWithoutText) return false;
		if (v.Document == null || !IsVisible || AppContext.MainForm.IsTaskBusy) return true;
		var pin = v.PinPoint;
		bool selection = command == "_CopySelection" || insert && v.SelectionRegion.Contains(pin);
		if (selection) pin = Point.Round(v.SelectionRegion.Location);
		if (selection && v.SelectionRegion.IsEmpty) return true;
		var p = v.TransposeVirtualImageToPagePosition(pin.X, pin.Y);
		if (!p.IsInPage) return true;
		if (command != Commands.EditorOcrPage && !_controller.Model.InsertBookmarkWithOcrOnly) {
			var native = selection ? v.FindTextLines(v.GetSelectionPageRegion()) : v.FindTextLines(p).Lines;
			if (native.HasContent()) {
				if (command != "_CopyLine") return false;
				((IEditView)this).CopyText(string.Join(Environment.NewLine, native.Select(line => line.GetText())));
				return true;
			}
		}
		if (!HasRapid) throw new FileNotFoundException("未找到 RapidOCR 离线组件。");
		var key = KeyFor(p.Page);
		OcrProtocol.CheckSize(key.Size.Width, key.Size.Height);
		Recognize(command, key, p, selection);
		return true;
	}

	async void Recognize(string command, RecognitionKey key, PagePosition p, bool selection) {
		var v = _ViewerBox;
		var pin = v.PinPoint;
		var area = v.SelectionRegion;
		var focused = _BookmarkBox.Focused;
		IsRecognizing = true;
		AppContext.Abort = false;
		try {
			if (_lines == null || _key != key) {
				_lines = null;
				CancelRecognition.Visibility = System.Windows.Visibility.Visible;
				// 缓存位图归阅读器；后台线程只使用自己的副本。
				using var bitmap = (Bitmap)v.GetPageImage(p.Page).Clone();
				var lines = await Task.Run(() => {
					using var buffer = new MemoryStream();
					bitmap.Save(buffer, ImageFormat.Png);
					if (buffer.Length > OcrProtocol.PngMax) throw new InvalidDataException("识别图片超过 64 MiB。");
					OcrBatch.CheckCancellation();
					// 单次请求结束即回收子进程。重复取词命中行框缓存时不再启动引擎。
					using var session = new RapidOcrSession();
					return session.Recognize(buffer.ToArray(), bitmap.Width, bitmap.Height, key.Language);
				});
				if (AppContext.Abort || !IsVisible || IsDisposed || v.Document != key.Document
					|| v.ContentVersion != key.Version || KeyFor(p.Page) != key) return;
				_key = key;
				_lines = lines;
			}
			if (v.PinPoint != pin || v.SelectionRegion != area || focused != _BookmarkBox.Focused || !IsEnabled) return;
			var offset = v.GetVirtualImageOffset(p.Page);
			area.Offset(-offset.X, -offset.Y);
			var matched = command == Commands.EditorOcrPage ? _lines : _lines.FindAll(line => selection
				? area.IntersectsWith((RectangleF)line.Region) : line.Region.Contains(p.ImageX, p.ImageY));
			if (matched.Count == 0) {
				Common.Dialogs.ShowInfo("当前位置没有可识别的文字。");
				return;
			}
			var text = v.CleanUpOcrResult(matched);
			if (command != Commands.EditorInsertBookmark) {
				((IEditView)this).CopyText(string.Join(Environment.NewLine, text));
				return;
			}
			var bounds = matched.Select(line => (RectangleF)line.Region).Aggregate(RectangleF.Union);
			bounds.Offset(offset);
			v.SelectionRegion = bounds;
			v.PinPoint = Point.Round(bounds.Location);
			var position = v.TransposeVirtualImageToPagePosition(p.Page, v.PinPoint.X, v.PinPoint.Y);
			((IEditView)this).ShowInsertBookmark(v.TransposeVirtualImageToClient(bounds.Left, bounds.Top),
				new EditModel.Region(position, string.Join(" ", text), EditModel.TextSource.OcrText));
		}
		catch (OperationCanceledException) { }
		catch (Exception ex) {
			if (!AppContext.Abort && IsVisible && key.Version == v.ContentVersion) Common.Dialogs.ShowError("离线识别失败", ex);
		}
		finally {
			IsRecognizing = false;
			AppContext.Abort = false;
			CancelRecognition.Visibility = System.Windows.Visibility.Collapsed;
			RecognitionFinished?.Invoke();
		}
	}
}
