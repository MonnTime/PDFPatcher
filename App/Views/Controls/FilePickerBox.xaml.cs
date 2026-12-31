using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PDFPatcher.Common;
using Macros = PDFPatcher.Constants.FileNameMacros;

namespace PDFPatcher.Views.Controls
{
	/// <summary>带历史记录的源文件或输出文件选择框。</summary>
	public partial class FilePickerBox : UserControl
	{
		public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
			nameof(Text), typeof(string), typeof(FilePickerBox),
			new FrameworkPropertyMetadata(String.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
				(d, e) => ((FilePickerBox)d)._SelectedFiles = null));
		public static readonly DependencyProperty IsTargetProperty = DependencyProperty.Register(
			nameof(IsTarget), typeof(bool), typeof(FilePickerBox), new PropertyMetadata(false));
		public static readonly DependencyProperty FileFilterProperty = DependencyProperty.Register(
			nameof(FileFilter), typeof(string), typeof(FilePickerBox), new PropertyMetadata(Constants.FileExtensions.PdfFilter));

		public string Text {
			get => (string)GetValue(TextProperty);
			set => SetValue(TextProperty, value);
		}
		public bool IsTarget {
			get => (bool)GetValue(IsTargetProperty);
			set => SetValue(IsTargetProperty, value);
		}
		public string FileFilter {
			get => (string)GetValue(FileFilterProperty);
			set => SetValue(FileFilterProperty, value);
		}

		string[] _SelectedFiles;
		public bool Multiselect { get; set; }
		internal Func<string> SuggestFileName { get; set; }
		internal void HideMacros() => _Macros.Visibility = Visibility.Collapsed;
		public string[] Files => _SelectedFiles ?? (String.IsNullOrEmpty(Text) ? Array.Empty<string>() : new[] { Text });
		/// <summary>浏览确认后通知页面，便于批处理时将输出文件名改为模板。</summary>
		public event EventHandler BrowseSelectedFiles;
		List<string> History => IsTarget ? AppContext.Recent.TargetPdfFiles : AppContext.Recent.SourcePdfFiles;

		public FilePickerBox() {
			InitializeComponent();
			// 页面已有专用的拖放逻辑时，由页面优先处理。
			Loaded += (_, _) => {
				if (AllowDrop) return;
				AllowDrop = true;
				PreviewDragOver += FileDrag;
				PreviewDrop += FileDrag;
			};
			foreach (var macro in new[] {
				Macros.TitleProperty, Macros.AuthorProperty, Macros.SubjectProperty, Macros.KeywordsProperty,
				Macros.PageCount, Macros.PathName, Macros.FileName, Macros.FolderName
			}) {
				var item = new MenuItem { Header = "插入" + macro };
				item.Click += (s, e) => InsertMacro(macro);
				_MacroMenu.Items.Add(item);
			}
		}

		void FileDrag(object sender, DragEventArgs e) {
			if (!e.Data.GetDataPresent(DataFormats.FileDrop) || FileFilter != Constants.FileExtensions.PdfFilter) return;
			var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
			e.Handled = true;
			e.Effects = DragDropEffects.None;
			if (!IsEnabled || AppContext.MainForm?.IsTaskBusy == true || (e.AllowedEffects & DragDropEffects.Copy) == 0
				|| paths == null || paths.Length == 0 || (IsTarget || !Multiselect) && paths.Length != 1
				|| paths.Any(p => !p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || !File.Exists(p))) return;
			e.Effects = DragDropEffects.Copy;
			if (e.RoutedEvent != PreviewDropEvent) return;
			SelectFiles(paths);
			if (!IsTarget) BrowseSelectedFiles?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>由功能页在执行前调用，不记录尚未确认的输入或多选提示文字。</summary>
		public void AddHistoryItem() {
			if (_SelectedFiles == null) {
				AppContext.RecentItems.AddHistoryItem(History, Text);
			}
		}

		void PathBox_DropDownOpened(object sender, EventArgs e) {
			var history = History;
			if (!_PathBox.Items.Cast<string>().SequenceEqual(history)) {
				var text = Text;
				var files = _SelectedFiles;
				_PathBox.ItemsSource = history.ToArray();
				SetCurrentValue(TextProperty, text);
				_SelectedFiles = files;
			}
		}

		void Browse_Click(object sender, RoutedEventArgs e) => BrowseFile();

		public bool BrowseFile() {
			FileDialog dialog = IsTarget
				? new SaveFileDialog { OverwritePrompt = false }
				: new OpenFileDialog { Multiselect = Multiselect };
			dialog.Filter = FileFilter;
			var path = Text;
			if (FileHelper.IsPathValid(path) && Path.GetFileName(path).Length > 0) {
				dialog.FileName = path;
			}
			else if (IsTarget) {
				dialog.FileName = SuggestFileName?.Invoke() ?? String.Empty;
			}
			if (dialog.ShowDialog(Window.GetWindow(this)) != true) {
				return false;
			}
			var files = dialog.FileNames;
			SelectFiles(files);
			BrowseSelectedFiles?.Invoke(this, EventArgs.Empty);
			return true;
		}

		internal void SelectFiles(string[] files) {
			if (files.Length > 1) {
				SetCurrentValue(TextProperty, $"<选定了 {files.Length} 个文件>{Path.GetDirectoryName(files[0])}");
				_SelectedFiles = files;
			}
			else {
				SetCurrentValue(TextProperty, files[0]);
			}
		}

		void Macro_Click(object sender, RoutedEventArgs e) {
			_MacroMenu.PlacementTarget = (Button)sender;
			_MacroMenu.IsOpen = true;
		}

		void InsertMacro(string macro) {
			if (_PathBox.Template.FindName("PART_EditableTextBox", _PathBox) is TextBox editor) {
				var start = editor.SelectionStart;
				var length = editor.SelectionLength;
				editor.Focus();
				editor.Select(start, length);
				editor.SelectedText = macro;
				editor.Select(start + macro.Length, 0);
			}
		}
	}
}
