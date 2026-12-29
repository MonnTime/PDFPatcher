using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PDFPatcher.Views.Controls
{
	/// <summary>
	/// 日志面板。按消息类别以不同颜色显示日志行。
	/// </summary>
	public partial class LogView : UserControl
	{
		static readonly Brush ErrorBrush = Brushes.Red;
		static readonly Brush AlertBrush = Brushes.Green;
		static readonly Brush FileBrush = Brushes.Blue;

		public LogView() {
			InitializeComponent();
		}

		/// <summary>清空日志。</summary>
		public void Clear() {
			_List.Items.Clear();
		}

		/// <summary>追加一条日志。</summary>
		/// <param name="category">消息类别。</param>
		/// <param name="message">消息内容。</param>
		internal void Append(Tracker.Category category, string message) {
			if (message == null) {
				return;
			}
			Brush brush = null;
			switch (category) {
				case Tracker.Category.Error: brush = ErrorBrush; break;
				case Tracker.Category.Alert: brush = AlertBrush; break;
				case Tracker.Category.InputFile:
				case Tracker.Category.OutputFile: brush = FileBrush; break;
			}
			var line = new TextBlock {
				Text = DateTime.Now.ToString("HH:mm:ss") + "  " + message,
				TextWrapping = TextWrapping.Wrap
			};
			if (brush != null) {
				line.Foreground = brush;
			}
			_List.Items.Add(line);
			_List.ScrollIntoView(line);
		}

		/// <summary>任务完成时的收尾处理。</summary>
		public void Complete() {
			if (_List.Items.Count > 0) {
				_List.ScrollIntoView(_List.Items[_List.Items.Count - 1]);
			}
		}
	}
}
