using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Processor;
using C = PDFPatcher.Constants.Coordinates;
using O = PDFPatcher.Constants.Ocr;
using Matrix = System.Windows.Media.Matrix;
using Rect = System.Windows.Rect;

namespace PDFPatcher.Services.Ocr;

internal static class OcrXmlValidator
{
	internal static readonly Encoding Gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

	// 校验通过后传递同一份 XML，禁止写回器重新按路径读取。
	internal static XmlDocument Read(OcrBatch.Job job, PdfReader pdf, List<OcrTextPlacement> placements) {
		using var stream = File.OpenRead(job.Xml);
		if (stream.Length > 64L * 1024 * 1024) {
			throw new InvalidDataException("识别结果超过 64 MiB。");
		}
		using (var hash = System.Security.Cryptography.SHA256.Create()) {
			if (Convert.ToBase64String(hash.ComputeHash(stream)) != job.XmlHash) throw new IOException("识别结果已经变化。");
		}
		stream.Position = 0;
		var settings = new XmlReaderSettings {
			DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32000000,
			IgnoreComments = true, IgnoreProcessingInstructions = true, IgnoreWhitespace = true
		};
		// 在构造 DOM 前限制节点数、属性和深度，避免 x86 进程耗尽内存。
		using (var scan = XmlReader.Create(stream, settings)) {
			int nodes = 0;
			while (scan.Read()) {
				if (AppContext.Abort) throw new OperationCanceledException();
				if (scan.Depth > 3 || scan.AttributeCount > 16 || ++nodes > 500000
					|| scan.NodeType is not (XmlNodeType.Element or XmlNodeType.EndElement or XmlNodeType.XmlDeclaration)) {
					throw new InvalidDataException("识别结果结构异常或超过限制。");
				}
			}
		}
		stream.Position = 0;
		using var reader = XmlReader.Create(stream, settings);
		var xml = new XmlDocument { XmlResolver = null };
		xml.Load(reader);
		var root = xml.DocumentElement;
		if (root?.Name != Constants.PdfInfo || !root.HasChildNodes || root.NamespaceURI.Length != 0
			|| root.HasAttribute(Constants.Info.PageNumber) && Number(root, Constants.Info.PageNumber) != pdf.NumberOfPages
			|| root.HasAttribute(Constants.Info.DocumentPath) && !FileHelper.ComparePath(root.GetAttribute(Constants.Info.DocumentPath), job.Source)) {
			throw new InvalidDataException("识别结果为空或与源文档信息冲突。");
		}
		var pages = new HashSet<int>();
		foreach (XmlElement page in root.ChildNodes) {
			int p = Number(page, Constants.Content.PageNumber);
			if (page.Name != O.Result || p < 1 || p > pdf.NumberOfPages || !pages.Add(p) || !page.HasChildNodes || page.NamespaceURI.Length != 0) {
				throw new InvalidDataException("识别结果页码无效、重复或缺少图片：" + p);
			}
			ValidatePage(page, p, pdf, placements);
		}
		return xml;
	}

	static int Number(XmlElement node, string name) {
		if (!node.GetAttribute(name).TryParse(out int n)) {
			throw new InvalidDataException("识别结果缺少有效的“" + name + "”。");
		}
		return n;
	}

	// GDI+ 保存的 RGB 图也可能带全白 alpha 通道。只接受能逐字节核实的简单灰度蒙版。
	static bool HasOpaqueAlpha(PdfStream image) {
		if (!image.Contains(PdfName.SMASK)) return true;
		if (image.GetAsStream(PdfName.SMASK) is not PRStream mask
			|| !PdfName.IMAGE.Equals(mask.GetAsName(PdfName.SUBTYPE))
			|| !PdfName.DEVICEGRAY.Equals(mask.GetAsName(PdfName.COLORSPACE))
			|| mask.GetAsNumber(PdfName.BITSPERCOMPONENT)?.IntValue != 8
			|| !PdfName.FLATEDECODE.Equals(mask.GetAsName(PdfName.FILTER))
			|| mask.Contains(PdfName.DECODE) || mask.Contains(PdfName.DECODEPARMS)
			|| mask.Contains(PdfName.F) || mask.Contains(PdfName.IMAGEMASK)
			|| mask.Length is <= 0 or > 24 * 1024 * 1024) return false;
		int w = mask.GetAsNumber(PdfName.WIDTH)?.IntValue ?? 0;
		int h = mask.GetAsNumber(PdfName.HEIGHT)?.IntValue ?? 0;
		OcrProtocol.CheckSize(w, h);
		if (w != image.GetAsNumber(PdfName.WIDTH)?.IntValue || h != image.GetAsNumber(PdfName.HEIGHT)?.IntValue) return false;
		using var raw = new MemoryStream(PdfReader.GetStreamBytesRaw(mask));
		using var input = new System.util.zlib.ZInflaterInputStream(raw);
		var buffer = new byte[8192];
		int remaining = w * h;
		while (remaining > 0) {
			OcrBatch.CheckCancellation();
			int n = input.Read(buffer, 0, Math.Min(remaining, buffer.Length));
			if (n <= 0) return false;
			for (int i = 0; i < n; i++) if (buffer[i] != 255) return false;
			remaining -= n;
		}
		return input.Read(buffer, 0, 1) <= 0;
	}

	static double Coordinate(PdfObject value, int p) {
		if (value is not PdfNumber number || Double.IsNaN(number.DoubleValue) || Double.IsInfinity(number.DoubleValue))
			throw new InvalidDataException($"第 {p} 页坐标异常，无法排除遮挡。");
		return number.DoubleValue;
	}

	static void CheckOverlap(List<Rect> images, Rect bounds, int p) {
		foreach (var previous in images) {
			OcrBatch.CheckCancellation();
			var overlap = Rect.Intersect(previous, bounds);
			if (overlap.Width > 0 && overlap.Height > 0)
				throw new InvalidDataException($"第 {p} 页图片与后绘图片或批注重叠，无法排除遮挡。");
		}
	}

	static void CheckAnnotations(PdfDictionary page, List<Rect> images, int p) {
		if (!page.Contains(PdfName.ANNOTS)) return;
		var notes = page.GetAsArray(PdfName.ANNOTS);
		if (notes == null) throw new InvalidDataException($"第 {p} 页批注列表异常，无法排除遮挡。");
		for (int i = 0; i < notes.Size; i++) {
			var rect = notes.GetAsDict(i)?.GetAsArray(PdfName.RECT);
			if (rect?.Size != 4) throw new InvalidDataException($"第 {p} 页批注范围异常，无法排除遮挡。");
			System.Windows.Point Point(int n) => new(Coordinate(rect.GetAsNumber(n), p), Coordinate(rect.GetAsNumber(n + 1), p));
			CheckOverlap(images, new Rect(Point(0), Point(2)), p);
		}
	}

	// 提图器读取完整位图。按绘制顺序核对裁切和遮挡，并在合并前核对绘制次数。
	static void CheckImageDraws(PdfReader pdf, int p, int expected) {
		var page = pdf.GetPageN(p);
		var resources = page.GetAsDict(PdfName.RESOURCES);
		var objects = resources?.GetAsDict(PdfName.XOBJECT);
		var states = new Stack<(bool Clipped, bool Transparency, bool InvisibleText, Matrix Transform)>();
		bool clipped = false, transparency = false, invisibleText = false;
		var transform = Matrix.Identity;
		var images = new List<Rect>();
		// 标记内容的嵌套独立于 q/Q。普通结构标签和已有 OCR 层仍可使用。
		var marked = new Stack<bool>();
		bool optional = false;
		var tokenizer = new PRTokeniser(new RandomAccessFileOrArray(pdf.GetPageContent(p)));
		try {
			var parser = new PdfContentParser(tokenizer);
			var args = new List<PdfObject>();
			while (parser.Parse(args).Count > 0) {
				OcrBatch.CheckCancellation();
				switch (args[args.Count - 1].ToString()) {
					case "q": states.Push((clipped, transparency, invisibleText, transform)); break;
					case "Q":
						if (states.Count == 0) throw new InvalidDataException($"第 {p} 页裁切状态异常。");
						(clipped, transparency, invisibleText, transform) = states.Pop();
						break;
					case "cm":
						if (args.Count != 7) throw new InvalidDataException($"第 {p} 页变换矩阵异常。");
						transform.Prepend(new Matrix(Coordinate(args[0], p), Coordinate(args[1], p), Coordinate(args[2], p),
							Coordinate(args[3], p), Coordinate(args[4], p), Coordinate(args[5], p)));
						break;
					case "gs":
						var state = args[0] is PdfName key ? resources?.GetAsDict(PdfName.EXTGSTATE)?.GetAsDict(key) : null;
						// 不推断后续部分参数能否抵消先前效果，直到 Q 恢复为止。
						if (state == null || state.Contains(PdfName.BM)
							|| state.Contains(PdfName.SMASK) && !PdfName.NONE.Equals(state.GetAsName(PdfName.SMASK))
							|| state.Contains(PdfName.ca) && state.GetAsNumber(PdfName.ca)?.DoubleValue != 1) transparency = true;
						break;
					case "BMC": case "BDC":
						marked.Push(optional);
						optional |= PdfName.OC.Equals(args[0]);
						break;
					case "EMC":
						if (marked.Count == 0) throw new InvalidDataException($"第 {p} 页标记内容嵌套异常。");
						optional = marked.Pop();
						break;
					case "f": case "F": case "f*": case "B": case "B*": case "b": case "b*":
					case "S": case "s": case "sh":
						if (images.Count > 0) throw new InvalidDataException($"第 {p} 页图片之后绘制了图形，无法排除遮挡。");
						break;
					case "W": case "W*": clipped = true; break;
					case "Tr":
						invisibleText = args.Count == 2 && args[0] is PdfNumber tr && tr.DoubleValue == 3;
						if (args[0] is not PdfNumber mode || mode.IntValue >= 4) clipped = true;
						break;
					case "Tj": case "TJ": case "'": case "\"":
						if (images.Count > 0 && !invisibleText)
							throw new InvalidDataException($"第 {p} 页图片之后绘制了文字，无法排除遮挡。");
						break;
					case "BI":
						throw new InvalidDataException($"第 {p} 页无法核实内联图片的裁切范围。");
					case "Do":
						var image = args[0] is PdfName name ? objects?.GetAsStream(name) : null;
						if (!PdfName.IMAGE.Equals(image?.GetAsName(PdfName.SUBTYPE))) {
							throw new InvalidDataException($"第 {p} 页无法核实嵌套对象的裁切范围。");
						}
						// 小图也可能放大到整页。先用页面坐标检查，再应用提图尺寸门槛。
						var bounds = Rect.Transform(new Rect(0, 0, 1, 1), transform);
						if (!(bounds.Width > 0 && bounds.Height > 0) || Double.IsInfinity(bounds.Width + bounds.Height)
							|| Double.IsNaN(bounds.X + bounds.Y) || Double.IsInfinity(bounds.X + bounds.Y))
							throw new InvalidDataException($"第 {p} 页图片范围异常，无法排除遮挡。");
						CheckOverlap(images, bounds, p);
						if (image.GetAsNumber(PdfName.WIDTH)?.IntValue < 100 || image.GetAsNumber(PdfName.HEIGHT)?.IntValue < 100) break;
						if (clipped) throw new InvalidDataException($"第 {p} 页图片使用裁切路径，无法确认文字是否可见。");
						if (optional || image.Contains(PdfName.OC)) throw new InvalidDataException($"第 {p} 页图片属于可选图层，无法确认文字是否可见。");
						if (transparency || image.Contains(PdfName.MASK) || image.Contains(PdfName.IMAGEMASK)
							|| image.Contains(PdfName.SMASKINDATA) || !HasOpaqueAlpha(image)) {
							throw new InvalidDataException($"第 {p} 页图片使用透明度、混合模式或蒙版，无法确认文字是否可见。");
						}
						images.Add(bounds);
						break;
				}
			}
		}
		finally { tokenizer.Close(); }
		if (states.Count != 0) throw new InvalidDataException($"第 {p} 页裁切状态未还原。");
		if (marked.Count != 0) throw new InvalidDataException($"第 {p} 页标记内容未闭合。");
		if (images.Count != expected) throw new InvalidDataException($"第 {p} 页图片绘制次数与识别结果不符，无法可靠定位分片或缺失图片。");
		CheckAnnotations(page, images, p);
	}

	static void ValidatePage(XmlElement page, int p, PdfReader pdf, List<OcrTextPlacement> placements) {
		CheckImageDraws(pdf, p, page.ChildNodes.Count);
		var crop = pdf.GetCropBox(p);
		var media = pdf.GetPageSize(p);
		bool Inside(double x, double y) => x >= Math.Max(media.Left, crop.Left) && x <= Math.Min(media.Right, crop.Right)
			&& y >= Math.Max(media.Bottom, crop.Bottom) && y <= Math.Min(media.Top, crop.Top);
		using var workspace = new OcrWorkspace();
		var extractor = workspace.Extract(pdf, p);
		if (extractor.PosList.Count != page.ChildNodes.Count) {
			throw new InvalidDataException($"第 {p} 页图片数与识别结果不符，无法完整替换。");
		}
		int index = 0, items = 0;
		var positions = new HashSet<string>();
		foreach (XmlElement image in page.ChildNodes) {
			var actual = extractor.PosList[index++];
			int w = Number(image, C.Width), h = Number(image, C.Height);
			var matrix = DocInfoImporter.ToSingleArray(image.GetAttribute(Constants.Content.OperandNames.Matrix), true);
			string expected = PdfHelper.MatrixToString(actual.Ctm);
			if (image.Name != O.Image || image.NamespaceURI.Length != 0 || !image.HasChildNodes || w <= 0 || h <= 0
				|| w != actual.Image.Width || h != actual.Image.Height || !File.Exists(actual.Image.FileName)
				|| matrix?.Length != 6 || matrix.Any(v => Single.IsNaN(v) || Single.IsInfinity(v))
				|| Math.Abs((double)matrix[0] * matrix[3] - (double)matrix[1] * matrix[2]) < 1e-8
				|| !positions.Add(expected) || !matrix.SequenceEqual(DocInfoImporter.ToSingleArray(expected, true))) {
				throw new InvalidDataException($"第 {p} 页第 {index} 幅图片的尺寸、位置或内容无效。");
			}
			OcrProtocol.CheckSize(w, h);
			double left = matrix[4], bottomEdge = matrix[5];
			if (!Inside(left, bottomEdge) || !Inside(left + matrix[0], bottomEdge + matrix[1])
				|| !Inside(left + matrix[2], bottomEdge + matrix[3])
				|| !Inside(left + matrix[0] + matrix[2], bottomEdge + matrix[1] + matrix[3])) {
				throw new InvalidDataException($"第 {p} 页第 {index} 幅图片超出页面裁切范围，无法确认文字是否可见。");
			}
			using var raw = new FreeImageAPI.FreeImageBitmap(actual.Image.FileName);
			using var bitmap = raw.ToBitmap();
			if (bitmap.Width != w || bitmap.Height != h) throw new InvalidDataException($"第 {p} 页源图尺寸变化。");
			foreach (XmlElement item in image.ChildNodes) {
				OcrBatch.CheckCancellation();
				int x = Number(item, C.Left), y = Number(item, C.Top);
				int right = Number(item, C.Right), bottom = Number(item, C.Bottom);
				string text = item.GetAttribute(O.Text);
				if (++items > 100000 || item.Name != O.Content || item.NamespaceURI.Length != 0 || item.HasChildNodes
					|| x < 0 || y < 0 || right <= x || bottom <= y || right > w || bottom > h
					|| item.HasAttribute(C.Direction) && item.GetAttribute(C.Direction) != C.Horizontal
					|| String.IsNullOrWhiteSpace(text) || text.Any(Char.IsControl)) {
					throw new InvalidDataException($"第 {p} 页第 {items} 项文字、方向或边界无效，仅支持横排。");
				}
				try {
					if (Gbk.GetString(Gbk.GetBytes(text)) != text) throw new EncoderFallbackException();
				}
				catch (EncoderFallbackException ex) {
					throw new InvalidDataException($"第 {p} 页第 {items} 项包含无法无损写入 GBK 的文字。", ex);
				}
				try {
					var placement = new OcrTextPlacement(bitmap, System.Drawing.Rectangle.FromLTRB(x, y, right, bottom), text);
					placements?.Add(placement);
				}
				catch (InvalidDataException ex) {
					throw new InvalidDataException($"第 {p} 页第 {items} 项：{ex.Message}", ex);
				}
			}
		}
	}
}
