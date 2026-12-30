using System;
using System.Collections.Generic;
using FreeImageAPI;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Services.Ocr;

internal enum OcrEngine { None, Modi, Rapid }

// 一批共用一个引擎；预检失败、取消或全部跳过时不启动。
internal sealed class LazyOcrSession(OcrEngine engine, OcrOptions options) : IDisposable
{
	IOcrSession _Session;
	internal IOcrSession Value => _Session ??= OcrEngineCatalog.Start(engine, options);
	public void Dispose() => _Session?.Dispose();
}

internal interface IOcrSession : IDisposable
{
	void ReadImage(string file, OcrWorkspace workspace, OcrOptions options, List<TextLine> lines);
}

internal static class OcrEngineCatalog
{
	internal static bool HasModi(int language) => ModiOcr.ModiInstalled && ModiOcr.IsLanguageInstalled(language);

	internal static void Validate(OcrEngine engine, OcrOptions options) {
		if (engine == OcrEngine.Modi && HasModi(options.OcrLangID)) return;
		if (engine == OcrEngine.Rapid) {
			if (options.OcrLangID is not (2052 or 1033)) throw new InvalidOperationException("离线识别仅支持简体中文和英文。");
			if (options.OrientPage || options.StretchPage || options.WritingDirection == WritingDirection.Vertical) {
				throw new InvalidOperationException("离线识别仅支持横排，请关闭旋转和拉伸校正，并选择混合或横向排版。");
			}
			return;
		}
		throw new InvalidOperationException("未选择可用的文字识别引擎或识别语言。可使用已有 XML 写入 PDF。");
	}

	internal static IOcrSession Start(OcrEngine engine, OcrOptions options) {
		Validate(engine, options);
		return engine == OcrEngine.Rapid ? new RapidOcrSession() : new ModiSession(options);
	}
}

internal sealed class ModiSession(OcrOptions options) : IOcrSession
{
	readonly ModiOcr _Modi = new() {
		LangID = options.OcrLangID, StretchPage = options.StretchPage,
		OrientPage = options.OrientPage, WritingDirection = options.WritingDirection
	};

	public void ReadImage(string file, OcrWorkspace workspace, OcrOptions settings, List<TextLine> lines) {
		if (!Common.FileHelper.HasExtension(file, Constants.FileExtensions.Tif)) {
			using var image = new FreeImageBitmap(file);
			file = workspace.NewTiff();
			if (settings.PreserveColor) image.Save(file, FREE_IMAGE_FORMAT.FIF_TIFF);
			else {
				using var mono = image.GetColorConvertedInstance(FREE_IMAGE_COLOR_DEPTH.FICD_01_BPP_THRESHOLD);
				mono.Save(file, FREE_IMAGE_FORMAT.FIF_TIFF);
			}
		}
		_Modi.Ocr(file, null, lines);
	}
	public void Dispose() { }
}
