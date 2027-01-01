using System;
using System.IO;
using iTextSharp.text.pdf;
using PDFPatcher.Processor;

namespace PDFPatcher.Services.Ocr;

// 提图器可能在返回文件清单前抛异常。仅清理本次随机前缀的直接子文件。
internal sealed class OcrWorkspace : IDisposable
{
	internal string Folder { get; }
	internal string Prefix { get; } = "ocr-" + Guid.NewGuid().ToString("N") + "-";
	int _tiffNumber;

	// 目录和前缀已随机隔离；用 t 区分提图器的数字文件名，给深层 TEMP 留出空间。
	internal string NewTiff() => Path.Combine(Folder, $"{Prefix}t{System.Threading.Interlocked.Increment(ref _tiffNumber):X}.tif");

	internal ImageExtractor Extract(PdfReader reader, int page, bool checkSize = true) {
		if (checkSize) CheckImages(reader.GetPageN(page).GetAsDict(PdfName.RESOURCES), 0);
		var extractor = new ImageExtractor(new ImageExtracterOptions {
			OutputPath = Folder,
			FileMask = "\"" + Prefix + "\"0000",
			MergeImages = true,
			MergeJpgToPng = true,
			MinHeight = 100,
			MinWidth = 100
		}) { PrintImageLocation = false };
		extractor.ExtractPageImages(reader, page);
		return extractor;
	}

	static void CheckImages(PdfDictionary resources, int depth) {
		if (depth > 16) throw new InvalidDataException("页面图像嵌套过深。");
		var objects = resources?.GetAsDict(PdfName.XOBJECT);
		if (objects == null) return;
		foreach (var key in objects.Keys) {
			// Image 和 Form 都是流，当前 iTextSharp 的 GetAsDict 会跳过它们。
			OcrBatch.CheckCancellation();
			var item = objects.GetAsStream(key);
			if (item == null) continue;
			if (PdfName.IMAGE.Equals(item.GetAsName(PdfName.SUBTYPE))) {
				OcrProtocol.CheckSize(item.GetAsNumber(PdfName.WIDTH)?.IntValue ?? 0, item.GetAsNumber(PdfName.HEIGHT)?.IntValue ?? 0);
			}
			else if (PdfName.FORM.Equals(item.GetAsName(PdfName.SUBTYPE))) {
				CheckImages(item.GetAsDict(PdfName.RESOURCES), depth + 1);
			}
		}
	}

	internal OcrWorkspace() {
		Folder = Path.Combine(Path.GetTempPath(), "PDFPatcher-" + Guid.NewGuid().ToString("N"));
		if (Directory.Exists(Folder)) {
			throw new IOException("识别临时目录已存在。");
		}
		Directory.CreateDirectory(Folder);
		CheckFolder();
	}

	void CheckFolder() {
		for (var dir = new DirectoryInfo(Folder); dir != null; dir = dir.Parent) {
			if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) {
				throw new IOException("识别临时目录不能经过重解析点。");
			}
		}
	}

	public void Dispose() {
		try {
			CheckFolder();
			foreach (var path in Directory.GetFiles(Folder, Prefix + "*")) {
				if (Path.GetFileName(path).StartsWith(Prefix, StringComparison.Ordinal)
					&& (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0) {
					File.Delete(path);
				}
			}
			Directory.Delete(Folder, false);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
			Tracker.TraceMessage(Tracker.Category.Notice, "无法完全清理识别临时目录：" + Folder + "。" + ex.Message);
		}
	}
}
