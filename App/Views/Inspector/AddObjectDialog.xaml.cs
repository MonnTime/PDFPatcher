using System;
using System.Windows;
using MuPDF;
using PDFPatcher.Common;
using PDFPatcher.Model;

namespace PDFPatcher.Views.Inspector;

internal partial class AddObjectDialog : Window
{
	readonly PdfDictionary _Parent;
	internal string Key => _Name.Text;
	internal bool Indirect => _Indirect.IsChecked == true;
	internal PdfObject Value { get; private set; }

	internal AddObjectDialog(PdfDictionary parent) {
		InitializeComponent();
		_Parent = parent;
		_Kind.SelectionChanged += (_, _) => {
			_Value.Visibility = _Kind.SelectedIndex < 3 ? Visibility.Visible : Visibility.Collapsed;
			_Boolean.Visibility = _Kind.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
		};
		_Kind.SelectedIndex = 0;
		Loaded += (_, _) => _Name.Focus();
	}

	internal Document Document { get; set; }

	void Accept(object sender, RoutedEventArgs e) {
		try {
			if (String.IsNullOrWhiteSpace(Key) || Key.StartsWith("/") || Key.Contains("\0")) throw new FormatException("请输入有效的属性名称。");
			if (_Parent.ContainsKey(Key)) throw new FormatException("属性已存在，请直接编辑该属性。");
			var text = _Value.Text;
			Value = _Kind.SelectedIndex switch {
				0 => new PdfString(text),
				1 when !String.IsNullOrWhiteSpace(text) => new PdfName(text),
				2 when Int32.TryParse(text, out int i) => new PdfInteger(i),
				2 when text.TryParse(out float f) && !Single.IsInfinity(f) && !Single.IsNaN(f) => new PdfFloat(f),
				3 => _Boolean.IsChecked == true ? PdfBoolean.True : PdfBoolean.False,
				4 => Document.NewDictionary(0),
				5 => Document.NewArray(0),
				_ => throw new FormatException("请输入有效的属性值。")
			};
			DialogResult = true;
		}
		catch (Exception ex) { _Error.Text = ex.Message; }
	}
}

public partial class InspectorPage
{
	void AddChildNode(DocumentObject node) {
		var parent = node.TryGetPdfObject<PdfDictionary>();
		if (parent == null || node.OwnerDocument != _pdf || node.Type == PdfObjectType.GoToPage) return;
		var dialog = new AddObjectDialog(parent) { Owner = Window.GetWindow(this), Document = _pdf.Document };
		if (dialog.ShowDialog() != true) return;
		var value = dialog.Value;
		if (dialog.Indirect) {
			var id = _pdf.Document.CreateObject();
			_pdf.Document.UpdateObject(id, value);
			value = _pdf.Document.NewReference(id, 0);
		}
		parent[new PdfName(dialog.Key)] = value;
		IsDirty = true;
		node.PopulateChildren(true);
		Modified(node, true);
	}
}
