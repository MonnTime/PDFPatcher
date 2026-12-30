using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml;
using iTextSharp.text.pdf;
using MuPDF.Extensions;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Services.Ocr;

internal static class OcrOutputVerifier
{
	static readonly PdfName Marker = new("XXOcrResult");

	static IEnumerable<PdfPageCommand> Flatten(IEnumerable<PdfPageCommand> commands) {
		foreach (var cmd in commands) {
			yield return cmd;
			if (cmd is EnclosingCommand group) {
				foreach (var child in Flatten(group.Commands)) yield return child;
			}
		}
	}

	static bool IsOcr(PdfPageCommand cmd) => cmd is EnclosingCommand && cmd.Name.ToString() == "BMC"
		&& cmd.HasOperand && Marker.Equals(cmd.Operands[0]);

	static string[] ReadText(IEnumerable<PdfPageCommand> commands) {
		var result = new List<string>();
		foreach (var group in commands.Where(IsOcr).Cast<EnclosingCommand>()) {
			bool hidden = false;
			int start = result.Count;
			foreach (var cmd in Flatten(group.Commands)) {
				switch (cmd.Name.ToString()) {
					case "Tr":
						hidden = cmd.Operands[0] is PdfNumber n && n.DoubleValue == 3;
						break;
					case "Tj" when hidden && cmd.Operands[0] is PdfString text:
						result.Add(OcrXmlValidator.Gbk.GetString(text.GetOriginalBytes()));
						break;
					case "BT": case "q": case "cm": case "Tm": case "Td": case "Tf": case "Tz":
						break;
					default: throw new InvalidDataException("识别层包含未知指令或可见内容。");
				}
			}
			if (result.Count == start) throw new InvalidDataException("识别层中没有隐藏文字。");
		}
		return result.ToArray();
	}

	internal static void CheckReplacement(IList<PdfPageCommand> commands, IList<PdfPageCommand> replacements) {
		var old = commands.Where(IsOcr).ToArray();
		if (Flatten(commands).Count(IsOcr) != old.Length) throw new InvalidDataException("无法安全替换嵌套识别层。");
		if (old.Length == 0) return;
		// 旧文件没有原图摘要。只接受可证明未遗漏原有文字和位置的重复写回。
		if (old.Length != replacements.Count) throw new InvalidDataException("识别层图片数发生变化。");
		for (int i = 0; i < old.Length; i++) {
			if (!ReadText([old[i]]).SequenceEqual(ReadText([replacements[i]]))
				|| !Positions(old[i]).SequenceEqual(Positions(replacements[i]))) {
				throw new InvalidDataException("无法确认新识别层完整覆盖原有区域，请使用未写入识别层的源文件。");
			}
		}
	}

	static IEnumerable<string> Positions(PdfPageCommand group) => Flatten([group])
		.Where(c => c.Name.ToString() is "cm" or "Tm" or "Td" or "Tf" or "Tz")
		.Select(c => c.Name + " " + String.Join(" ", c.Operands.Select(o => o.ToString())));

	internal static void Verify(string source, string output, XmlDocument xml, List<OcrTextPlacement> placements) {
		using var original = new PdfReader(source);
		using var pdf = new PdfReader(output);
		using var before = MuPDF.Document.Open(source);
		using var after = MuPDF.Document.Open(output);
		if (pdf.IsRebuilt() || pdf.NumberOfPages != original.NumberOfPages || after.PageCount != before.PageCount
			|| pdf.NumberOfPages != after.PageCount) throw new InvalidDataException("写回后 PDF 结构或页数异常。");
		int index = 0;
		var pages = new Dictionary<int, (XmlElement Element, int Start, List<string> Text)>();
		foreach (XmlElement page in xml.DocumentElement.ChildNodes) {
			int start = index;
			var text = new List<string>();
			foreach (XmlElement item in page.GetElementsByTagName(Constants.Ocr.Content)) {
				var runs = placements[index++].Runs.Select(r => r.Text);
				if (String.Concat(runs) != item.GetAttribute(Constants.Ocr.Text)) throw new InvalidDataException("写回文字与 XML 不一致。");
				text.AddRange(runs);
			}
			pages.Add(Int32.Parse(page.GetAttribute(Constants.Content.PageNumber)), (page, start, text));
		}
		for (int p = 1; p <= pdf.NumberOfPages; p++) {
			OcrBatch.CheckCancellation();
			var content = pdf.GetPageContent(p);
			if (pages.TryGetValue(p, out var page)) {
				var parser = new PdfPageCommandProcessor();
				parser.ProcessContent(content, pdf.GetPageN(p).GetAsDict(PdfName.RESOURCES));
				if (parser.LastError != null || parser.Commands.Count(IsOcr) != page.Element.ChildNodes.Count
					|| !ReadText(parser.Commands).SequenceEqual(page.Text)) {
					throw new InvalidDataException($"第 {p} 页识别文字复读不一致。");
				}
				using var rendered = after.LoadPage(p - 1);
				CheckSelection(pdf, p, rendered, page.Element, placements, page.Start);
			}
			else if (!content.SequenceEqual(original.GetPageContent(p))) {
				throw new InvalidDataException($"第 {p} 页未选中但内容发生变化。");
			}
			if (!Render(before, p).SequenceEqual(Render(after, p))) throw new InvalidDataException($"第 {p} 页写回后外观发生变化。");
		}
	}

	static void CheckSelection(PdfReader pdf, int p, MuPDF.Page rendered, XmlElement page, List<OcrTextPlacement> placements, int index) {
		var crop = pdf.GetCropBox(p);
		int rotation = pdf.GetPageRotation(p);
		var text = rendered.TextPage;
		foreach (XmlElement image in page.ChildNodes) {
			int width = Int32.Parse(image.GetAttribute(Constants.Coordinates.Width));
			int height = Int32.Parse(image.GetAttribute(Constants.Coordinates.Height));
			var m = DocInfoImporter.ToSingleArray(image.GetAttribute(Constants.Content.OperandNames.Matrix), true);
			MuPDF.Point Map(float x, float y) {
				float u = x / width, v = 1 - y / height;
				float a = m[0] * u + m[2] * v + m[4] - crop.Left;
				float b = m[1] * u + m[3] * v + m[5] - crop.Bottom;
				return rotation switch {
					90 => new MuPDF.Point(b, a),
					180 => new MuPDF.Point(crop.Width - a, b),
					270 => new MuPDF.Point(crop.Height - b, crop.Width - a),
					_ => new MuPDF.Point(a, crop.Height - b)
				};
			}
			foreach (XmlElement item in image.ChildNodes) {
				OcrBatch.CheckCancellation();
				var box = placements[index++].Bounds;
				float y = box.Top + box.Height * .5f;
				var selected = text.GetSelectionText(Map(box.Left, y), Map(box.Right, y));
				if (selected != item.GetAttribute(Constants.Ocr.Text)) {
					throw new InvalidDataException($"第 {p} 页第 {index} 项选区与识别文字不一致，已停止写回。");
				}
			}
		}
	}

	static byte[] Render(MuPDF.Document document, int p) {
		using var page = document.LoadPage(p - 1);
		var options = new MuPDF.ImageRendererOptions { ColorSpace = MuPDF.ColorSpace.Rgb, Dpi = 144, TintColor = System.Drawing.Color.Transparent };
		using var bitmap = page.RenderBitmapPage(0, 0, options, new MuPDF.Cookie());
		using var hash = SHA256.Create();
		using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
		bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Bmp);
		stream.FlushFinalBlock();
		return hash.Hash;
	}
}
