using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Model;

namespace PDFPatcher.Views.Editor;

internal partial class InsertBookmarkWindow : EditorToolWindow
{
	readonly Action<string, int, float, InsertBookmarkPositionType, float> _insert;
	int _page;
	float _x;

	internal InsertBookmarkWindow(Action<string, int, float, InsertBookmarkPositionType, float> insert) {
		InitializeComponent();
		HideInsteadOfClose = true;
		_insert = insert;
		foreach (RadioButton mode in _Modes.Children) mode.MouseDoubleClick += (_, _) => Accept(null, null);
	}

	internal void Open(System.Drawing.Point anchor, int page, float x, float y, string title, bool child, string comment) {
		_page = page;
		_x = x;
		_PageLabel.Text = $"目标位置：第 {page} 页　方位：";
		_PositionBox.Value = Math.Round((double)y, 2);
		_TitleBox.Text = title;
		if (child) _Child.IsChecked = true;
		_CommentBox.Text = comment;
		ShowAt(anchor, true);
		_TitleBox.Focus();
		_TitleBox.SelectAll();
	}

	void Cancel(object sender, RoutedEventArgs e) => Dismiss();
	void Accept(object sender, RoutedEventArgs e) {
		if (!IsVisible) return;
		var selected = _Modes.Children.OfType<RadioButton>().First(r => r.IsChecked == true);
		var mode = (InsertBookmarkPositionType)Enum.Parse(typeof(InsertBookmarkPositionType), (string)selected.Tag);
		_OkButton.Focus(); // 提交 NumberBox 的输入
		if (!CanEdit || _TitleBox.Text.Length == 0 && mode != InsertBookmarkPositionType.Undefined) {
			_CommentBox.Text = "请确认文档空闲，书签标题不能为空。";
			_TitleBox.Focus();
			return;
		}
		if (double.IsNaN(_PositionBox.Value)) {
			_CommentBox.Text = "请输入目标方位。";
			_PositionBox.Focus();
			return;
		}
		try {
			_insert(_TitleBox.Text, _page, (float)Math.Round(_PositionBox.Value, 2), mode, _x);
			_After.IsChecked = true;
			Dismiss();
		}
		catch (Exception ex) { Common.Dialogs.ShowError("插入书签失败", ex); }
	}
}
