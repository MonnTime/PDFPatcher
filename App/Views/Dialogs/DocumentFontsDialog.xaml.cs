using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;

namespace PDFPatcher.Views.Dialogs;

public partial class DocumentFontsDialog : Window
{
	sealed class FontRow(string name, int page, bool embedded) {
		public string Name { get; } = name;
		public int FirstPage { get; } = page;
		public bool Embedded { get; } = embedded;
		public int Count { get; set; }
	}

	internal string[] SelectedFonts { get; private set; }

	internal DocumentFontsDialog(string path) {
		InitializeComponent();
		_Source.Text = path ?? AppContext.Recent.SourcePdfFiles.FirstOrDefault() ?? String.Empty;
	}

	async void Scan_Click(object sender, RoutedEventArgs e) {
		_Config.IsEnabled = _Scan.IsEnabled = _Add.IsEnabled = _Source.IsEnabled = _Range.IsEnabled = false;
		_List.ItemsSource = null;
		_Progress.Value = 0;
		try {
			using var pdf = PdfHelper.OpenPdfFile(_Source.Text, false, false);
			PatchDocumentBatch.ValidateRange(_Range.Text, pdf.NumberOfPages);
			var pages = PageRangeCollection.Parse(_Range.Text, 1, pdf.NumberOfPages, true);
			_Progress.Maximum = pages.TotalPages;
			var fonts = new Dictionary<string, FontRow>();
			var seen = new HashSet<int>();
			int done = 0;
			foreach (var page in pages.SelectMany(r => r)) {
				if (done % 10 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
				if (!IsVisible) return;
				_Progress.Value = ++done;
				if (!seen.Add(page)) continue;
				foreach (var font in PdfDocumentFont.GetPageFontReferences(pdf.GetPageNRelease(page))) {
					var key = font.Resource?.GetAsName(PdfName.BASEFONT);
					if (key == null) continue;
					var name = PdfDocumentFont.RemoveSubsetPrefix(PdfHelper.GetPdfNameString(key, AppContext.Encodings.FontNameEncoding));
					if (!fonts.TryGetValue(name, out var row))
						fonts.Add(name, row = new FontRow(name, page, PdfDocumentFont.HasEmbeddedFont(font.Resource)));
					row.Count++;
				}
			}
			_List.ItemsSource = fonts.Values.ToList();
		}
		catch (Exception ex) { Common.Dialogs.ShowError("读取字体信息时出错", ex); }
		finally { _Config.IsEnabled = _Scan.IsEnabled = _Add.IsEnabled = _Source.IsEnabled = _Range.IsEnabled = true; }
	}

	void Config_Click(object sender, RoutedEventArgs e) {
		var encoding = AppContext.Encodings.FontNameEncodingName;
		if (new AppOptionsDialog { Owner = this }.ShowDialog() == true && encoding != AppContext.Encodings.FontNameEncodingName)
			_List.ItemsSource = null;
	}

	void Select_Click(object sender, RoutedEventArgs e) {
		if (_List.SelectedItems.Count == _List.Items.Count) _List.UnselectAll();
		else _List.SelectAll();
	}

	void Add_Click(object sender, RoutedEventArgs e) {
		SelectedFonts = _List.SelectedItems.Cast<FontRow>().Select(f => f.Name).ToArray();
		if (SelectedFonts.Length > 0) DialogResult = true;
		else Common.Dialogs.ShowInfo("请选择需要添加到替换列表的字体。");
	}
}
