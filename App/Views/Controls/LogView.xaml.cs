using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
			if (category is Tracker.Category.Alert or Tracker.Category.ImportantMessage) LinkOutput(line);
			_List.Items.Add(line);
			_List.ScrollIntoView(line);
		}

		static void LinkOutput(TextBlock line) {
			var text = line.Text;
			int start = text.IndexOf("<<", StringComparison.Ordinal);
			if (start < 0) return;
			start += 2;
			int end = text.IndexOf(">>", start, StringComparison.Ordinal);
			if (end <= start) return;
			var path = text.Substring(start, end - start);
			if (path.Length < 3 || path[1] != ':' || path[2] != '\\' || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return;
			var link = new Hyperlink(new Run(path));
			link.Click += (_, _) => {
				try {
					if (Directory.Exists(path) || File.Exists(path) && Path.GetExtension(path).ToLowerInvariant()
						is ".pdf" or ".xml" or ".txt" or ".png" or ".jpg" or ".jpeg" or ".tif" or ".tiff" or ".bmp")
						System.Diagnostics.Process.Start(path);
					else Common.Dialogs.ShowError("无法打开文件：" + path);
				}
				catch (Exception ex) { Common.Dialogs.ShowError("无法打开文件", ex); }
			};
			line.Inlines.Clear();
			line.Inlines.Add(new Run(text.Substring(0, start)));
			line.Inlines.Add(link);
			line.Inlines.Add(new Run(text.Substring(end)));
		}

		/// <summary>任务完成时的收尾处理。</summary>
		public void Complete() {
			if (_List.Items.Count > 0) {
				_List.ScrollIntoView(_List.Items[_List.Items.Count - 1]);
			}
		}
	}
}
