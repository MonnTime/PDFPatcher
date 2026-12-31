using System;
using System.Windows;

namespace PDFPatcher.Views.Editor;

internal partial class PageLabelWindow : EditorToolWindow
{
	readonly int _page;
	readonly MuPDF.PageLabel _original;
	readonly Action<MuPDF.PageLabel, bool> _apply;

	internal PageLabelWindow(int page, MuPDF.PageLabel original, Action<MuPDF.PageLabel, bool> apply) {
		InitializeComponent();
		_page = page;
		_original = original;
		_apply = apply;
		_Page.Text = $"目标页面：第 {page} 页";
		_NumericStyleBox.ItemsSource = Constants.PageLabelStyles.Names;
		_NumericStyleBox.SelectedIndex = 0;
		if (!original.IsEmpty) {
			_PrefixBox.Text = original.Prefix;
			_NumericStyleBox.SelectedIndex = Array.IndexOf(Constants.PageLabelStyles.PdfValues, (char)original.NumericStyle);
			_StartAtBox.Value = original.StartAt;
			_RemoveLabelButton.IsEnabled = true;
		}
		Loaded += (_, _) => _PrefixBox.Focus();
	}

	void Cancel(object sender, RoutedEventArgs e) => Dismiss();
	void Apply(object sender, RoutedEventArgs e) {
		if (!CanEdit) return;
		_OkButton.Focus();
		bool remove = sender == _RemoveLabelButton;
		int index = _NumericStyleBox.SelectedIndex;
		double start = _StartAtBox.Value;
		if (!remove && (index < 0 || start != Math.Truncate(start))) {
			_Error.Text = "请选择编号格式并输入 1 至 99999 的整数。";
			return;
		}
		try {
			_apply(remove ? _original : new MuPDF.PageLabel(_page - 1, (int)start, _PrefixBox.Text,
				(MuPDF.PageLabelStyle)Constants.PageLabelStyles.PdfValues[index]), remove);
			Dismiss();
		}
		catch (Exception ex) { _Error.Text = "设置页码标签失败：" + ex.Message; }
	}
}
