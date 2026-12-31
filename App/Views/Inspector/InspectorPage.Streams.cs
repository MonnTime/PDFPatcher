using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using CLR;
using MuPDF;
using MuPDF.Extensions;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor.ContentParser;
using PDFPatcher.Services;

namespace PDFPatcher.Views.Inspector;
using Dialogs = PDFPatcher.Common.Dialogs;
using Image = System.Windows.Controls.Image;
using ResourceStack = Processor.ContentParser.ResourceStack;

public partial class InspectorPage
{
	void ExportStream(object sender, RoutedEventArgs e) {
		if (e.OriginalSource is not MenuItem { Tag: string mode } || Current is not DocumentObject item || IsBusy) return;
		try {
			bool hex = mode.EndsWith("Hex");
			string path = ChooseTarget("请选择文件流的保存位置", hex ? "数据流.txt" : "数据流.bin",
				hex ? "十六进制文本 (*.txt)|*.txt" : "二进制数据 (*.bin;*.dat)|*.bin;*.dat|所有文件 (*.*)|*.*");
			if (path != null) SaveStream(item, path, mode.StartsWith("Decoded"), hex);
		}
		catch (Exception ex) { Dialogs.ShowError("导出流数据时出错", ex); }
	}

	void SaveStream(DocumentObject item, string path, bool decode, bool hex) {
		if (item.OwnerDocument != _pdf || item.Value?.UnderlyingObject is not PdfStream stream) return;
		using var save = DocumentSave.Confirm(this, DocumentPath, path, false);
		if (save == null) return;
		byte[] data;
		if (decode && item.Type == PdfObjectType.Image) {
			using var image = _pdf.Document.LoadImage((PdfReference)item.Value);
			using var buffer = image.GetCompressedBuffer();
			using var contents = buffer.Open();
			data = contents.ReadAll();
		}
		else data = decode ? stream.GetBytes() : stream.GetRawBytes();
		if (data == null) throw new InvalidDataException("无法读取流。");
		save.SaveVerified(file => {
			if (hex) data.DumpHexBinBytes(file);
			else File.WriteAllBytes(file, data);
		}, file => {
			using var input = File.OpenRead(file);
			int next() {
				int ch;
				do ch = input.ReadByte(); while (ch is 13 or 10 or 32);
				return ch;
			}
			const string digits = "0123456789ABCDEF";
			foreach (byte b in data) {
				if (hex ? next() != digits[b >> 4] || next() != digits[b & 15] : input.ReadByte() != b)
					throw new InvalidDataException("导出流数据复读不一致。");
			}
			if ((hex ? next() : input.ReadByte()) != -1) throw new InvalidDataException("导出长度不一致。");
		});
		_Message.Text = "已导出流数据：" + path;
	}

	void ViewStream(DocumentObject item) {
		if (item.Value?.UnderlyingObject is not PdfStream stream) return;
		if (item.Type == PdfObjectType.Image || item.Name == "Thumb") {
			using var image = _pdf.Document.LoadImage((PdfReference)item.Value);
			using var pixmap = image.GetPixmap();
			using var bitmap = pixmap.ToBitmap();
			using var bytes = new MemoryStream();
			bitmap.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
			bytes.Position = 0;
			var source = BitmapFrame.Create(bytes, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			var preview = new Image { Source = source };
			var view = new ScrollViewer { Content = preview };
			void Zoom(double factor) {
				bool fit = factor == 0;
				view.HorizontalScrollBarVisibility = view.VerticalScrollBarVisibility = fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
				preview.Width = fit ? Double.NaN : Math.Max(1, Math.Min(source.PixelWidth * 32,
					factor == 1 ? source.PixelWidth : preview.ActualWidth * factor));
			}
			var buttons = new WrapPanel();
			void Button(string title, Action click) {
				var button = new Button { Content = title };
				button.Click += (_, _) => click();
				buttons.Children.Add(button);
			}
			Button("适合窗口", () => Zoom(0));
			Button("原始大小", () => Zoom(1));
			Button("放大", () => Zoom(1.25));
			Button("缩小", () => Zoom(0.8));
			Button("保存图片…", () => {
				try {
					var path = ChooseTarget("保存图片文件", "导出图片.png", Constants.FileExtensions.ImageFilter, Window.GetWindow(buttons));
					if (path == null) return;
					using var save = DocumentSave.Confirm(this, DocumentPath, path, false);
					save?.SaveImage(bitmap);
				}
				catch (Exception ex) { Dialogs.ShowError("保存图片失败", ex); }
			});
			DockPanel.SetDock(buttons, Dock.Top);
			Zoom(0);
			new Window {
				Title = $"图片 · {bitmap.Width} × {bitmap.Height}", Owner = Window.GetWindow(this),
				Width = 760, Height = 540, WindowStartupLocation = WindowStartupLocation.CenterOwner,
				Content = new DockPanel { Margin = new Thickness(8), Children = { buttons, view } }
			}.ShowDialog();
			return;
		}
		var page = item.GetPageObject();
		Func<TextWithColorSpans> format = null;
		if (item.Type == PdfObjectType.Form || page != null && (item.Name == "Contents" || item.Parent?.Name == "Contents")) {
			format = () => {
				var resources = new ResourceStack(page?.TryGetPdfObject<PdfDictionary>()?.Get<PdfDictionary>(PdfNames.Resources));
				if (item.Type == PdfObjectType.Form) resources.Push(stream.Get<PdfDictionary>(PdfNames.Resources));
				using var parser = new ContentProcessor(_pdf.Document);
				return PdfContentTextBuilder.Build(parser.Process(stream.GetBytes(), resources), formatted: true,
					commentProvider: s => s.Operation.Kind switch {
						RenderCommandKind.ShowText or RenderCommandKind.MoveToNextLineAndShowText or RenderCommandKind.NextLineShowText
							or RenderCommandKind.ShowTextWithSpacing => s.Text?.Replace("\n", "\\n"),
						RenderCommandKind.SetFont => s.GraphicsState.CurrentFontName,
						_ => null
					});
			};
		}
		new StreamViewer(stream.GetBytes(), format) { Owner = Window.GetWindow(this) }.ShowDialog();
	}
}
