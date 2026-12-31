using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Common;
using PDFPatcher.Model;

namespace PDFPatcher.Views.Dialogs;

internal partial class BookmarkInputDialog : Window
{
	internal enum Input { Zoom, Coordinates, Shift, Pattern }
	readonly Input _input;
	internal string Zoom => _Rate.Text.Trim();
	internal (string, float, bool, bool) Coordinates { get; private set; }
	internal (int, bool) Shift { get; private set; }
	internal MatchPattern Pattern { get; private set; }

	internal BookmarkInputDialog(Input input, bool following = false, MatchPattern pattern = null) {
		InitializeComponent();
		_input = input;
		(StackPanel panel, Control focus, string title) = input switch {
			Input.Zoom => (_Zoom, (Control)_Rate, "设置书签缩放比例"),
			Input.Coordinates => (_Coordinates, _Amount, "调整书签坐标"),
			Input.Shift => (_Shift, _Pages, "增加或减少页码"),
			_ => (_Pattern, _Expression, "自定义书签文本匹配模式")
		};
		Title = title;
		panel.Visibility = Visibility.Visible;
		_Rate.ItemsSource = new[] { "1", Constants.Coordinates.Unchanged, "4", "3", "2", "1.5", "1.3", "1.2", "0.9", "0.8", "0.5", "0.3", "0.2" };
		_Axis.ItemsSource = new[] { Constants.Coordinates.Top, Constants.Coordinates.Bottom, Constants.Coordinates.Left, Constants.Coordinates.Right };
		_Axis.SelectedIndex = 0;
		_Following.IsChecked = following;
		_Expression.Text = pattern?.Text ?? "";
		_Case.IsChecked = pattern?.MatchCase == true;
		_Full.IsChecked = pattern?.FullMatch == true;
		Loaded += (_, _) => {
			focus.Focus();
			if (focus is TextBox text) text.SelectAll();
		};
	}

	void Accept(object sender, RoutedEventArgs e) {
		switch (_input) {
			case Input.Zoom:
				if (Zoom != Constants.Coordinates.Unchanged && (!Zoom.TryParse(out float rate) || !(rate >= 0 && rate <= Single.MaxValue))) {
					_Error.Text = "请输入非负缩放倍数，或选择“保持不变”。";
					return;
				}
				break;
			case Input.Coordinates:
				if (!Decimal.TryParse(_Amount.Text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
					CultureInfo.InvariantCulture, out var amount) || amount < -1000 || amount > 1000 || Decimal.Round(amount, 2) != amount) {
					_Error.Text = "请输入 −1000 至 1000 之间的数值，最多两位小数。";
					return;
				}
				Coordinates = ((string)_Axis.SelectedItem, (float)amount, _Absolute.IsChecked == true, _Proportional.IsChecked == true);
				break;
			case Input.Shift:
				if (!Int32.TryParse(_Pages.Text, out int pages) || pages < -299999 || pages > 299999) {
					_Error.Text = "请输入 −299999 至 299999 之间的整数。";
					return;
				}
				Shift = (pages, _Following.IsChecked == true);
				break;
			case Input.Pattern:
				if (_Expression.Text.Length > 0) {
					try { _ = new Regex(_Expression.Text); }
					catch (ArgumentException ex) { _Error.Text = ex.Message; return; }
					Pattern = new MatchPattern(_Expression.Text, _Case.IsChecked == true, _Full.IsChecked == true, true);
				}
				break;
		}
		DialogResult = true;
	}
}
