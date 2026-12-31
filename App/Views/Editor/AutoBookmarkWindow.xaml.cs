using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using Microsoft.Win32;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.Views.Dialogs;
using Setting = PDFPatcher.Functions.Editor.EditModel.AutoBookmarkSettings;
using WF = System.Windows.Forms;

namespace PDFPatcher.Views.Editor;

internal partial class AutoBookmarkWindow : EditorToolWindow, WF.IWin32Window
{
	readonly Controller _controller;
	List<Setting> StylesList => _controller.Model.TitleStyles;
	internal bool MergeTitles { get => _MergeAdjacentTitleBox.IsChecked == true; set => _MergeAdjacentTitleBox.IsChecked = value; }
	internal bool KeepBookmarks { get => _KeepExistingBookmarksBox.IsChecked == true; set => _KeepExistingBookmarksBox.IsChecked = value; }
	IntPtr WF.IWin32Window.Handle => new System.Windows.Interop.WindowInteropHelper(this).Handle;
	Point? _drag;

	sealed class Row(Setting style)
	{
		public Setting Style => style;
		public string Condition => $"字体为{style.FontName} 尺寸为{style.FontSize} {style.MatchPattern}";
		public BookmarkSettings Bookmark => style.Bookmark;
		public int[] Levels { get; } = Enumerable.Range(1, 10).ToArray();
		public int Level { get => style.Level; set { if (value is >= 1 and <= 10) style.Level = value; } }
		public Brush Ink => Bookmark.ForeColor is { A: > 0 } c
			? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)) : SystemColors.ControlTextBrush;
	}

	internal AutoBookmarkWindow(Controller controller) {
		_controller = controller;
		InitializeComponent();
		KeepOnDeactivate = true;
		foreach (var pattern in QuickSelectCommand.Patterns) Add(pattern.Name, pattern);
		_SetPatternMenu.Items.Add(new Separator());
		Add("自定义文本匹配模式…", "CustomPattern");
		Add("清除文本匹配模式", null);

		void Add(string name, object tag) {
			var item = new MenuItem { Header = name, Tag = tag };
			item.Click += SetPattern;
			_SetPatternMenu.Items.Add(item);
		}
	}

	internal void RefreshRows() {
		var selected = new HashSet<Setting>(_BookmarkConditionBox.SelectedItems.Cast<Row>().Select(r => r.Style));
		var rows = StylesList.Select(s => new Row(s)).ToArray();
		_BookmarkConditionBox.ItemsSource = rows;
		foreach (var row in rows) if (selected.Contains(row.Style)) _BookmarkConditionBox.SelectedItems.Add(row);
	}

	void Selected(object sender, SelectionChangedEventArgs e) =>
		_SetPatternMenu.IsEnabled = _RemoveButton.IsEnabled = _BookmarkConditionBox.SelectedItems.Count > 0;

	void SetPattern(object sender, RoutedEventArgs e) {
		if (!CanEdit || _BookmarkConditionBox.SelectedItem is not Row row) return;
		var tag = ((MenuItem)sender).Tag;
		var pattern = tag as MatchPattern;
		if (tag is "CustomPattern") {
			var dialog = new BookmarkInputDialog(BookmarkInputDialog.Input.Pattern, pattern: row.Style.MatchPattern) { Owner = this };
			if (dialog.ShowDialog() != true || !CanEdit) return;
			pattern = dialog.Pattern;
		}
		foreach (Row item in _BookmarkConditionBox.SelectedItems) item.Style.MatchPattern = pattern;
		RefreshRows();
	}

	void PickColor(object sender, RoutedEventArgs e) {
		if (!CanEdit) return;
		var b = ((Row)((Button)sender).DataContext).Bookmark;
		using var picker = new WF.ColorDialog { Color = b.ForeColor.A == 0 ? System.Drawing.Color.White : b.ForeColor };
		if (picker.ShowDialog(this) != WF.DialogResult.OK || !CanEdit) return;
		var color = picker.Color;
		b.ForeColor = color.ToArgb() == System.Drawing.Color.White.ToArgb() || color.ToArgb() == System.Drawing.Color.Black.ToArgb()
			? System.Drawing.Color.Transparent : color;
		RefreshRows();
	}

	void StartDrag(object sender, MouseButtonEventArgs e) {
		_drag = e.OriginalSource is TextBlock { DataContext: Row } ? e.GetPosition(this) : null;
	}
	void Drag(object sender, MouseEventArgs e) {
		if (_drag is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
		var d = e.GetPosition(this) - start;
		if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance) return;
		_drag = null;
		DragDrop.DoDragDrop(_BookmarkConditionBox, new DataObject(typeof(AutoBookmarkWindow), this), DragDropEffects.Move);
	}
	void Reorder(object sender, DragEventArgs e) {
		if (e.Data.GetData(typeof(AutoBookmarkWindow)) != this || !CanEdit) return;
		var target = ItemsControl.ContainerFromElement(_BookmarkConditionBox, e.OriginalSource as DependencyObject) as DataGridRow;
		var selected = new HashSet<Setting>(_BookmarkConditionBox.SelectedItems.Cast<Row>().Select(r => r.Style));
		int index = target == null ? StylesList.Count : target.GetIndex() + (e.GetPosition(target).Y > target.ActualHeight / 2 ? 1 : 0);
		var moving = StylesList.Where(selected.Contains).ToArray();
		index -= StylesList.Take(index).Count(selected.Contains);
		StylesList.RemoveAll(selected.Contains);
		StylesList.InsertRange(index, moving);
		RefreshRows();
	}

	void Remove(object sender, RoutedEventArgs e) {
		if (!CanEdit) return;
		foreach (Row row in _BookmarkConditionBox.SelectedItems) StylesList.Remove(row.Style);
		RefreshRows();
	}
	void Generate(object sender, RoutedEventArgs e) {
		if (!CanEdit) return;
		try { _controller.AutoBookmark(StylesList, MergeTitles, KeepBookmarks); }
		catch (Exception ex) { Common.Dialogs.ShowError("生成书签失败", ex); }
	}

	void LoadList(object sender, RoutedEventArgs e) {
		try {
			var dialog = new OpenFileDialog { Title = "请选择需要打开的自动书签格式列表", Filter = Constants.FileExtensions.XmlFilter };
			if (!CanEdit || dialog.ShowDialog(this) != true || !CanEdit) return;
			var styles = ReadStyles(dialog.FileName);
			StylesList.Clear();
			StylesList.AddRange(styles);
			RefreshRows();
		}
		catch (Exception ex) { Common.Dialogs.ShowError("加载自动书签格式列表时出现错误", ex); }
	}
	void SaveList(object sender, RoutedEventArgs e) {
		try {
			var dialog = new SaveFileDialog { Title = "请输入需要保存自动书签格式列表的文件名",
				Filter = Constants.FileExtensions.XmlFilter, DefaultExt = ".xml", OverwritePrompt = false };
			if (!CanEdit || dialog.ShowDialog(this) != true || !CanEdit) return;
			// 独立导出，预检须同时保护当前编辑器的 XML 和关联 PDF。
			using var save = DocumentSave.Confirm(null, _controller.Model.DocumentPath, dialog.FileName, false);
			save?.SaveVerified(WriteStyles, path => {
				if (ReadStyles(path).Count != StylesList.Count) throw new InvalidDataException("识别条件数量不一致。");
			});
		}
		catch (Exception ex) { Common.Dialogs.ShowError("保存自动书签格式列表时出现错误", ex); }
	}
	void WriteStyles(string path) {
		using var x = XmlWriter.Create(path);
		x.WriteStartElement("autoBookmark");
		foreach (var item in StylesList) {
			x.WriteStartElement("style");
			x.WriteAttributeString("fontName", item.FontName);
			x.WriteAttributeString("fontSize", item.FontSize.ToText());
			x.WriteAttributeString("level", item.Level.ToText());
			item.Bookmark.WriteXml(x);
			item.MatchPattern?.WriteXml(x);
			x.WriteEndElement();
		}
		x.WriteEndElement();
	}
	static List<Setting> ReadStyles(string path) {
		var doc = new XmlDocument { XmlResolver = null };
		using var input = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
		doc.Load(input);
		if (doc.DocumentElement?.Name != "autoBookmark") throw new InvalidDataException("不是自动书签格式列表。");
		var styles = new List<Setting>();
		foreach (XmlElement item in doc.DocumentElement.SelectNodes("*")) {
			if (item.Name != "style" || item["bookmark"] == null || !int.TryParse(item.GetAttribute("level"), out var level)
				|| level is < 1 or > 10 || !int.TryParse(item.GetAttribute("fontSize"), out var size))
				throw new InvalidDataException("识别条件无效。");
			var style = new Setting(level, item.GetAttribute("fontName"), size);
			using (var reader = new XmlNodeReader(item["bookmark"])) style.Bookmark.ReadXml(reader);
			if (item["pattern"] is XmlElement pattern) {
				using var reader = new XmlNodeReader(pattern);
				style.MatchPattern = new MatchPattern();
				style.MatchPattern.ReadXml(reader);
				style.MatchPattern.CreateMatcher();
			}
			styles.Add(style);
		}
		return styles;
	}
}
