using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Processor.ContentParser;
using PDFPatcher.Services;
using PDFPatcher.Views.Inspector;
using Boxes = PDFPatcher.Constants.Content.PageSettings;

namespace PDFPatcher.Views.Editor;

internal partial class PagePropertyWindow : EditorToolWindow
{
	readonly Controller _controller;
	public int PageNumber { get; }
	string _commands;

	internal PagePropertyWindow(Controller controller, int number) {
		InitializeComponent();
		_controller = controller;
		PageNumber = number;
		Title += $" — 第 {number} 页";
		using var page = controller.Model.PdfDocument.LoadPage(number - 1);
		var boxes = new[] {
			new { Name = Boxes.CropBox, Rect = page.CropBox }, new { Name = Boxes.MediaBox, Rect = page.MediaBox },
			new { Name = Boxes.TrimBox, Rect = page.TrimBox }, new { Name = Boxes.ArtBox, Rect = page.ArtBox },
			new { Name = Boxes.BleedBox, Rect = page.BleedBox }
		}.Where(b => b.Rect.IsValid && !b.Rect.IsEmpty).ToArray();
		_Rotation.Text = $"旋转：{page.Rotation}°";
		_PageDimensionBox.ItemsSource = boxes;
		_PageDimensionBox.SelectionChanged += (_, _) => {
			if (_PageDimensionBox.SelectedIndex < 0) return;
			var r = boxes[_PageDimensionBox.SelectedIndex].Rect;
			_Dimensions.Text = $"上：{r.Bottom}　　下：{r.Top}\n左：{r.Left}　　右：{r.Right}\n宽：{r.Width}　　高：{r.Height}";
		};
		_PageDimensionBox.SelectedIndex = 0;
		var fonts = new HashSet<(string Name, float Size)>();
		foreach (var block in page.TextPage) {
			foreach (var line in block) {
				var c = line.FirstCharacter;
				fonts.Add((PdfDocumentFont.RemoveSubsetPrefix(c.Font.Name), c.Size));
			}
		}
		_TextStyleBox.ItemsSource = fonts.OrderByDescending(f => f.Size).Select(f => new { f.Name, f.Size }).ToArray();
		_MainTab.SelectionChanged += LoadTab;
	}

	void LoadTab(object sender, SelectionChangedEventArgs e) {
		if (e.OriginalSource != _MainTab || !CanEdit) return;
		try {
			var pdf = _controller.Model.PdfDocument;
			if (_MainTab.SelectedItem == _OpPage && _commands == null) {
				using var parser = new ContentProcessor(pdf);
				var result = PdfContentTextBuilder.Build(parser.Process(PageNumber - 1), formatted: true,
					commentProvider: s => s.Operation.Kind switch {
						RenderCommandKind.ShowText or RenderCommandKind.MoveToNextLineAndShowText or RenderCommandKind.NextLineShowText
							or RenderCommandKind.ShowTextWithSpacing => s.Text?.Replace("\n", "\\n"),
						RenderCommandKind.SetFont => s.GraphicsState.CurrentFontName,
						_ => null
					});
				_OpBox.Content = new StreamViewer.ColoredLines(result);
				_commands = result.Text;
			}
			else if (_MainTab.SelectedItem == _ImagesPage && _ImagesBox.ItemsSource == null) {
				var extractor = new MuImageExtractor(new ImageExtracterOptions { ExtractAnnotationImages = true });
				extractor.ExtractPageImages(pdf, PageNumber);
				_ImagesBox.ItemsSource = extractor.Images;
			}
		}
		catch (Exception ex) { Error("读取页面属性失败", ex); }
	}
	void DismissClick(object sender, RoutedEventArgs e) => Dismiss();
	void Copy(object sender, RoutedEventArgs e) {
		try { if (_commands != null) Clipboard.SetText(_commands); }
		catch (Exception ex) { Error("复制指令失败", ex); }
	}
	void Error(string message, Exception ex) {
		KeepOnDeactivate = true;
		try { Common.Dialogs.ShowError(message, ex); }
		finally { KeepOnDeactivate = false; }
	}
	void Extract(object sender, RoutedEventArgs e) {
		if (!CanEdit || ((Button)sender).DataContext is not MuImageExtractor.ImageInfo item) return;
		KeepOnDeactivate = true;
		try {
			var pdf = _controller.Model.PdfDocument;
			using var image = pdf.LoadImage(item.PdfRef);
			var ext = image.SuggestImageFileExtension();
			var dialog = new Microsoft.Win32.SaveFileDialog {
				FileName = PageNumber + ext, Filter = Constants.FileExtensions.ImageFilter, DefaultExt = ext,
				Title = "选择保存文件的位置", OverwritePrompt = false
			};
			if (dialog.ShowDialog(this) != true || !CanEdit) return;
			using var save = DocumentSave.Confirm(null, pdf.FilePath, dialog.FileName, false);
			save?.SaveVerified(path => image.Save(path), path => {
				using var check = System.Drawing.Image.FromFile(path);
				if (check.Width != item.Width || check.Height != item.Height) throw new InvalidDataException("图像尺寸不一致。");
			});
		}
		catch (Exception ex) { Error("提取图像失败", ex); }
		finally { KeepOnDeactivate = false; }
	}
}
