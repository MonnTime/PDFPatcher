using System;
using System.Linq;
using System.Windows;
using PDFPatcher.Functions.Editor;

namespace PDFPatcher.Views.Dialogs;

public partial class ReaderOptionsDialog : Window
{
	internal ReaderOptionsDialog() {
		InitializeComponent();
		_DirectionBox.ItemsSource = new[] { "自动", "从上到下", "从右到左", "从左到右" };
		_ShowBookmarkBox.ItemsSource = new[] { "自动", "显示", "隐藏" };
		_ZoomRateBox.ItemsSource = new[] { "自动" }.Concat(ReaderOptions.ZoomModes);
		_BookmarkFontBox.ItemsSource = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n).ToArray();
		_BookmarkFontSizeBox.ItemsSource = new[] { "默认", "9", "10", "11", "12", "14", "16", "18", "20", "24" };
		LoadOptions(AppContext.Reader);
	}

	void Reset(object sender, RoutedEventArgs e) => LoadOptions(new ReaderOptions());
	void LoadOptions(ReaderOptions o) {
		_DirectionBox.SelectedIndex = (int)o.ContentDirection;
		_ShowBookmarkBox.SelectedIndex = (int)o.BookmarkState;
		_ZoomRateBox.Text = String.IsNullOrEmpty(o.Zoom) ? "自动" : o.Zoom;
		_ShowTextBorderBox.IsChecked = o.ShowTextBoder;
		_ShowAnnotationBox.IsChecked = o.HideAnnotation;
		_GrayScaleBox.IsChecked = o.GrayScale;
		_FullPageScrollBox.IsChecked = o.FullPageScroll;
		_BookmarkFontBox.Text = o.BookmarkFont ?? "";
		_BookmarkFontSizeBox.Text = o.BookmarkFontSize == 0 ? "默认" : o.BookmarkFontSize.ToString();
		_AutoEditNextBookmarkBox.IsChecked = o.ContinuousBookmarkEdit;
		_LocateOnBookmarkEditBox.IsChecked = o.LocateBookmarkOnEdit;
	}

	void Accept(object sender, RoutedEventArgs e) {
		var zoom = _ZoomRateBox.Text.Trim();
		float size = 0;
		if (_BookmarkFontSizeBox.Text is not ("默认" or "") && (!float.TryParse(_BookmarkFontSizeBox.Text, out size)
			|| float.IsNaN(size) || float.IsInfinity(size))) {
			Common.Dialogs.ShowError("请输入书签字号或选择默认。");
			return;
		}
		if (zoom != "自动" && !ReaderOptions.ZoomModes.Contains(zoom)
			&& (!int.TryParse(zoom.TrimEnd('%'), out int percent) || percent is < 1 or > 400)) {
			Common.Dialogs.ShowError("请选择缩放方式或输入 1% 至 400% 的整数比例。");
			return;
		}
		AppContext.Reader = new ReaderOptions {
			ContentDirection = (ContentDirection)Math.Max(0, _DirectionBox.SelectedIndex),
			BookmarkState = (BookmarkState)Math.Max(0, _ShowBookmarkBox.SelectedIndex),
			Zoom = zoom, ShowTextBoder = _ShowTextBorderBox.IsChecked == true,
			HideAnnotation = _ShowAnnotationBox.IsChecked == true, GrayScale = _GrayScaleBox.IsChecked == true,
			FullPageScroll = _FullPageScrollBox.IsChecked == true, BookmarkFont = _BookmarkFontBox.Text,
			BookmarkFontSize = size == 0 ? 0 : Math.Max(5, Math.Min(128, size)),
			ContinuousBookmarkEdit = _AutoEditNextBookmarkBox.IsChecked == true,
			LocateBookmarkOnEdit = _LocateOnBookmarkEditBox.IsChecked == true
		};
		DialogResult = true;
	}
}
