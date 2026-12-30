using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Services;
using C = PDFPatcher.Model.AutoBookmarkCondition;
using F = PDFPatcher.Constants.Font;
using O = PDFPatcher.Constants.FontOccurrence;

namespace PDFPatcher.Views.Dialogs;

public partial class BookmarkFontsDialog : Window
{
	sealed record Row(string Name, float Size, int Count, int Page, string Example);
	internal List<C> Conditions { get; } = [];

	internal BookmarkFontsDialog(string path) {
		InitializeComponent();
		var doc = AutoBookmarkBatch.ReadXml(path);
		var rows = new List<Row>();
		foreach (XmlElement font in doc.DocumentElement.SelectNodes(F.DocumentFont + "/" + F.ThisName)) {
			var name = font.GetAttribute(F.Name);
			if (String.IsNullOrWhiteSpace(name)) continue;
			foreach (XmlElement size in font.SelectNodes(F.Size)) {
				if (!size.GetAttribute(F.Size).TryParse(out float value) || !(value > 0 && value <= Single.MaxValue)) continue;
				size.GetAttribute(O.Count).TryParse(out int count);
				size.GetAttribute(O.FirstPage).TryParse(out int page);
				rows.Add(new Row(name, value, count, page, size.GetAttribute(O.FirstText)));
			}
		}
		if (rows.Count == 0) throw new InvalidDataException("未找到字体统计，请先生成包含字体统计的 XML。");
		_Fonts.ItemsSource = rows.OrderByDescending(r => r.Count);
	}

	void Ok_Click(object sender, RoutedEventArgs e) {
		var seen = new HashSet<(string, float)>();
		foreach (Row row in _Fonts.SelectedItems) {
			var name = row.Name;
			if (_Mode.SelectedIndex > 0) name = name.Substring(name.IndexOf('+') + 1);
			if (_Mode.SelectedIndex == 2) name = name.Split('-', ',')[0];
			var size = _Size.IsChecked == true ? row.Size : 0;
			if (String.IsNullOrWhiteSpace(name) || !seen.Add((name, size))) continue;
			C condition = new C.FontNameCondition(name, _Mode.SelectedIndex == 0);
			if (size > 0) {
				var group = new C.MultiCondition(condition);
				group.Conditions.Add(new C.TextSizeCondition(size));
				condition = group;
			}
			Conditions.Add(condition);
		}
		if (Conditions.Count == 0) Common.Dialogs.ShowError("请选择字体及匹配方式。");
		else DialogResult = true;
	}
}
