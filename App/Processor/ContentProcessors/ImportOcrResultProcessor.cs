using System;
using System.Collections.Generic;
using System.Text;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services.Ocr;

namespace PDFPatcher.Processor
{
	sealed class ImportOcrResultProcessor(List<OcrTextPlacement> placements) : IDocProcessor
	{
		static readonly PdfName PieceInfo = new PdfName("PieceInfo");
		static readonly PdfName ApplicationName = new PdfName(Constants.AppEngName);
		static readonly PdfName LastModified = new PdfName("LastModified");
		static readonly PdfName OcrFont = new PdfName("OcrFont");
		static readonly PdfName OcrFontV = new PdfName("OcrFontV");
		static readonly PdfName GbkEucH = new PdfName("GBK-EUC-H");
		static readonly PdfName GbkEucV = new PdfName("GBK-EUC-V");
		static readonly PdfName DescendantFonts = new PdfName("DescendantFonts");
		static readonly PdfName FontName = new PdfName("STSong-Light");
		static readonly PdfName OcrResultBmcName = new PdfName("XXOcrResult");
		static readonly Encoding GbkEncoding = OcrXmlValidator.Gbk;

		PdfIndirectReference font;
		int _Next;

		#region IDocProcessor 成员
		public string Name => "导入光学字符识别结果";

		public int EstimateWorkload(PdfReader pdf) {
			return pdf.NumberOfPages;
		}

		public void BeginProcess(DocProcessorContext context) {
			if (context.ExtraData[DocProcessorContext.OcrData] is not XmlReader x) {
				return;
			}
			if (x.Name == Constants.PdfInfo) {
				x.Read();
				x.MoveToContent();
			}
			CreateGlobalOcrFontReference(context);
		}

		public bool Process(DocProcessorContext context) {
			if (context.ExtraData[DocProcessorContext.OcrData] is not XmlReader x || x.Name != Constants.Ocr.Result) {
				return false;
			}
			ImportOcrResult(context, x);
			return true;
		}

		public void EndProcess(DocProcessorContext context) {
		}
		#endregion

		private void ImportOcrResult(DocProcessorContext context, XmlReader x) {
			int l = 0;
			int p;
			var pdf = context.Pdf;
			int pn = pdf.NumberOfPages;
			var xd = new XmlDocument();
			PdfDictionary page;
			while (!x.EOF) {
				// 读取一页识别结果
				if (x.MoveToContent() != XmlNodeType.Element
					|| x.Name != Constants.Ocr.Result
					|| !x.GetAttribute(Constants.Content.PageNumber).TryParse(out p)
					|| p < 1 || p > pn) {
					x.Skip();
					continue;
				}
				using (var r = x.ReadSubtree()) {
					xd.Load(r);
				}
				page = pdf.GetPageN(p);
				var cp = new PdfPageCommandProcessor();
				cp.ProcessContent(pdf.GetPageContent(p), page.GetAsDict(PdfName.RESOURCES));
				var commands = cp.Commands;
				if (cp.LastError != null) throw new System.IO.InvalidDataException($"第 {p} 页内容流无法安全解析。");
				var replacements = new List<PdfPageCommand>();
				var ir = xd.SelectNodes(Constants.Ocr.Result + "/" + Constants.Ocr.Image);
				foreach (XmlElement image in ir) {
					replacements.Add(ImportImageOcrResult(image));
				}
				if (replacements.Count == 0) throw new System.IO.InvalidDataException("不能写入空识别层。");
				OcrOutputVerifier.CheckReplacement(commands, replacements);
				ClearPreviousOcrResult(commands);
				// 用“q”操作符括起旧的命令
				if (commands.Count > 1) {
					var q = EnclosingCommand.Create("q", null);
					foreach (var item in commands) {
						q.Commands.Add(item);
					}
					commands.Clear();
					commands.Add(q);
				}
				foreach (var replacement in replacements) commands.Add(replacement);
				cp.WritePdfCommands(pdf, p);
				CreatePageOcrFontReference(context, page, font);
				if (l < pn) {
					l++;
					Tracker.IncrementProgress(1);
				}
			}
		}

		private static void ClearPreviousOcrResult(IList<PdfPageCommand> commands) {
			for (int i = commands.Count - 1; i >= 0; i--) {
				if (commands[i] is not EnclosingCommand c
					|| !c.HasOperand
					|| c.Name.ToString() != "BMC"
					|| !OcrResultBmcName.Equals(c.Operands[0])) {
					continue;
				}
				commands.RemoveAt(i);
			}
		}

		private void CreateGlobalOcrFontReference(DocProcessorContext context) {
			var c = context.Pdf.Catalog;
			PdfDictionary d;
			if ((d = c.Locate<PdfDictionary>(false, PieceInfo, ApplicationName)) == null) {
				d = c.CreateDictionaryPath(PieceInfo, ApplicationName);
				d.Put(LastModified, new PdfString("D:" + DateTime.Now.ToString("yyMMddHHmmss")));
			}
			font = CreateOcrFont(context, d, false);
		}

		private static PdfIndirectReference CreateOcrFont(DocProcessorContext context, PdfDictionary d, bool isVertical) {
			PdfIndirectReference fontRef;
			var fontName = isVertical ? OcrFontV : OcrFont;
			fontRef = d.GetAsIndirectObject(fontName);
			if (fontRef == null || d.GetDirectObject(fontName) is not PdfDictionary) {
				fontRef = CreateOcrFont(context, isVertical);
				d.Put(fontName, fontRef);
			}
			return fontRef;
		}

		private static PdfIndirectReference CreateOcrFont(DocProcessorContext context, bool isVertical) {
			var f = new PdfDictionary(PdfName.FONT);

			f.Put(PdfName.SUBTYPE, PdfName.TYPE0);
			f.Put(PdfName.BASEFONT, isVertical ? OcrFontV : OcrFont);
			f.Put(PdfName.ENCODING, isVertical ? GbkEucV : GbkEucH);

			var a = new PdfArray();
			f.Put(DescendantFonts, a);
			// DescendantFont
			var df = new PdfDictionary(PdfName.FONT);
			a.Add(context.Pdf.AddPdfObject(df));

			df.Put(PdfName.SUBTYPE, PdfName.CIDFONTTYPE0);
			df.Put(PdfName.BASEFONT, FontName);
			var csi = new PdfDictionary();
			csi.Put(PdfName.REGISTRY, new PdfString("Adobe"));
			csi.Put(PdfName.ORDERING, new PdfString("GB1"));
			csi.Put(PdfName.SUPPLEMENT, new PdfNumber(3));
			df.Put(PdfName.CIDSYSTEMINFO, csi);
			csi = null;

			// FontDescriptor
			var fd = new PdfDictionary(PdfName.FONTDESCRIPTOR);
			df.Put(PdfName.FONTDESCRIPTOR, context.Pdf.AddPdfObject(fd));
			fd.Put(PdfName.ASCENT, new PdfNumber(857));
			fd.Put(PdfName.CAPHEIGHT, new PdfNumber(857));
			fd.Put(PdfName.DESCENT, new PdfNumber(-143));
			fd.Put(PdfName.FLAGS, new PdfNumber(4));
			fd.Put(PdfName.FONTBBOX, new PdfArray([-250, -143, 600, 857]));
			fd.Put(PdfName.FONTNAME, FontName);
			fd.Put(PdfName.STEMV, new PdfNumber(91));
			fd.Put(new PdfName("StemH"), new PdfNumber(91));
			return context.Pdf.AddPdfObject(f);
		}

		private PdfName CreatePageOcrFontReference(DocProcessorContext context, PdfDictionary page, PdfIndirectReference fontRef) {
			var f = page.CreateDictionaryPath(PdfName.RESOURCES, PdfName.FONT);
			if (f.Contains(OcrFont) && !PdfHelper.PdfReferencesAreEqual(fontRef, f.GetAsIndirectObject(OcrFont))) {
				throw new System.IO.InvalidDataException("原文档已有同名字体资源，无法安全写回。");
			}
			context.IsModified = true;
			var n = PdfHelper.PdfReferencesAreEqual(fontRef, font) ? OcrFont : OcrFontV;
			f.Put(n, fontRef);
			return n;
		}

		PdfPageCommand ImportImageOcrResult(XmlElement image) {
			int w = Int32.Parse(image.GetAttribute(Constants.Coordinates.Width));
			int h = Int32.Parse(image.GetAttribute(Constants.Coordinates.Height));
			var m = DocInfoImporter.ToSingleArray(image.GetAttribute(Constants.Content.OperandNames.Matrix), true);
			var transform = new AdjustCommand("cm", new PdfNumber(m[0] / w), new PdfNumber(m[1] / w),
				new PdfNumber(m[2] / h), new PdfNumber(m[3] / h), new PdfNumber(m[4]), new PdfNumber(m[5]));
			var bt = EnclosingCommand.Create("BT", null, new AdjustCommand("Tr", new PdfNumber(3)));
			foreach (XmlElement line in image.ChildNodes) {
				var placement = placements[_Next++];
				var box = placement.Bounds;
				bt.Commands.Add(new AdjustCommand("Tf", OcrFont, new PdfNumber(box.Height)));
				bt.Commands.Add(new AdjustCommand("Tm", new PdfNumber(1), new PdfNumber(0), new PdfNumber(0),
					new PdfNumber(1), new PdfNumber(box.X), new PdfNumber(h - box.Y - .857 * box.Height)));
				foreach (var run in placement.Runs) {
					double scale = 100 * run.Width / (box.Height * (double)run.Text.Length);
					bt.Commands.Add(new AdjustCommand("Tz", new PdfNumber(scale)));
					bt.Commands.Add(new OutputCommand("Tj", new PdfString(GbkEncoding.GetBytes(run.Text))));
				}
			}
			return EnclosingCommand.Create("BMC", [OcrResultBmcName], EnclosingCommand.Create("q", null, transform, bt));
		}
	}
}
