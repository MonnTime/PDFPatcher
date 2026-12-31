using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Functions.Editor;

// 旧信息文件也会有空的页码样式节点。只有编辑器明确删除最后一项才写入标记。
internal static class EditorPageLabels
{
	const string ClearAttribute = "编辑器清空页码标签";

	internal static bool Cleared(PdfInfoXmlDocument document) =>
		document.DocumentElement[Constants.PageLabels]?.GetAttribute(ClearAttribute) == "1"
		&& document.PageLabels.Count == 0;

	internal static void Load(EditModel model, IEditorReader viewer) {
		if (model.PdfDocument == null) return;
		var document = model.Document;
		if (document.PageLabels.Count == 0 && !Cleared(document)) return;
		var labels = model.PageLabels;
		labels.Clear();
		foreach (PageLabelElement item in document.PageLabels) labels.Add(item.ToPageLabel());
		viewer.PageLabels = labels;
		viewer.Invalidate();
	}

	internal static void Change(EditModel model, IEditorReader viewer, MuPDF.PageLabel label, bool remove) {
		var labels = model.PageLabels;
		if (labels == null || label.IsEmpty || label.FromPageNumber >= model.PdfDocument.PageCount) return;
		var old = labels.Find(label.FromPageNumber + 1);
		if (remove ? old.IsEmpty : old == label) return;
		var undo = new RestoreLabels(model, viewer, labels.ToArray());
		if (remove) labels.Remove(label);
		else labels.Add(label);
		Write(model.Document, labels);
		model.Undo.AddUndo(remove ? "删除页码标签" : "设置页码标签", undo);
		viewer.PageLabels = labels;
		viewer.Invalidate();
	}

	static void Write(PdfInfoXmlDocument document, MuPDF.PageLabelCollection labels) {
		var root = document.PageLabelRoot;
		foreach (XmlNode node in document.PageLabels.Cast<XmlNode>().ToArray()) root.RemoveChild(node);
		if (labels.Count == 0) root.SetAttribute(ClearAttribute, "1");
		else root.RemoveAttribute(ClearAttribute);
		foreach (var label in labels) root.AppendChild(document.CreatePageLabel(label));
	}

	sealed class RestoreLabels(EditModel model, IEditorReader viewer, MuPDF.PageLabel[] previous) : IUndoAction
	{
		readonly int _revision = model.PageLabelRevision;
		readonly XmlNode _original = model.Document.DocumentElement[Constants.PageLabels]?.CloneNode(true);
		public IEnumerable<XmlNode> AffectedElements => Array.Empty<XmlNode>();

		public bool Undo() {
			var labels = model.PageLabels;
			labels.Clear();
			foreach (var label in previous) labels.Add(label);
			var document = model.Document;
			if (_revision != model.PageLabelRevision) {
				// 原位保存可能已改变磁盘上的标签，撤销须显式恢复原集合。
				Write(document, labels);
			}
			else if (_original == null) document.DocumentElement.RemoveChild(document.PageLabelRoot);
			else document.DocumentElement.ReplaceChild(_original, document.PageLabelRoot);
			viewer.PageLabels = labels;
			viewer.Invalidate();
			return true;
		}
	}

	internal static void Verify(string path, PdfInfoXmlDocument snapshot, bool clear) {
		if (!clear && snapshot.PageLabels.Count == 0) return;
		using var pdf = new PdfReader(path);
		if (clear) {
			if (pdf.Catalog.Contains(PdfName.PAGELABELS)) throw new InvalidDataException("未能清空页码标签。");
			return;
		}
		var expected = snapshot.PageLabels.Cast<PageLabelElement>().OrderBy(l => l.PageNumber).ToArray();
		var formats = PdfPageLabels.GetPageLabelFormats(pdf);
		// iText 会为首个自定义区间之前的页面补默认十进制页码。
		int offset = expected[0].PageNumber == 1 ? 0 : 1;
		if (formats == null || formats.Length != expected.Length + offset)
			throw new InvalidDataException("页码标签数量复读不一致。");
		for (int i = 0; i < expected.Length; i++) {
			var item = expected[i];
			var actual = formats[i + offset];
			int style = Array.IndexOf(Constants.PageLabelStyles.Names, item.Style);
			if (actual.physicalPage != item.PageNumber || actual.logicalPage != Math.Max(1, item.StartNumber)
				|| (actual.prefix ?? "") != item.PrefixLabel
				|| actual.numberStyle != Constants.PageLabelStyles.Values[Math.Max(0, style)])
				throw new InvalidDataException($"第 {item.PageNumber} 页标签复读不一致。");
		}
	}
}
