using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace PDFPatcher.Views.Controls
{
	/// <summary>
	/// 日志面板。按消息类别以不同颜色显示日志行。
	/// </summary>
	public partial class LogView : UserControl
	{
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
			var brush = category switch {
				Tracker.Category.Error => "ErrorTextBrush",
				Tracker.Category.Alert => "AlertTextBrush",
				Tracker.Category.InputFile or Tracker.Category.OutputFile => "FileTextBrush",
				_ => null
			};
			var line = new TextBlock {
				Text = DateTime.Now.ToString("HH:mm:ss") + "  " + message,
				TextWrapping = TextWrapping.Wrap
			};
			if (brush != null) {
				line.SetResourceReference(TextBlock.ForegroundProperty, brush);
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
			link.SetResourceReference(Hyperlink.ForegroundProperty, "FileTextBrush");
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
