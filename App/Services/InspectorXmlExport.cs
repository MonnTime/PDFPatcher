using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using C = PDFPatcher.Constants.Content;

namespace PDFPatcher.Services;

// 选择只保留逻辑页码和根的位置，另存重载后不能继续使用旧 MuPDF 对象。
internal sealed class InspectorXmlExport
{
	readonly int _Count;
	readonly bool _Trailer;
	readonly int[] _Pages;
	readonly (int Root, int Page)[] _Selection;

	internal InspectorXmlExport(PdfPathDocument document, IEnumerable<DocumentObject> selection) {
		_Count = document.PageCount;
		var roots = Roots(document);
		var pages = new SortedSet<int>();
		var keys = new List<(int, int)>();
		foreach (var node in selection) {
			if (node?.OwnerDocument != document) throw InvalidSelection();
			int root = Array.IndexOf(roots, node.Parent ?? node);
			if (root < 0) throw InvalidSelection();
			if (node == document.Trailer) {
				_Trailer = true;
				keys.Add((root, 0));
				continue;
			}
			var group = roots[root];
			if (group.Type != PdfObjectType.Pages) throw InvalidSelection();
			int first = (root - 1) * 100 + 1;
			int last = roots.Length == 3 ? _Count : Math.Min(root * 100, _Count);
			if (first > last || (roots.Length == 3 ? group.ExtensiveObject != null
				: group.ExtensiveObject as string != $"{first}-{last}")) throw InvalidSelection();
			if (node == group) {
				keys.Add((root, 0));
				for (int i = first; i <= last; i++) pages.Add(i);
			}
			else if (node.Type == PdfObjectType.Page && node.ExtensiveObject is int index && index >= first - 1
				&& index < last && group.Children.ElementAt(index + 1 - first) == node) {
				keys.Add((root, index + 1));
				pages.Add(index + 1);
			}
			else throw InvalidSelection();
		}
		if (keys.Count == 0) throw InvalidSelection();
		_Selection = keys.ToArray();
		_Pages = pages.ToArray();
	}

	static InvalidOperationException InvalidSelection() => new("请只选择文档总索引（Trailer）、页面组或页面，并确认页码有效。");

	internal static DocumentObject[] Roots(PdfPathDocument document) =>
		((IHierarchicalObject<DocumentObject>)document).Children.ToArray();

	internal DocumentObject[] Resolve(PdfPathDocument document) {
		if (_Count != document.PageCount) throw InvalidSelection();
		var roots = Roots(document);
		var nodes = _Selection.Select(k => k.Page == 0 ? roots[k.Root] :
			roots[k.Root].Children.Single(n => n.ExtensiveObject is int i && i == k.Page - 1)).ToArray();
		var check = new InspectorXmlExport(document, nodes);
		if (_Trailer != check._Trailer || !_Pages.SequenceEqual(check._Pages)) throw InvalidSelection();
		return nodes;
	}

	internal static string Version(Stream stream) {
		using var sha = SHA256.Create();
		return Convert.ToBase64String(sha.ComputeHash(stream));
	}

	internal bool Save(IDocumentEditor owner, string version, string target, Func<bool> current) {
		string source = owner.DocumentPath;
		void Check() {
			if (owner.IsDirty || owner.IsBusy || owner.DocumentPath != source || !current())
				throw new IOException("文档或选择已改变，请重新选择并导出。");
		}
		Check();
		using var save = DocumentSave.Confirm(owner, source, target, false);
		if (save == null) return false;
		using var held = File.OpenRead(source);
		if (Version(held) != version) throw new IOException("PDF 文件已更改，请重新打开后再导出。");
		using var pdf = PdfHelper.OpenPdfFile(source, true, false);
		if (pdf.NumberOfPages != _Count || pdf.IsRebuilt()) throw new InvalidDataException("无法确认 PDF 结构和页数。");
		Check();
		save.SaveVerified(path => Write(pdf, source, path), path => {
			Verify(pdf, source, path);
			Check();
		});
		return true;
	}

	void Write(PdfReader pdf, string source, string path) {
		var exporter = new PdfContentExport(new ExporterOptions { ExtractPageDictionary = true, ExportContentOperators = true });
		using var writer = XmlWriter.Create(path, new XmlWriterSettings {
			Encoding = new UTF8Encoding(false, true), Indent = true, CheckCharacters = true
		});
		writer.WriteStartElement(Constants.PdfInfo);
		writer.WriteAttributeString("xmlns", Constants.ContentPrefix, null, Constants.ContentNamespace);
		DocInfoExporter.WriteDocumentInfoAttributes(writer, source, _Count);
		if (_Trailer) exporter.ExportTrailer(writer, pdf);
		if (_Pages.Length != 0) exporter.ExportPage(pdf, writer, _Pages);
		writer.WriteEndElement();
	}

	void Verify(PdfReader pdf, string source, string path) {
		using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
		var error = new InvalidDataException("结构 XML 复读失败，未提交文件。");
		if (reader.MoveToContent() != XmlNodeType.Element || reader.Name != Constants.PdfInfo
			|| reader.LookupNamespace(Constants.ContentPrefix) != Constants.ContentNamespace
			|| reader.GetAttribute(Constants.Info.PageNumber) != _Count.ToString()
			|| reader.GetAttribute(Constants.Info.DocumentPath) != source) throw error;
		int index = 0;
		bool trailer = false, required = false;
		while (reader.Read()) {
			if (reader.NodeType != XmlNodeType.Element) continue;
			if (reader.Depth == 1) {
				if (required) throw error;
				if (reader.Name == "Trailer" && _Trailer && !trailer && index == 0) trailer = true;
				else if (reader.Name == C.Page && index < _Pages.Length) {
					int page = _Pages[index++];
					if (reader.GetAttribute(C.PageNumber) != page.ToString()
						|| reader.GetAttribute(C.ResourceID) != pdf.GetPageOrigRef(page).ToString()) throw error;
				}
				else throw error;
				required = true;
			}
			else if (reader.Depth == 2 && reader.Name == (index == 0 ? Constants.Catalog : C.Operators)) required = false;
		}
		if (required || trailer != _Trailer || index != _Pages.Length) throw error;
	}
}
