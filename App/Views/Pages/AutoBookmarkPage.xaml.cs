using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Dialogs;
using Rule = PDFPatcher.AutoBookmarkOptions.LevelAdjustmentOption;

namespace PDFPatcher.Views.Pages;

public partial class AutoBookmarkPage : UserControl, IResettableControl, IDocumentSource
{
	readonly OperationRunner _Runner;
	AutoBookmarkViewModel Model => (AutoBookmarkViewModel)DataContext;
	Rule[] _Copied = [];
	Point? _Start;
	Rule _Dragged;

	internal AutoBookmarkPage(OperationRunner runner) {
		_Runner = runner;
		InitializeComponent();
		_Rules.PreviewMouseLeftButtonDown += (_, e) => _Start = Row(e.OriginalSource) != null ? e.GetPosition(_Rules) : null;
		Reload();
	}

	string IDocumentSource.DocumentPath => _Source.Text;
	internal void SetSource(string path) => _Source.SelectFiles([path]);
	internal void OpenFiles() => _Source.BrowseFile();

	void IResettableControl.Reset() {
		AppContext.AutoBookmarker = new AutoBookmarkOptions();
		Reload();
	}

	public void Reload() {
		DataContext = new AutoBookmarkViewModel(_Runner);
		var o = Model.Options;
		_Range.Text = o.PageRanges ?? String.Empty;
		_Size.Value = o.TitleThreshold;
		_Offset.Value = o.YOffset;
		_Distance.Value = o.MaxDistanceBetweenLines;
		_Top.Value = o.PageTopForLevel;
		_Direction.SelectedIndex = (int)o.WritingDirection;
	}

	void History_Opened(object sender, EventArgs e) {
		var text = _Target.Text;
		_Target.ItemsSource = AppContext.Recent.InfoDocuments.ToArray();
		_Target.Text = text;
	}

	void Browse_Click(object sender, RoutedEventArgs e) {
		try {
			var file = String.IsNullOrWhiteSpace(_Target.Text) ? Path.ChangeExtension(_Source.Files.FirstOrDefault(), ".xml") : _Target.Text;
			var dialog = new SaveFileDialog {
				Filter = "支持的信息文件 (*.xml,*.txt)|*.xml;*.txt|XML 信息文件 (*.xml)|*.xml|简易文本书签文件(*.txt)|*.txt",
				DefaultExt = ".xml", FileName = file, FilterIndex = file?.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) == true ? 3 : 1,
				OverwritePrompt = false, CheckPathExists = false
			};
			if (dialog.ShowDialog(Window.GetWindow(this)) == true) _Target.Text = dialog.FileName;
		}
		catch (Exception ex) { Common.Dialogs.ShowError("无法选择信息文件", ex); }
	}

	void AddPattern_Click(object sender, RoutedEventArgs e) {
		var item = new MatchPattern();
		Model.Patterns.Add(item);
		_Patterns.SelectedItem = item;
		_Patterns.ScrollIntoView(item);
		_Patterns.CurrentCell = new DataGridCellInfo(item, _Patterns.Columns[0]);
		_Patterns.BeginEdit();
	}
	void DeletePattern_Click(object sender, RoutedEventArgs e) {
		foreach (var item in _Patterns.SelectedItems.Cast<MatchPattern>().ToArray()) Model.Patterns.Remove(item);
	}
	void Clear_Click(object sender, RoutedEventArgs e) {
		if (Model.Patterns.Count > 0 && Common.Dialogs.ConfirmYesNo("是否清空文本过滤列表？")) Model.Patterns.Clear();
	}

	void Add_Click(object sender, RoutedEventArgs e) => Edit(-1);
	void Edit_Click(object sender, RoutedEventArgs e) {
		if (_Rules.SelectedIndex >= 0) Edit(_Rules.SelectedIndex);
	}
	void Edit(int index) {
		var rule = index < 0 ? new Rule() : AutoBookmarkViewModel.Clone(Model.Rules[index]);
		if (new BookmarkRuleDialog(rule) { Owner = Window.GetWindow(this) }.ShowDialog() != true) return;
		if (index < 0) Model.Rules.Add(rule);
		else Model.Rules[index] = rule;
		_Rules.SelectedItem = rule;
		_Rules.ScrollIntoView(rule);
	}

	void Import_Click(object sender, RoutedEventArgs e) {
		try {
			string path = _Target.Text;
			if (!File.Exists(path) || !path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
				var choose = new OpenFileDialog { Filter = "PDF 信息文件 (*.xml)|*.xml" };
				if (choose.ShowDialog(Window.GetWindow(this)) != true) return;
				path = choose.FileName;
			}
			var dialog = new BookmarkFontsDialog(path) { Owner = Window.GetWindow(this) };
			if (dialog.ShowDialog() == true)
				foreach (var condition in dialog.Conditions) Model.Rules.Add(new Rule { Condition = condition });
		}
		catch (Exception ex) { Common.Dialogs.ShowError("无法从信息文件加载字体信息", ex); }
	}

	void Delete_Click(object sender, RoutedEventArgs e) {
		if (_Rules.SelectedItems.Count > 0 && Common.Dialogs.ConfirmYesNo("是否删除选中的项？"))
			foreach (var item in _Rules.SelectedItems.Cast<Rule>().ToArray()) Model.Rules.Remove(item);
	}
	void Copy_Click(object sender, RoutedEventArgs e) =>
		_Copied = Model.Rules.Where(r => _Rules.SelectedItems.Contains(r)).Select(AutoBookmarkViewModel.Clone).ToArray();
	void Paste_Click(object sender, RoutedEventArgs e) {
		foreach (var item in _Copied) Model.Rules.Add(AutoBookmarkViewModel.Clone(item));
	}
	void Move_Click(object sender, RoutedEventArgs e) {
		int index = _Rules.SelectedIndex;
		int to = index + Int32.Parse((string)((Button)sender).Tag);
		if (index >= 0 && to >= 0 && to < Model.Rules.Count) Model.Rules.Move(index, to);
	}
	DataGridRow Row(object source) => ItemsControl.ContainerFromElement(_Rules, source as DependencyObject) as DataGridRow;
	void DragRule(object sender, MouseEventArgs e) {
		if (_Start is not Point start || e.LeftButton != MouseButtonState.Pressed || _Rules.SelectedItem is not Rule rule
			|| (e.GetPosition(_Rules) - start).Length < SystemParameters.MinimumVerticalDragDistance) return;
		_Start = null;
		_Dragged = rule;
		try { DragDrop.DoDragDrop(_Rules, new DataObject("PDFPatcher.BookmarkRule", true), DragDropEffects.Move); }
		finally { _Dragged = null; }
	}
	void DragFiles(object sender, DragEventArgs e) {
		e.Handled = true;
		e.Effects = AppContext.MainForm.IsTaskBusy ? DragDropEffects.None :
			e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy :
			_Dragged != null && Row(e.OriginalSource) != null ? DragDropEffects.Move : DragDropEffects.None;
	}
	void DropFiles(object sender, DragEventArgs e) {
		e.Handled = true;
		if (AppContext.MainForm.IsTaskBusy) return;
		if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) {
			var files = paths.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(f)).ToArray();
			if (files.Length > 0) _Source.SelectFiles(files);
			else if (paths.Length == 1 && Path.GetExtension(paths[0]).ToLowerInvariant() is ".xml" or ".txt") _Target.Text = paths[0];
		}
		else if (_Dragged != null && Model.Rules.Contains(_Dragged) && Row(e.OriginalSource) is DataGridRow row)
			Model.Rules.Move(Model.Rules.IndexOf(_Dragged), row.GetIndex());
	}

	void Generate_Click(object sender, RoutedEventArgs e) => RunDefaultAction();
	internal void RunDefaultAction() {
		if (_Runner.IsBusy || AppContext.MainForm.IsTaskBusy) return;
		try {
			_Generate.Focus();
			if (!_Patterns.CommitEdit(DataGridEditingUnit.Cell, true) || !_Patterns.CommitEdit(DataGridEditingUnit.Row, true))
				throw new ArgumentException("请完成文本过滤编辑。");
			if (new[] { _Size, _Offset, _Top, _Distance }.Any(n => Double.IsNaN(n.Value)) || _Top.Value != Math.Truncate(_Top.Value)
				|| _Direction.SelectedIndex < 0) throw new ArgumentException("请检查标题尺寸、行距、定位级别和排版方向。");
			var o = Model.Options;
			o.PageRanges = _Range.Text;
			o.TitleThreshold = (float)_Size.Value;
			o.YOffset = (float)_Offset.Value;
			o.PageTopForLevel = (int)_Top.Value;
			o.MaxDistanceBetweenLines = (float)_Distance.Value;
			o.WritingDirection = (WritingDirection)_Direction.SelectedIndex;
			Model.Run(_Source.Files, _Target.Text);
		}
		catch (Exception ex) { Common.Dialogs.ShowError(ex.Message); }
	}
}
