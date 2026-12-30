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

	// 提图器读取完整位图，写回的文字却不继承绘图时的裁切路径。
	// 在提图合并前按实际绘制次数核对，避免用首片矩阵定位整幅拼图。
	static void CheckImageDraws(PdfReader pdf, int p, int expected) {
		var objects = pdf.GetPageN(p).GetAsDict(PdfName.RESOURCES)?.GetAsDict(PdfName.XOBJECT);
		var states = new Stack<bool>();
		bool clipped = false;
		int count = 0;
		var tokenizer = new PRTokeniser(new RandomAccessFileOrArray(pdf.GetPageContent(p)));
		try {
			var parser = new PdfContentParser(tokenizer);
			var args = new List<PdfObject>();
			while (parser.Parse(args).Count > 0) {
				OcrBatch.CheckCancellation();
				switch (args[args.Count - 1].ToString()) {
					case "q": states.Push(clipped); break;
					case "Q":
						if (states.Count == 0) throw new InvalidDataException($"第 {p} 页裁切状态异常。");
						clipped = states.Pop();
						break;
					case "W": case "W*": clipped = true; break;
					case "Tr":
						if (args[0] is not PdfNumber mode || mode.IntValue >= 4) clipped = true;
						break;
					case "BI":
						throw new InvalidDataException($"第 {p} 页无法核实内联图片的裁切范围。");
					case "Do":
						var image = args[0] is PdfName name ? objects?.GetAsStream(name) : null;
						if (!PdfName.IMAGE.Equals(image?.GetAsName(PdfName.SUBTYPE))) {
							throw new InvalidDataException($"第 {p} 页无法核实嵌套对象的裁切范围。");
						}
						if (image.GetAsNumber(PdfName.WIDTH)?.IntValue < 100 || image.GetAsNumber(PdfName.HEIGHT)?.IntValue < 100) break;
						if (clipped) throw new InvalidDataException($"第 {p} 页图片使用裁切路径，无法确认文字是否可见。");
						count++;
						break;
				}
			}
		}
		finally { tokenizer.Close(); }
		if (states.Count != 0) throw new InvalidDataException($"第 {p} 页裁切状态未还原。");
		if (count != expected) throw new InvalidDataException($"第 {p} 页图片绘制次数与识别结果不符，无法可靠定位分片或缺失图片。");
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
