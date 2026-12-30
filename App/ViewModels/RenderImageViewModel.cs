using System;
using System.Windows.Threading;
using MuPDF;
using PDFPatcher.Services;

namespace PDFPatcher.ViewModels;

internal sealed class RenderImageViewModel
{
	readonly OperationRunner _Runner;
	public ImageRendererOptions Options { get; }
	public bool Merge { get; set; }
	public bool AutoOutput {
		get => Options.AutoOutputFolder;
		set => AppContext.ImageRenderer.AutoOutputFolder = Options.AutoOutputFolder = value;
	}

	internal RenderImageViewModel(OperationRunner runner) {
		_Runner = runner;
		Options = Copy(AppContext.ImageRenderer);
		Merge = Options.ExtractImagePath?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true;
	}

	static ImageRendererOptions Copy(ImageRendererOptions o) => new() {
		AutoOutputFolder = o.AutoOutputFolder, ExtractImagePath = o.ExtractImagePath,
		ExtractPageRange = o.ExtractPageRange, FileMask = o.FileMask,
		FileFormat = Enum.IsDefined(typeof(ImageFormat), o.FileFormat) ? o.FileFormat : ImageFormat.Png,
		ColorSpace = o.ColorSpace == ColorSpace.Gray ? ColorSpace.Gray : ColorSpace.Rgb,
		JpegQuality = o.JpegQuality is > 0 and <= 100 ? o.JpegQuality : 75,
		Rotation = o.Rotation is 90 or 180 or 270 ? o.Rotation : 0,
		UseSpecificWidth = o.UseSpecificWidth, ImageWidth = o.ImageWidth, ScaleRatio = o.ScaleRatio,
		Dpi = Math.Min(o.Dpi, 3000), HideAnnotations = o.HideAnnotations,
		VerticalFlipImages = o.VerticalFlipImages, HorizontalFlipImages = o.HorizontalFlipImages,
		InvertColor = o.InvertColor, Quantize = o.Quantize, FitArea = o.FitArea,
		Gamma = o.Gamma, LowQuality = o.LowQuality, TintColor = o.TintColor
	};

	internal void Render(string[] files) {
		var dispatcher = Dispatcher.CurrentDispatcher;
		// 预检通过才保存设置。渲染器会改变路径与染色，不能共享界面或配置对象。
		var settings = Copy(Options);
		var batch = new RenderImageBatch(Copy(settings), Merge);
		void Save(string target) {
			if (files.Length == 1) {
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, files[0]);
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.Folders, settings.ExtractImagePath);
			}
			settings.ExtractImagePath = target;
			AppContext.ImageRenderer = settings;
			AppContext.SourceFiles = files;
		}
		_Runner.Run(() => batch.Run(files, target => dispatcher.Invoke(() => Save(target))), batch.ShowMessage);
	}
}
