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

	static void ValidatePage(XmlElement page, int p, PdfReader pdf, List<OcrTextPlacement> placements) {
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
