using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Processor;
using Mode = PDFPatcher.Processor.BookmarkMatcher.MatcherType;

namespace PDFPatcher.Views.Dialogs;

internal partial class BookmarkSearchDialog : Window
{
	static Mode _lastMode;
	static bool _selectionOnly = true;
	readonly Controller _controller;
	readonly Func<bool> _canEdit;

	internal BookmarkSearchDialog(Controller controller, Func<bool> canEdit) {
		InitializeComponent();
		_controller = controller;
		_canEdit = canEdit;
		_Query.ItemsSource = AppContext.Recent.SearchPatterns;
		_Text.ItemsSource = AppContext.Recent.ReplacePatterns;
		if (_lastMode == Mode.Regex) _Regex.IsChecked = true;
		if (_lastMode == Mode.XPath) _XPath.IsChecked = true;
		if (!_selectionOnly) _All.IsChecked = true;
		_XPath.Checked += UpdateMode;
		_XPath.Unchecked += UpdateMode;
		UpdateMode(null, null);
		_Query.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => _Result.Text = ""));
		Loaded += (_, _) => _Query.Focus();
	}

	void UpdateMode(object sender, RoutedEventArgs e) {
		_Options.IsEnabled = _Replacement.IsEnabled = _Replace.IsEnabled = _XPath.IsChecked != true;
		_Result.Text = "";
	}
	void OnKey(object sender, KeyEventArgs e) {
		if (e.Key == Key.Escape) Close();
	}
	void Close_Click(object sender, RoutedEventArgs e) => Close();

	static void Remember(ComboBox box, List<string> history) {
		string text = box.Text;
		if (text.Length == 0) return;
		history.RemoveAll(s => String.Equals(s, text, StringComparison.OrdinalIgnoreCase));
		history.Insert(0, text);
		if (history.Count > 16) history.RemoveRange(16, history.Count - 16);
		box.Items.Refresh();
		box.Text = text;
	}

	void Run(object sender, RoutedEventArgs e) {
		if (!IsVisible || !_canEdit() || (sender == _Replace && !_Replace.IsEnabled)) return;
		if (_Query.Text.Length == 0) { _Result.Text = "请先输入查询关键字。"; return; }
		try {
			var mode = _XPath.IsChecked == true ? Mode.XPath : _Regex.IsChecked == true ? Mode.Regex : Mode.Normal;
			var matcher = BookmarkMatcher.Create(_Query.Text, mode, _Case.IsChecked == true, _Full.IsChecked == true);
			var tree = _controller.View.Bookmark;
			string result;
			if (sender == _Replace) {
				var count = Replace(matcher);
				result = count > 0 ? $"替换了 {count} 个匹配的书签。" : "没有替换任何书签。";
				Remember(_Text, AppContext.Recent.ReplacePatterns);
			}
			else if (sender == _Find) {
				var count = tree.SearchBookmarks(matcher).Count;
				result = count > 0 ? $"找到 {count} 个匹配的书签。" : "没有找到任何匹配的书签。";
				if (count > 0) tree.ActivateEditor();
			}
			else result = tree.SearchBookmark(matcher) == null ? "没有找到对应的书签。" : "";
			_lastMode = mode;
			_selectionOnly = _Selection.IsChecked == true;
			Remember(_Query, AppContext.Recent.SearchPatterns);
			_Result.Text = result;
		}
		catch (Exception ex) { _Result.Text = "查找或替换失败：" + ex.Message; }
	}

	int Replace(BookmarkMatcher matcher) {
		var tree = _controller.View.Bookmark;
		if (tree.GetItemCount() == 0) return 0;
		var targets = _Selection.IsChecked == true
			? tree.SelectedObjects.OfType<XmlElement>()
			: tree.GetBookmark(0).ParentNode.SelectNodes(".//" + Constants.Bookmark).OfType<XmlElement>();
		var undo = new UndoActionGroup();
		var processor = new ReplaceTitleTextProcessor(matcher, _Text.Text);
		try {
			foreach (var target in targets.ToArray()) undo.Add(processor.Process(target));
		}
		catch {
			undo.Undo();
			throw;
		}
		if (undo.Count == 0) return 0;
		_controller.Model.Undo.AddUndo(processor.Name, undo);
		var changed = undo.AffectedElements.ToList();
		tree.RefreshObjects(changed);
		return changed.Count;
	}
}
