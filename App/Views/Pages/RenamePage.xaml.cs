using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Pages
{
	public partial class RenamePage : UserControl
	{
		readonly RenameViewModel _Model;
		Point? _DragStart;
		SourceItem.Pdf[] _DraggedItems;

		internal RenamePage(OperationRunner runner) {
			InitializeComponent();
			DataContext = _Model = new RenameViewModel(runner);
			_Target.SuggestFileName = () => {
				var source = _Files.Items.Cast<SourceItem.Pdf>().FirstOrDefault();
				return source == null ? null
					: FileHelper.GetNewFileNameFromSourceFile(source.FilePath.ToString(), Constants.FileExtensions.Pdf);
			};
			for (int i = 0; i < Constants.Encoding.EncodingNames.Length; i++) {
				var encoding = Constants.Encoding.Encodings[i];
				foreach (var menu in new ItemsControl[] { _EncodingMenu, _RefreshMenu }) {
					var item = new MenuItem { Header = Constants.Encoding.EncodingNames[i] };
					item.Click += (s, e) => Refresh(encoding);
					menu.Items.Add(item);
				}
			}
		}

		internal void OpenFiles() {
			if (!IsEnabled || AppContext.MainForm.IsTaskBusy) {
				return;
			}
			var dialog = new OpenFileDialog {
				Title = "选择需要处理的 PDF 文件", Filter = Constants.FileExtensions.PdfFilter, Multiselect = true
			};
			if (dialog.ShowDialog(Window.GetWindow(this)) == true) {
				AddFiles(dialog.FileNames);
			}
		}

		void Add_Click(object sender, RoutedEventArgs e) => OpenFiles();

		void Recent_Click(object sender, RoutedEventArgs e) {
			var files = AppContext.Recent.SourcePdfFiles;
			if (files.Count == 0) {
				OpenFiles();
				return;
			}
			var menu = new ContextMenu();
			foreach (var path in files) {
				var item = new MenuItem { Header = new TextBlock { Text = FileHelper.GetEllipticPath(path, 50) }, ToolTip = path };
				item.Click += (s, args) => AddFiles(new[] { path });
				menu.Items.Add(item);
			}
			((Button)sender).ContextMenu = menu;
			Menu_Click(sender, e);
		}

		void Menu_Click(object sender, RoutedEventArgs e) {
			var menu = ((Button)sender).ContextMenu;
			menu.PlacementTarget = (Button)sender;
			menu.Placement = PlacementMode.Bottom;
			menu.IsOpen = true;
		}

		// 仅从文件名列发起移动，让其他列保留文本编辑和多行选择行为。
		void Files_MouseDown(object sender, MouseButtonEventArgs e) {
			_DragStart = null;
			var row = ItemsControl.ContainerFromElement(_Files, e.OriginalSource as DependencyObject) as DataGridRow;
			if (row != null && _Files.Columns[0].GetCellContent(row)?.IsMouseOver == true) {
				_DragStart = e.GetPosition(_Files);
			}
		}

		void Files_MouseMove(object sender, MouseEventArgs e) {
			if (e.LeftButton != MouseButtonState.Pressed || !_DragStart.HasValue) {
				_DragStart = null;
				return;
			}
			var offset = e.GetPosition(_Files) - _DragStart.Value;
			if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance
				&& Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance) {
				return;
			}
			_DragStart = null;
			if (_Files.SelectedItems.Count == 0 || !CommitEdits()) {
				return;
			}
			var selected = new HashSet<SourceItem.Pdf>(_Files.SelectedItems.Cast<SourceItem.Pdf>());
			_DraggedItems = _Files.Items.Cast<SourceItem.Pdf>().Where(selected.Contains).ToArray();
			try {
				DragDrop.DoDragDrop(_Files, new DataObject("PDFPatcher.RenameRows", true), DragDropEffects.Move);
			}
			finally {
				_DraggedItems = null;
			}
		}

		void Files_DragOver(object sender, DragEventArgs e) {
			e.Effects = _DraggedItems != null ? DragDropEffects.Move
				: e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
			e.Handled = true;
		}

		void Files_Drop(object sender, DragEventArgs e) {
			e.Handled = true;
			if (AppContext.MainForm.IsTaskBusy) {
				e.Effects = DragDropEffects.None;
				return;
			}
			var row = ItemsControl.ContainerFromElement(_Files, e.OriginalSource as DependencyObject) as DataGridRow;
			var after = row != null && e.GetPosition(row).Y >= row.ActualHeight / 2 ? 1 : 0;
			if (_DraggedItems != null) {
				MoveRows(row == null ? _Files.Items.Count : row.GetIndex() + after);
			}
			else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) {
				var index = row == null ? _Model.Files.Count : _Model.Files.IndexOf((SourceItem.Pdf)row.Item) + after;
				AddFiles(paths.Where(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(p)).ToArray(), index);
			}
		}

		void MoveRows(int index) {
			// 以当前可见的排序为起点，手动调整后取消列排序。
			var rows = _Files.Items.Cast<SourceItem.Pdf>().ToList();
			var moving = new HashSet<SourceItem.Pdf>(_DraggedItems);
			index -= rows.Take(index).Count(moving.Contains);
			rows.RemoveAll(moving.Contains);
			rows.InsertRange(index, _DraggedItems);
			_Model.Files.Clear();
			var view = (ListCollectionView)CollectionViewSource.GetDefaultView(_Model.Files);
			view.CustomSort = null;
			foreach (var column in _Files.Columns) {
				column.SortDirection = null;
			}
			foreach (var item in rows) {
				_Model.Files.Add(item);
			}
			foreach (var item in _DraggedItems) {
				_Files.SelectedItems.Add(item);
			}
		}

		internal bool IsAddingFiles { get; private set; }

		async void AddFiles(string[] paths, int? position = null) {
			if (!IsEnabled || AppContext.MainForm.IsTaskBusy || paths.Length == 0 || !CommitEdits()) {
				return;
			}
			IsAddingFiles = true;
			IsEnabled = false;
			bool cancelled = false;
			Exception error = null;
			var shell = AppContext.MainForm.ShellBridge;
			try {
				shell?.BeginFileLoad(() => cancelled = true, paths.Length);
				var files = _Model.Files;
				if (_Model.AutoClear || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) {
					files.Clear();
				}
				var index = Math.Min(files.Count, position ?? (_Files.SelectedItem == null
					? files.Count : files.IndexOf((SourceItem.Pdf)_Files.SelectedItem) + 1));
				// 读取加密文档时旧代码可能弹出密码框，逐个在界面线程上处理。
				foreach (var path in paths) {
					await Dispatcher.Yield(DispatcherPriority.Background);
					if (cancelled) {
						break;
					}
					var pdf = SourceItem.Create(path) as SourceItem.Pdf;
					if (pdf != null) {
						files.Insert(index++, pdf);
						_Files.SelectedItem = pdf;
					}
					shell?.FileLoaded(pdf != null);
				}
				if (_Files.SelectedItem != null) {
					_Files.ScrollIntoView(_Files.SelectedItem);
				}
			}
			catch (Exception ex) {
				error = ex;
				Common.Dialogs.ShowError("添加文件失败", ex);
			}
			finally {
				IsAddingFiles = false;
				IsEnabled = true;
				shell?.EndFileLoad(cancelled, error);
			}
		}

		bool CommitEdits() => _Files.CommitEdit(DataGridEditingUnit.Cell, true)
			&& _Files.CommitEdit(DataGridEditingUnit.Row, true);

		void Refresh_Click(object sender, RoutedEventArgs e) => Refresh(AppContext.Encodings.DocInfoEncoding);

		void Refresh(Encoding encoding) {
			if (!CommitEdits()) {
				return;
			}
			if (_Files.SelectedItems.Count == 0) {
				_Files.SelectAll();
			}
			foreach (SourceItem.Pdf pdf in _Files.SelectedItems) {
				pdf.Refresh(encoding);
			}
			_Files.Items.Refresh();
		}

		void Files_KeyDown(object sender, KeyEventArgs e) {
			if (e.OriginalSource is TextBox) {
				return;
			}
			if (e.Key == Key.Delete) {
				Delete_Click(sender, e);
				e.Handled = true;
			}
			else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) {
				Copy_Click(sender, e);
				e.Handled = true;
			}
		}

		void Delete_Click(object sender, RoutedEventArgs e) {
			if (!CommitEdits() || !_Files.HasItems) {
				return;
			}
			if (_Files.SelectedItems.Count == 0 && Common.Dialogs.ConfirmYesNo("是否清空文件列表？")) {
				_Model.Files.Clear();
				return;
			}
			foreach (var item in _Files.SelectedItems.Cast<SourceItem.Pdf>().ToArray()) {
				_Model.Files.Remove(item);
			}
		}

		void Copy_Click(object sender, RoutedEventArgs e) {
			var text = new StringBuilder();
			foreach (SourceItem.Pdf pdf in _Files.SelectedItems) {
				var info = pdf.DocInfo;
				text.AppendLine(String.Join("\t", pdf.FilePath.ToString(), pdf.PageCount.ToString(),
					info.Title, info.Author, info.Subject, info.Keywords));
			}
			if (text.Length > 0) {
				try {
					Clipboard.SetText(text.ToString());
				}
				catch (System.Runtime.InteropServices.COMException ex) {
					Common.Dialogs.ShowError(ex.Message);
				}
			}
		}

		void SelectAll_Click(object sender, RoutedEventArgs e) => _Files.SelectAll();
		void SelectNone_Click(object sender, RoutedEventArgs e) => _Files.UnselectAll();

		void Invert_Click(object sender, RoutedEventArgs e) {
			var selected = _Files.SelectedItems.Cast<SourceItem.Pdf>().ToArray();
			_Files.SelectAll();
			foreach (var item in selected) {
				_Files.SelectedItems.Remove(item);
			}
		}

		void NaturalSort_Click(object sender, RoutedEventArgs e) => SortNames(true, false);
		void AlphaSort_Click(object sender, RoutedEventArgs e) => SortNames(false, false);

		void Files_Sorting(object sender, DataGridSortingEventArgs e) {
			if (e.Column == _Files.Columns[0]) {
				e.Handled = true;
				SortNames(true, e.Column.SortDirection == ListSortDirection.Ascending);
			}
		}

		void SortNames(bool natural, bool descending) {
			if (!CommitEdits()) {
				return;
			}
			var view = (ListCollectionView)CollectionViewSource.GetDefaultView(_Model.Files);
			view.CustomSort = Comparer<SourceItem.Pdf>.Create((a, b) => {
				var result = natural ? FileHelper.NumericAwareComparePath(a.FileName, b.FileName)
					: String.Compare(a.FileName, b.FileName, StringComparison.CurrentCulture);
				return descending ? -result : result;
			});
			foreach (var column in _Files.Columns) {
				column.SortDirection = null;
			}
			_Files.Columns[0].SortDirection = descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
		}

		void Target_Selected(object sender, EventArgs e) {
			if (_Model.Files.Count > 1) {
				var path = _Target.Text;
				// 模板包含尖括号，不能将其传给 .NET Framework 的 Path.Combine。
				_Target.SetCurrentValue(Controls.FilePickerBox.TextProperty,
					path.Substring(0, path.LastIndexOf(Path.DirectorySeparatorChar) + 1)
					+ Constants.FileNameMacros.FileName + Path.GetExtension(path));
			}
		}

		void Preview_Click(object sender, RoutedEventArgs e) {
			if (CommitEdits() && _Model.Validate()) {
				new RenamePreviewDialog {
					Owner = Window.GetWindow(this),
					DataContext = _Model.Preview(_Files.Items.Cast<SourceItem.Pdf>())
				}.ShowDialog();
			}
		}

		void Rename_Click(object sender, RoutedEventArgs e) => RunDefaultAction();

		internal void RunDefaultAction() {
			if (AppContext.MainForm.IsTaskBusy || !CommitEdits()) {
				return;
			}
			if (String.IsNullOrWhiteSpace(_Model.Template) && !_Target.BrowseFile()) {
				return;
			}
			if (_Model.Validate()) {
				_Model.Rename(_Files.Items.Cast<SourceItem.Pdf>().ToList());
			}
		}
	}
}
