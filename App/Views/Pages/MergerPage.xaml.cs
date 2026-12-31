using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Dialogs;
using Forms = System.Windows.Forms;
using Row = PDFPatcher.ViewModels.MergerViewModel.Row;
using Prompt = PDFPatcher.Common.Dialogs;

namespace PDFPatcher.Views.Pages;

public partial class MergerPage : UserControl
{
	readonly MergerViewModel _Model;
	SourceItem Root => _Model.Root;
	bool Busy => !IsEnabled || AppContext.MainForm.IsTaskBusy;
	internal bool IsAddingFiles { get; private set; }
	Point? _Start;
	Row[] _Dragged;

	internal MergerPage(OperationRunner runner) {
		InitializeComponent();
		DataContext = _Model = new MergerViewModel(runner);
		_Target.SuggestFileName = () => Root.Items.Count == 0 ? null :
			Path.Combine(Root.Items[0].FolderName ?? "", "合并文件.pdf");
		_Target.HideMacros();
		_Individual.PreviewKeyDown += (_, e) => {
			if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
			e.Handled = true;
			RunDefaultAction();
		};
		Refresh();
	}

	Row[] Selected() {
		var selected = new HashSet<Row>(_Files.SelectedItems.Cast<Row>());
		return _Files.Items.Cast<Row>().Where(selected.Contains).ToArray();
	}

	void Refresh(params SourceItem[] selection) {
		_Model.Folded.IntersectWith(MergerViewModel.Tree(Root.Items));
		_Files.ItemsSource = _Model.Rows(Root).ToList();
		var select = new HashSet<SourceItem>(selection);
		if (select.Count == _Files.Items.Count && _Files.Items.Cast<Row>().All(r => select.Contains(r.Item))) _Files.SelectAll();
		else foreach (Row row in _Files.Items) if (select.Contains(row.Item)) _Files.SelectedItems.Add(row);
		if (_Files.SelectedItem != null) _Files.ScrollIntoView(_Files.SelectedItem);
		Statistics();
	}

	void Statistics() {
		var rows = _Files.SelectedItems;
		_Stats.Text = rows.Count == 0 ? $"顶层 {Root.Items.Count} 项，预计 {Root.Items.Sum(i => (long)i.RecursivePageCount)} 页"
			: $"选中 {rows.Count} 项，当前行合计 {rows.Cast<Row>().Sum(r => (long)r.Item.PageCount)} 页";
	}

	void Selection_Changed(object sender, SelectionChangedEventArgs e) => Statistics();
	bool Commit() => _Files.CommitEdit(DataGridEditingUnit.Cell, true) && _Files.CommitEdit(DataGridEditingUnit.Row, true);
	void Begin_Edit(object sender, DataGridBeginningEditEventArgs e) {
		if (e.Column == _Files.Columns[2] && ((Row)e.Row.Item).Item is not SourceItem.Pdf) e.Cancel = true;
	}
	void End_Edit(object sender, DataGridCellEditEndingEventArgs e) {
		if (e.EditAction != DataGridEditAction.Commit || e.Column != _Files.Columns[2]) return;
		var edited = (Row)e.Row.Item;
		var text = ((TextBox)e.EditingElement).Text;
		try {
			edited.Range = text;
			foreach (Row row in _Files.Items) if (row.Item is SourceItem.Folder) row.Changed();
			Statistics();
		}
		catch (ArgumentException ex) { e.Cancel = true; Prompt.ShowError(ex.Message); }
	}

	void Fold_Click(object sender, RoutedEventArgs e) {
		var item = ((Row)((Button)sender).DataContext).Item;
		if (!item.HasSubItems || Busy || !Commit()) return;
		if (!_Model.Folded.Remove(item)) _Model.Folded.Add(item);
		Refresh(item);
	}

	void Menu_Click(object sender, RoutedEventArgs e) {
		var button = (Button)sender;
		button.ContextMenu.PlacementTarget = button;
		button.ContextMenu.Placement = PlacementMode.Bottom;
		button.ContextMenu.IsOpen = true;
	}
	void Recent_Click(object sender, RoutedEventArgs e) {
		if (Busy) return;
		var folders = sender == _Folders;
		var history = folders ? AppContext.Recent.Folders : AppContext.Recent.SourcePdfFiles;
		if (history.Count == 0) { ExecuteCommand(folders ? "Folder" : Commands.Open); return; }
		var menu = new ContextMenu();
		foreach (var path in history) {
			var item = new MenuItem { Header = new TextBlock { Text = FileHelper.GetEllipticPath(path, 50) }, ToolTip = path };
			AutomationProperties.SetName(item, path);
			item.Click += (_, _) => AddFiles([path]);
			menu.Items.Add(item);
		}
		((Button)sender).ContextMenu = menu;
		Menu_Click(sender, e);
	}
	void Info_Opened(object sender, EventArgs e) {
		var text = _Info.Text;
		_Info.ItemsSource = AppContext.Recent.InfoDocuments.ToArray();
		_Info.Text = text;
	}

	(SourceItem Parent, int Index) Position(Row row) => row == null ? (Root, Root.Items.Count)
		: (row.Parent, row.Parent.Items.IndexOf(row.Item) + 1);

	internal void AddFiles(string[] paths, int? position = null) {
		if (Busy || paths.Length == 0 || !Commit()) return;
		var (parent, index) = Position(Selected().LastOrDefault());
		Load(paths, position.HasValue ? Root : parent, position ?? index, Keyboard.Modifiers == ModifierKeys.Control);
	}

	async void Load(string[] paths, SourceItem parent, int index, bool replace = false, bool list = false, Row[] reload = null) {
		if (Busy || paths.Length == 0) return;
		var shell = AppContext.MainForm.ShellBridge;
		IsAddingFiles = true;
		IsEnabled = false;
		bool cancelled = false;
		Exception error = null;
		try {
			shell.BeginFileLoad(() => cancelled = true, paths.Length);
			var files = paths.ToArray();
			if (reload == null) SourceItem.SortFileList(files);
			var added = new List<SourceItem>();
			foreach (var path in files) {
				if (list) added.AddRange(await MergeSourceList.Load(path, () => cancelled));
				else added.Add(await MergeSourceList.Read(path, () => cancelled));
			}
			if (cancelled) return;
			if (reload != null) {
				for (int i = 0; i < reload.Length; i++) {
					var original = reload[i].Item;
					original.Items.Clear();
					original.Items.AddRange(added[i].Items);
					added[i] = original;
				}
			}
			else if (replace) {
				Root.Items.Clear();
				Root.Items.AddRange(added);
			}
			else {
				parent.Items.InsertRange(index, added);
				_Model.Folded.Remove(parent);
			}
			foreach (var path in files) {
				if (!list && Directory.Exists(path)) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.Folders, path);
				else if (!list && FileHelper.HasExtension(path, ".pdf")) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, path);
				shell.FileLoaded(true);
			}
			Refresh(added.ToArray());
		}
		catch (OperationCanceledException) { cancelled = true; }
		catch (Exception ex) { error = ex; Prompt.ShowError("添加文件失败", ex); }
		finally {
			IsAddingFiles = false;
			IsEnabled = true;
			shell.EndFileLoad(cancelled, error);
		}
	}

	void EditSource(Row[] rows, string command) {
		var pdf = (rows.Length == 1 ? rows[0] : rows.FirstOrDefault(r => r == _Files.CurrentItem))?.Item as SourceItem.Pdf;
		var images = rows.Select(r => r.Item).OfType<SourceItem.Image>().ToArray();
		MergeSourceDialog dialog;
		if (pdf != null && command != "_SetCroppingOptions") dialog = new MergeSourceDialog(pdf);
		else if (images.Length != 0 && command != "_SetPdfOptions") {
			if (images.Any(i => !i.Cropping.Equals(images[0].Cropping)) &&
				!Prompt.ConfirmYesNo("选择的图片具有不同的设置，是否重置为统一的值？")) return;
			dialog = new MergeSourceDialog(images);
		}
		else { Prompt.ShowInfo("请先选择相应的源 PDF 或图片。"); return; }
		dialog.Owner = Window.GetWindow(this);
		if (dialog.ShowDialog() == true) Refresh(rows.Select(r => r.Item).ToArray());
	}

	void Move(Row[] rows, string command) {
		if (rows.Length == 0) return;
		var parent = rows[0].Parent;
		if (rows.Any(r => r.Parent != parent)) throw new ArgumentException("请选择同一级中的项目，或拖动到目标位置。");
		var first = parent.Items.IndexOf(rows[0].Item);
		var last = parent.Items.IndexOf(rows.Last().Item);
		if (command == "Out") {
			if (parent == Root) return;
			var (outer, index) = Position(_Files.Items.Cast<Row>().First(r => r.Item == parent));
			Refresh(_Model.Move(rows, outer, index, false));
		}
		else if (command == "In") {
			if (first == 0) return;
			var target = parent.Items[first - 1];
			Refresh(_Model.Move(rows, target, target.Items.Count, false));
		}
		else {
			var index = command == "Up" ? first - 1 : last + 2;
			if (index >= 0 && index <= parent.Items.Count) Refresh(_Model.Move(rows, parent, index, false));
		}
	}

	void Command_Click(object sender, RoutedEventArgs e) => ExecuteCommand((string)((FrameworkElement)sender).Tag);
	internal void RunDefaultAction() => ExecuteCommand(Commands.Action);
	internal void ExecuteCommand(string command, params string[] files) {
		if (Busy || !Commit()) return;
		try {
			var owner = Window.GetWindow(this);
			var rows = Selected();
			var selected = rows.Select(r => r.Item).ToArray();
			switch (command) {
				case Commands.Open:
					var filter = String.Join(";", Processor.PdfDocumentCreator.SupportedFileTypes.Select(ext => "*" + ext));
					var open = new OpenFileDialog { Title = "选择需要导入的图片文件或 PDF 文件", Multiselect = true,
						Filter = "PDF 和图片|" + filter + "|PDF 文件|*.pdf|所有文件|*.*" };
					if (open.ShowDialog(owner) == true) AddFiles(open.FileNames);
					return;
				case Commands.OpenFile: AddFiles(files); return;
				case "Folder":
					using (var folder = new Forms.FolderBrowserDialog { Description = "选择包含 PDF 或图片的文件夹" })
						if (folder.ShowDialog(new NativeDialogOwner(owner)) == Forms.DialogResult.OK) AddFiles([folder.SelectedPath]);
					return;
				case "Info":
					var info = new OpenFileDialog { Filter = "信息文件|*.xml;*.txt", Title = "选择 PDF 信息文件" };
					if (info.ShowDialog(owner) == true) _Info.Text = info.FileName;
					return;
				case Commands.LoadList:
					var load = new OpenFileDialog { Filter = Constants.FileExtensions.XmlFilter, Title = "加载文件列表" };
					if (load.ShowDialog(owner) == true && (Root.Items.Count == 0 || Prompt.ConfirmYesNo("加载后将替换当前列表，是否继续？")))
						Load([load.FileName], Root, 0, true, true);
					return;
				case Commands.SaveList:
					if (Root.Items.Count == 0) return;
					var save = new SaveFileDialog { Filter = Constants.FileExtensions.XmlFilter, DefaultExt = ".xml", OverwritePrompt = false,
						Title = "保存文件列表（保留路径、层级、书签及范围，不含图片处理设置）" };
					if (save.ShowDialog(owner) == true) MergeSourceList.Save(Root.Items, save.FileName, _Info.Text.Trim(),
						AppContext.MainForm.ShellBridge.OtherDocumentPaths(null));
					return;
				case Commands.Options: PatcherOptionsDialog.EditMerger(owner); return;
				case Commands.Action:
					if (Root.Items.Count == 0) { Prompt.ShowInfo("请添加用于生成 PDF 文件的图片或 PDF 源文件。"); return; }
					if (String.IsNullOrWhiteSpace(_Target.Text) && !_Target.BrowseFile()) return;
					_Model.Run(_Target.Text.Trim(), _Info.Text.Trim(), _Individual.IsChecked == true);
					return;
				case "_RefreshFolder":
					var folders = rows.Where(r => r.Item is SourceItem.Folder).ToArray();
					if (folders.Length > 0 && Prompt.ConfirmYesNo("刷新会重新读取所选文件夹并替换其子项，是否继续？"))
						Load(folders.Select(r => r.Item.FilePath.ToString()).ToArray(), Root, 0, reload: folders);
					return;
				case "_EditItemProperty": case "_SetPdfOptions": case "_SetCroppingOptions": EditSource(rows, command); return;
				case "_InsertEmptyPage":
					var (parent, index) = Position(rows.LastOrDefault());
					var blank = SourceItem.Create();
					parent.Items.Insert(index, blank);
					Refresh(blank);
					return;
				case "Up": case "Down": case "In": case "Out": Move(rows, command); return;
				case Commands.Delete:
					if (rows.Length == 0 && Root.Items.Count > 0 && Prompt.ConfirmYesNo("是否清空文件列表？")) Root.Items.Clear();
					foreach (var row in rows) row.Parent.Items.Remove(row.Item);
					Refresh();
					return;
				case Commands.SelectAllItems: _Files.SelectAll(); return;
				case Commands.SelectNone: _Files.UnselectAll(); return;
				case Commands.InvertSelection: Refresh(_Files.Items.Cast<Row>().Select(r => r.Item).Except(selected).ToArray()); return;
				case Commands.SelectAllFolders: case Commands.SelectAllImages: case Commands.SelectAllPdf:
					_Model.Folded.Clear();
					var kind = command == Commands.SelectAllPdf ? SourceItem.ItemType.Pdf :
						command == Commands.SelectAllFolders ? SourceItem.ItemType.Folder : SourceItem.ItemType.Image;
					Refresh(MergerViewModel.Tree(Root.Items).Where(i => i.Type == kind).ToArray());
					return;
				case Commands.ExpandAll: _Model.Folded.Clear(); break;
				case Commands.CollapseAll: _Model.Folded.UnionWith(MergerViewModel.Tree(Root.Items).Where(i => i.HasSubItems)); break;
				case Commands.Copy: case "_CopyFileName": case "_CopyBookmarkText":
					if (rows.Length == 0) rows = _Files.Items.Cast<Row>().ToArray();
					Clipboard.SetText(String.Join(Environment.NewLine, rows.Select(r => command switch {
						"_CopyFileName" => Path.GetFileNameWithoutExtension(r.Item.FileName),
						"_CopyBookmarkText" => r.Title,
						_ => r.Item is SourceItem.Folder ? r.Item.FilePath.ToString() : $"{r.Item.FilePath}\t{r.Title}\t{r.Range ?? "-"}\t{r.Pages}"
					})));
					return;
				case "_PasteBookmarkText":
					using (var reader = new StringReader(Clipboard.GetText())) {
						for (int i = Math.Max(0, _Files.SelectedIndex); i < _Files.Items.Count && reader.ReadLine() is string line; i++)
							((Row)_Files.Items[i]).Title = line;
					}
					break;
				case "_SetBookmarkTitle": foreach (var r in rows) r.Title = Path.GetFileNameWithoutExtension(r.Item.FileName); break;
				case "_ClearBookmarkTitle": foreach (var r in rows) r.Title = null; break;
				case "_BoldStyleButton": case "_ItalicStyleButton": case "_BookmarkColorButton":
					var marks = selected.Select(i => i.Bookmark).Where(b => b != null).ToArray();
					if (marks.Length == 0) return;
					if (command == "_BookmarkColorButton") {
						using var dialog = new Forms.ColorDialog { FullOpen = true };
						if (dialog.ShowDialog(new NativeDialogOwner(owner)) == Forms.DialogResult.OK) foreach (var mark in marks) mark.ForeColor = dialog.Color;
					}
					else {
						bool bold = command == "_BoldStyleButton";
						var value = !(bold ? marks[0].IsBold : marks[0].IsItalic);
						foreach (var mark in marks) if (bold) mark.IsBold = value; else mark.IsItalic = value;
					}
					break;
				default:
					if (!Enum.TryParse(command, out SourceItem.SortType sort)) return;
					Root.SortItems(sort, Keyboard.Modifiers != ModifierKeys.Control);
					break;
			}
			Refresh(selected);
		}
		catch (Exception ex) { Prompt.ShowError(ex.Message); }
	}

	void Files_KeyDown(object sender, KeyEventArgs e) {
		if (_Files.CurrentColumn == _Files.Columns[1] && InlineTextEdit.HandleEnter(e, Commit)) return;
		if (e.OriginalSource is TextBox) return;
		var command = (Keyboard.Modifiers, e.Key) switch {
			(ModifierKeys.None, Key.Delete) => Commands.Delete,
			(ModifierKeys.Control, Key.B) => "_BoldStyleButton",
			(ModifierKeys.Control, Key.I) => "_ItalicStyleButton",
			(ModifierKeys.Control, Key.C) => Commands.Copy,
			(ModifierKeys.Control, Key.V) => "_PasteBookmarkText",
			_ => null
		};
		if (command != null) { e.Handled = true; ExecuteCommand(command); }
	}

	DataGridRow Hit(object source) => ItemsControl.ContainerFromElement(_Files, source as DependencyObject) as DataGridRow;
	void Mouse_Down(object sender, MouseButtonEventArgs e) {
		_Start = null;
		var row = Hit(e.OriginalSource);
		if (row == null || _Files.Columns[0].GetCellContent(row)?.IsMouseOver != true) return;
		if (e.ClickCount == 2) { ExecuteCommand("_EditItemProperty"); e.Handled = true; }
		else _Start = e.GetPosition(_Files);
	}
	void Mouse_Move(object sender, MouseEventArgs e) {
		if (!_Start.HasValue || e.LeftButton != MouseButtonState.Pressed || Busy) return;
		var delta = e.GetPosition(_Files) - _Start.Value;
		if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
		_Start = null;
		if (_Files.SelectedItems.Count == 0 || !Commit()) return;
		_Dragged = Selected();
		try { DragDrop.DoDragDrop(_Files, new DataObject("PDFPatcher.MergeRows", true), DragDropEffects.Copy | DragDropEffects.Move); }
		finally { _Dragged = null; }
	}
	void Drag_Over(object sender, DragEventArgs e) {
		e.Handled = true;
		e.Effects = Busy ? DragDropEffects.None : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy :
			_Dragged == null || sender != _Files ? DragDropEffects.None :
			e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move;
	}
	void Info_Drop(object sender, DragEventArgs e) {
		e.Handled = true;
		if (!Busy && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths &&
			Path.GetExtension(paths[0]).ToLowerInvariant() is ".xml" or ".txt") _Info.Text = paths[0];
	}
	void Files_Drop(object sender, DragEventArgs e) {
		e.Handled = true;
		if (Busy || !Commit()) { e.Effects = DragDropEffects.None; return; }
		var hit = Hit(e.OriginalSource);
		var row = hit?.Item as Row;
		var (parent, index) = Position(row);
		if (row != null) {
			var point = e.GetPosition(hit);
			if (point.X > _Files.Columns[0].ActualWidth / 2) {
				parent = row.Item;
				index = point.Y < hit.ActualHeight / 2 ? 0 : parent.Items.Count;
			}
			else if (point.Y < hit.ActualHeight / 2) index--;
		}
		try {
			if (_Dragged != null) Refresh(_Model.Move(_Dragged, parent, index, e.KeyStates.HasFlag(DragDropKeyStates.ControlKey)));
			else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) Load(paths, parent, index);
		}
		catch (Exception ex) { Prompt.ShowError(ex.Message); }
	}
}
