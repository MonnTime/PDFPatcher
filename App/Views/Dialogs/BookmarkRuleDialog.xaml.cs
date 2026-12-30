using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PDFPatcher.Model;
using PDFPatcher.Services;
using C = PDFPatcher.Model.AutoBookmarkCondition;
using Rule = PDFPatcher.AutoBookmarkOptions.LevelAdjustmentOption;

namespace PDFPatcher.Views.Dialogs;

public partial class BookmarkRuleDialog : Window
{
	internal BookmarkRuleDialog(Rule rule) {
		InitializeComponent();
		DataContext = rule;
		_Level.Value = rule.AdjustmentLevel;
		if (rule.Condition != null) Add(rule.Condition);
	}

	void Add_Click(object sender, RoutedEventArgs e) => Add(_Kind.SelectedIndex switch {
		0 => new C.FontNameCondition("SimSun", false),
		1 => new C.TextSizeCondition(0, 10),
		2 => new C.TextPositionCondition(1, -9999, 9999),
		3 => new C.PageRangeCondition(),
		_ => new C.TextCondition { Pattern = new MatchPattern("筛选条件", false, false, false) }
	});

	void Add(C condition) {
		if (condition is C.MultiCondition group) {
			foreach (var child in group.Conditions) Add(child);
			return;
		}
		var key = condition switch {
			C.FontNameCondition => "Font", C.TextSizeCondition => "Size", C.TextPositionCondition => "Position",
			C.PageRangeCondition => "Pages", _ => "Text"
		};
		var row = new DockPanel { DataContext = condition, Margin = new Thickness(0, 6, 0, 6) };
		var remove = new Button { Content = "移除" };
		remove.Click += (_, _) => _Conditions.Children.Remove(row);
		DockPanel.SetDock(remove, Dock.Right);
		row.Children.Add(remove);
		row.Children.Add(new Label { Content = condition.Name });
		row.Children.Add(new ContentControl { Content = condition, ContentTemplate = (DataTemplate)Resources[key],
			HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 8, 0) });
		_Conditions.Children.Add(row);
		row.Loaded += (_, _) => row.BringIntoView();
	}

	static bool Invalid(DependencyObject element) {
		if (Validation.GetHasError(element)) return true;
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
			if (Invalid(VisualTreeHelper.GetChild(element, i))) return true;
		return false;
	}

	void Ok_Click(object sender, RoutedEventArgs e) {
		try {
			if (Invalid(_Conditions) || !(_Level.Value >= Single.MinValue && _Level.Value <= Single.MaxValue))
				throw new ArgumentException("请输入有效的数值。");
			var group = new C.MultiCondition();
			foreach (var row in _Conditions.Children.Cast<DockPanel>()) group.Conditions.Add((C)row.DataContext);
			if (group.Conditions.Count == 0) throw new ArgumentException("请添加筛选条件。");
			AutoBookmarkBatch.ValidateCondition(group);
			var rule = (Rule)DataContext;
			group.IsInclusive = rule.Condition?.IsInclusive == true;
			rule.Condition = group.Conditions.Count == 1 ? group.Conditions[0] : group;
			rule.AdjustmentLevel = (float)_Level.Value;
			DialogResult = true;
		}
		catch (ArgumentException ex) { Common.Dialogs.ShowError(ex.Message); }
	}
}
