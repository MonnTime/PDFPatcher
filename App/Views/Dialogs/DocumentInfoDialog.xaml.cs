using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Processor;
using Info = PDFPatcher.Constants.Info;

namespace PDFPatcher.Views.Dialogs;

public partial class DocumentInfoDialog : Window
{
	readonly Dictionary<string, TextBox> _boxes = new();
	readonly EditModel _model;
	internal IUndoAction Changes { get; private set; }

	internal DocumentInfoDialog(EditModel model) {
		InitializeComponent();
		_model = model;
		var pdf = model.PdfDocument;
		var info = pdf.Info;
		_FilePathBox.Text = pdf.FilePath;
		_Details.Text = $"{pdf.PageCount} 页　创建：{PdfHelper.ParseDateTime(info.CreationDate)}　修改：{PdfHelper.ParseDateTime(info.ModificationDate)}";
		var existing = model.Document.DocumentElement[Info.ThisName];
		void Field(string name, string fallback) {
			var value = existing?.GetAttributeNode(name)?.Value ?? fallback ?? "";
			var box = new TextBox { Text = value, Tag = value };
			var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
			row.Children.Add(new Label { Content = name, Target = box, Width = 90 });
			row.Children.Add(box);
			_Fields.Children.Add(row);
			_boxes.Add(name, box);
		}
		Field(Info.Title, info.Title);
		Field(Info.Author, info.Author);
		Field(Info.Subject, info.Subject);
		Field(Info.Keywords, info.Keywords);
		Field(Info.Creator, info.Creator);
		Field(Info.Producer, info.Producer);
	}

	void Accept(object sender, RoutedEventArgs e) {
		try {
			foreach (var box in _boxes.Values) System.Xml.XmlConvert.VerifyXmlChars(box.Text);
		}
		catch (System.Xml.XmlException ex) {
			Common.Dialogs.ShowError("文档属性包含无效字符", ex);
			return;
		}
		var undo = new RestoreInfo(_model);
		foreach (var pair in _boxes) {
			if (pair.Value.Text == (string)pair.Value.Tag) continue;
			undo.Previous.Add(pair.Key, (string)pair.Value.Tag);
			_model.Document.InfoNode.SetAttribute(pair.Key, pair.Value.Text);
			Changes = undo;
		}
		DialogResult = true;
	}

	sealed class RestoreInfo(EditModel model) : IUndoAction
	{
		readonly int _revision = model.DocumentInfoRevision;
		readonly XmlElement _original = model.Document.DocumentElement[Info.ThisName]?.CloneNode(true) as XmlElement;
		internal Dictionary<string, string> Previous { get; } = new();
		public IEnumerable<XmlNode> AffectedElements => System.Array.Empty<XmlNode>();

		public bool Undo() {
			var document = model.Document;
			// 原位提交后，未指定的属性将回落到新 PDF，须显式恢复编辑前显示的值。
			if (_revision != model.DocumentInfoRevision) {
				foreach (var pair in Previous) document.InfoNode.SetAttribute(pair.Key, pair.Value);
			}
			else if (_original == null) document.DocumentElement.RemoveChild(document.InfoNode);
			else document.DocumentElement.ReplaceChild(_original, document.InfoNode);
			return true;
		}
	}
}
