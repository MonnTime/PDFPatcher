using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PDFPatcher.Views.Dialogs;

public partial class ToolbarDialog : Window
{
	sealed class Row(ToolbarOptions.ButtonOption option)
	{
		public ToolbarOptions.ButtonOption Option => option;
		public string Name => option.GetToolkit().Name;
	}
	readonly ObservableCollection<Row> _rows = new();
	Point? _drag;

	internal ToolbarDialog() {
		InitializeComponent();
		_Show.IsChecked = AppContext.Toolbar.ShowGeneralToolbar;
		var copy = new ToolbarOptions();
		foreach (var b in AppContext.Toolbar.Buttons)
			copy.Buttons.Add(new ToolbarOptions.ButtonOption(b.ID, b.DisplayName, b.ShowText, b.Visible));
		copy.AddMissedButtons();
		foreach (var b in copy.Buttons) _rows.Add(new Row(b));
		_Items.ItemsSource = _rows;
	}

	void Reset(object sender, RoutedEventArgs e) {
		var defaults = new ToolbarOptions();
		defaults.Reset();
		_rows.Clear();
		foreach (var b in defaults.Buttons) _rows.Add(new Row(b));
	}

	bool Commit() => _Items.CommitEdit(DataGridEditingUnit.Cell, true) && _Items.CommitEdit(DataGridEditingUnit.Row, true);

	void StartDrag(object sender, MouseButtonEventArgs e) {
		_drag = e.OriginalSource is TextBlock { DataContext: Row } ? e.GetPosition(_Items) : null;
	}

	void Drag(object sender, MouseEventArgs e) {
		if (_drag is not Point start || e.LeftButton != MouseButtonState.Pressed || _Items.SelectedItem is not Row row
			|| System.Math.Abs(e.GetPosition(_Items).Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
		_drag = null;
		if (Commit()) DragDrop.DoDragDrop(_Items, row, DragDropEffects.Move);
	}

	void DropRow(object sender, DragEventArgs e) {
		if (e.Data.GetData(typeof(Row)) is not Row row || !_rows.Contains(row)) return;
		var target = ItemsControl.ContainerFromElement(_Items, e.OriginalSource as DependencyObject) as DataGridRow;
		int index = _rows.IndexOf(row);
		int next = target == null ? _rows.Count : target.GetIndex() + (e.GetPosition(target).Y > target.ActualHeight / 2 ? 1 : 0);
		_rows.Move(index, index < next ? next - 1 : next);
		_Items.SelectedItem = row;
		e.Handled = true;
	}

	void Move(object sender, RoutedEventArgs e) {
		int index = _Items.SelectedIndex;
		int next = index + (sender == _Up ? -1 : 1);
		if (index < 0 || next < 0 || next >= _rows.Count || !Commit()) return;
		_rows.Move(index, next);
		_Items.SelectedIndex = next;
		_Items.ScrollIntoView(_rows[next]);
	}

	void Accept(object sender, RoutedEventArgs e) {
		if (!Commit()) return;
		var toolbar = new ToolbarOptions { ShowGeneralToolbar = _Show.IsChecked == true };
		toolbar.Buttons.AddRange(_rows.Select(row => row.Option));
		AppContext.Toolbar = toolbar;
		DialogResult = true;
	}
}
