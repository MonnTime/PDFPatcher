using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PDFPatcher.Common;
using PDFPatcher.Processor.ContentParser;

namespace PDFPatcher.Views.Inspector;
using Dialogs = PDFPatcher.Common.Dialogs;

internal sealed class StreamViewer : Window
{
	readonly TextBox _Plain = new() { IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
	readonly ContentControl _Content = new();
	readonly byte[] _Data;

	internal StreamViewer(byte[] data, Func<TextWithColorSpans> format) {
		SetResourceReference(StyleProperty, typeof(Window));
		_Data = data;
		Title = "查看流数据";
		Width = 820;
		Height = 560;
		WindowStartupLocation = WindowStartupLocation.CenterOwner;
		var encoding = new ComboBox { ItemsSource = new[] { "简体中文 (936)", "西欧 (1252)", "UTF-8", "十六进制" } };
		var reformat = new Button { Content = "重新排版", Visibility = format == null ? Visibility.Collapsed : Visibility.Visible };
		var copy = new Button { Content = "复制全部" };
		var tools = new WrapPanel { Children = { encoding, reformat, copy }, Margin = new Thickness(0, 0, 0, 6) };
		DockPanel.SetDock(tools, Dock.Top);
		_Content.FontFamily = new FontFamily("Consolas");
		Content = new DockPanel { Margin = new Thickness(10), Children = { tools, _Content } };
		string text = "";
		copy.Click += (_, _) => {
			try { Clipboard.SetText(text); }
			catch (Exception ex) { Dialogs.ShowError("无法复制流数据", ex); }
		};
		encoding.SelectionChanged += (_, _) => {
			if (encoding.SelectedIndex < 0) return;
			text = Decode(encoding.SelectedIndex);
			_Content.Content = _Plain;
			_Plain.Text = text;
			reformat.IsEnabled = true;
		};
		reformat.Click += (_, _) => {
			try {
				var result = format();
				_Content.Content = new ColoredLines(result);
				text = result.Text;
				reformat.IsEnabled = false;
				encoding.SelectedIndex = -1;
			}
			catch (Exception ex) { Dialogs.ShowError("无法重新排版", ex); }
		};
		encoding.SelectedIndex = 0;
	}

	string Decode(int index) {
		if (index == 3) return _Data.ToHexBinString(true, ' ', 0, _Data.Length);
		var encoding = index == 2 ? Encoding.UTF8 : Encoding.GetEncoding(index == 0 ? 936 : 1252);
		return Regex.Replace(encoding.GetString(_Data), "[\u0000-\u0008\u000B\u000C\u000E-\u001F\u0080-\u00FF]",
			m => "\\" + Convert.ToString(m.Value[0], 8).PadLeft(3, '0'));
	}

	// 行索引只存偏移。容器回收时为可见行生成 Run，避免为整个内容流创建 FlowDocument。
	internal sealed class ColoredLines : ListBox
	{
		readonly TextWithColorSpans _Result;
		readonly List<(int Start, int End, int Span)> _Lines = [];
		readonly Dictionary<PaletteIndex, Brush> _Brushes = [];

		internal ColoredLines(TextWithColorSpans result) {
			_Result = result;
			Background = Brushes.FloralWhite;
			VirtualizingPanel.SetIsVirtualizing(this, true);
			VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
			int span = 0;
			for (int start = 0; start < result.Text.Length;) {
				int end = result.Text.IndexOf('\n', start);
				if (end < 0) end = result.Text.Length;
				while (span < result.Spans.Count && result.Spans[span].Start + result.Spans[span].Length <= start) span++;
				_Lines.Add((start, end > start && result.Text[end - 1] == '\r' ? end - 1 : end, span));
				start = end + 1;
			}
			ItemsSource = _Lines;
		}

		protected override void PrepareContainerForItemOverride(DependencyObject element, object item) {
			base.PrepareContainerForItemOverride(element, item);
			var (start, end, span) = ((int, int, int))item;
			var line = new TextBlock { Foreground = Brushes.Black };
			int pos = start;
			for (int i = span; i < _Result.Spans.Count && _Result.Spans[i].Start < end; i++) {
				var s = _Result.Spans[i];
				if (pos < s.Start) {
					line.Inlines.Add(new Run(_Result.Text.Substring(pos, s.Start - pos)));
					pos = s.Start;
				}
				if (!_Brushes.TryGetValue(s.PaletteColor, out var brush)) {
					var c = s.PaletteColor.Color;
					brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
					brush.Freeze();
					_Brushes.Add(s.PaletteColor, brush);
				}
				int next = Math.Min(end, s.Start + s.Length);
				if (next > pos) line.Inlines.Add(new Run(_Result.Text.Substring(pos, next - pos)) { Foreground = brush });
				pos = Math.Max(pos, next);
			}
			if (pos < end) line.Inlines.Add(new Run(_Result.Text.Substring(pos, end - pos)));
			((ListBoxItem)element).Content = line;
		}
	}
}
