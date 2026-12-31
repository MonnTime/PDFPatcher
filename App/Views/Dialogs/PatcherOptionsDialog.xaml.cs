using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using NumberBox = ModernWpf.Controls.NumberBox;

namespace PDFPatcher.Views.Dialogs;

public partial class PatcherOptionsDialog : Window
{
	readonly string _Source;
	readonly NumberBox[] _Margins;
	readonly MergerOptionsPanel _Merge;
	bool _Loading;
	string _CopiedFont;
	PatcherOptions Options => (PatcherOptions)DataContext;
	const float Cm = Constants.Units.CmToPoint;

	internal static void Edit(Window owner, string source) {
		try {
			var dialog = new PatcherOptionsDialog(source) { Owner = owner };
			if (dialog.ShowDialog() == true) AppContext.Patcher = dialog.Options;
		}
		catch (Exception ex) {
			Common.Dialogs.ShowError("无法打开修改设置", ex);
		}
	}

	internal static void EditMerger(Window owner) {
		try {
			var dialog = new PatcherOptionsDialog(null, true) { Owner = owner };
			if (dialog.ShowDialog() == true) AppContext.Merger = (MergerOptions)dialog._Merge.DataContext;
		}
		catch (Exception ex) { Common.Dialogs.ShowError("无法打开合并设置", ex); }
	}

	internal PatcherOptionsDialog(string source) : this(source, false) { }

	internal static PatcherOptions EditSaveOptions(Window owner, string source, PatcherOptions options) {
		var dialog = new PatcherOptionsDialog(source, false, options) { Owner = owner, Title = "保存 PDF 选项" };
		dialog._Tabs.Items.Remove(dialog._MetadataTab);
		return dialog.ShowDialog() == true ? dialog.Options : options;
	}

	PatcherOptionsDialog(string source, bool merge) : this(source, merge, null) { }

	PatcherOptionsDialog(string source, bool merge, PatcherOptions editor) {
		_Source = source;
		InitializeComponent();
		_Margins = [_Top, _Bottom, _Left, _Right];
		foreach (var box in _Margins) box.ValueChanged += (_, _) => SyncMargins(box);
		_Paper.ItemsSource = PdfDocumentCreator.PaperSizes.Where(p => !p.PaperName.StartsWith("—", StringComparison.Ordinal))
			.GroupBy(p => p.PaperName).Select(g => g.First()).ToList();
		_Horizontal.ItemsSource = new[] { "水平居中", "左对齐", "右对齐" };
		_Vertical.ItemsSource = new[] { "垂直居中", "置顶", "置底" };
		_View.ItemsSource = Constants.PageLayoutType.Names;
		_Direction.ItemsSource = Constants.ViewerPreferencesType.DirectionType.Names;
		_Mode.ItemsSource = Constants.PageModes.Names;
		_BookmarkState.ItemsSource = new[] { "保持不变", "全部关闭", "全部打开", "打开首层" };
		_LabelStyle.ItemsSource = Constants.PageLabelStyles.Names;
		var filters = new Dictionary<PageFilterFlag, string> { [PageFilterFlag.NotSpecified] = "所有页面" };
		foreach (var parity in new[] { PageFilterFlag.NotSpecified, PageFilterFlag.Odd, PageFilterFlag.Even }) {
			foreach (var orientation in new[] { PageFilterFlag.NotSpecified, PageFilterFlag.Landscape, PageFilterFlag.Portrait }) {
				if ((parity | orientation) == 0) continue;
				filters[parity | orientation] = (parity == PageFilterFlag.Odd ? "单数" : parity == PageFilterFlag.Even ? "双数" : "")
					+ (orientation == PageFilterFlag.Landscape ? "横向" : orientation == PageFilterFlag.Portrait ? "纵向" : "") + "页";
			}
		}
		Choices(_Filter, filters);
		Choices(_Rotation, new Dictionary<int, string> { [0] = "不旋转", [90] = "向右 90°", [180] = "旋转 180°", [270] = "向左 90°" });
		Choices(_Chinese, new Dictionary<int, string> { [0] = "不改变", [1] = "简体转繁体", [-1] = "繁体转简体" });
		foreach (var col in new[] { _Numbers, _Letters, _Punctuation })
			Choices(col, new Dictionary<int, string> { [0] = "不改变", [1] = "半角转全角", [-1] = "全角转半角" });
		if (merge) {
			Title = "合并 PDF 文档选项";
			_Merge = new MergerOptionsPanel();
			foreach (var tab in new[] { _CleanupTab, _CompressionTab, _RangesTab, _FontsTab }) _Tabs.Items.Remove(tab);
			_Tabs.Items.Insert(0, new TabItem { Header = "文件及图片", Content = _Merge });
			_Tabs.SelectedIndex = 0;
			_Paper.ItemsSource = _Paper.Items.Cast<PaperSize>().Where(p => p.SpecialSize < SpecialPaperSize.AsSpecificPage).ToList();
			_Unit.IsEnabled = false;
			_UnitHint.Visibility = _MacroHint.Visibility = _Xmp.Visibility = Visibility.Collapsed;
			_SpecifyMetadata.Content = "指定文档属性（优先于信息文件）";
			_Scale.Content = "缩放源 PDF 内容适应页面";
			foreach (var box in _Margins) box.Minimum = 0;
			LoadMerger(MergerViewModel.Copy(AppContext.Merger));
			return;
		}
		foreach (var box in _Metadata.Children.OfType<DockPanel>().SelectMany(p => p.Children.OfType<TextBox>())) {
			box.ContextMenu = new ContextMenu();
			foreach (var text in new[] { Constants.FileNameMacros.FileName, Constants.FileNameMacros.FolderName }) {
				var insert = new MenuItem { Header = "插入" + text };
				insert.Click += (_, _) => { box.Focus(); box.SelectedText = text; };
				box.ContextMenu.Items.Add(insert);
			}
		}
		LoadOptions(PatcherViewModel.Copy(editor ?? AppContext.Patcher));
	}

	void LoadMerger(MergerOptions m) {
		_Merge.Load(m);
		// 共用编辑控件，只绑定合并选项副本中的布局、阅读方式、属性和标签。
		var shared = new PatcherOptions {
			UnifiedPageSettings = m.PageSettings, ViewerPreferences = m.ViewerPreferences, MetaData = m.MetaData
		};
		shared.PageLabels.AddRange(m.PageLabels);
		LoadOptions(shared);
		if (_Width.Value == 0) _Width.Value = 18;
		if (_Height.Value == 0) _Height.Value = 26.01;
	}

	static void Choices<T>(DataGridComboBoxColumn column, Dictionary<T, string> items) {
		column.SelectedValuePath = "Key";
		column.DisplayMemberPath = "Value";
		column.ItemsSource = items;
	}

	void LoadOptions(PatcherOptions p) {
		_Loading = true;
		DataContext = p;
		_Labels.ItemsSource = p.PageLabels;
		_Ranges.ItemsSource = p.PageSettings;
		_Fonts.ItemsSource = p.FontSubstitutions;
		_Leading.Value = p.RemoveLeadingCommandCount;
		_Trailing.Value = p.RemoveTrailingCommandCount;
		_Threshold.Value = p.BinaryImageThreshold;
		_UseThreshold.IsChecked = p.UseThresholdAlgorithm;
		_Dither.IsChecked = !p.UseThresholdAlgorithm;
		var v = p.ViewerPreferences;
		_View.SelectedIndex = Math.Max(0, _View.Items.IndexOf(v.InitialView));
		_Direction.SelectedIndex = Math.Max(0, _Direction.Items.IndexOf(v.Direction));
		_Mode.SelectedIndex = Math.Max(0, _Mode.Items.IndexOf(v.InitialMode));
		_BookmarkState.SelectedIndex = (int)v.CollapseBookmark;
		var page = p.UnifiedPageSettings;
		_Horizontal.SelectedIndex = (int)page.HorizontalAlign;
		_Vertical.SelectedIndex = (int)page.VerticalAlign;
		var m = page.Margins;
		_Unit.SelectedIndex = m.IsRelative ? 1 : 0;
		var scale = m.IsRelative ? 1 : Cm;
		_Top.Value = m.Top / scale;
		_Bottom.Value = m.Bottom / scale;
		_Left.Value = m.Left / scale;
		_Right.Value = m.Right / scale;
		_Width.Value = page.PaperSize.Width / Cm;
		_Height.Value = page.PaperSize.Height / Cm;
		_Paper.SelectedItem = _Paper.Items.Cast<PaperSize>().FirstOrDefault(s => s.PaperName == page.PaperSize.PaperName)
			?? _Paper.Items.Cast<PaperSize>().First(s => s.PaperName == "自定义");
		_Loading = false;
	}

	void Paper_Changed(object sender, SelectionChangedEventArgs e) {
		if (_Paper.SelectedItem is not PaperSize paper) return;
		if (!_Loading && paper.Width > 0 && paper.Height > 0) {
			_Width.Value = paper.Width / 100d;
			_Height.Value = paper.Height / 100d;
		}
		var size = paper.SpecialSize;
		_Height.IsEnabled = size == SpecialPaperSize.None;
		_Width.IsEnabled = _Height.IsEnabled || size == SpecialPaperSize.FixedWidthAutoHeight;
		_Rotate.IsEnabled = _Height.IsEnabled || size == SpecialPaperSize.AsFirstPage;
		_Scale.IsEnabled = _Horizontal.IsEnabled = size != SpecialPaperSize.AsPageSize;
		_Vertical.IsEnabled = _Horizontal.IsEnabled && size is not (SpecialPaperSize.FixedWidthAutoHeight
			or SpecialPaperSize.AsNarrowestPage or SpecialPaperSize.AsWidestPage);
	}

	void SyncMargins(NumberBox box) {
		if (_Loading || _Sync.IsChecked != true || Double.IsNaN(box.Value)) return;
		_Loading = true;
		foreach (var other in _Margins) other.Value = box.Value;
		_Loading = false;
	}

	void Reset_Click(object sender, RoutedEventArgs e) {
		if (Common.Dialogs.ConfirmYesNo(_Merge == null ? "是否还原修改设置？点击“确定”后生效。" : "是否还原合并设置？点击“确定”后生效。")) {
			_Sync.IsChecked = false;
			if (_Merge == null) LoadOptions(new PatcherOptions());
			else LoadMerger(new MergerOptions());
		}
	}

	void Accept_Click(object sender, RoutedEventArgs e) {
		try {
			_Accept.Focus();
			foreach (var grid in new[] { _Labels, _Ranges, _Fonts }) {
				if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
					throw new ArgumentException("请检查列表中正在编辑的内容。");
			}
			var p = Options;
			if (p.PageLabels.Any(l => l.PageNumber < 1 || l.StartPage < 1)
				|| p.PageLabels.GroupBy(l => l.PageNumber).Any(g => g.Count() > 1))
				throw new ArgumentException("页码标签的页码和起始编号应为正整数，实际页码不能重复。");
			foreach (var rule in p.PageSettings) PatchDocumentBatch.ValidateRange(rule.PageRanges, Int32.MaxValue);
			if (_Margins.Any(b => Double.IsNaN(b.Value)) || _Width.IsEnabled && !(_Width.Value > 0)
				|| _Height.IsEnabled && !(_Height.Value > 0)) throw new ArgumentException("请检查纸张尺寸和留白值。");
			if (new[] { _Leading, _Trailing, _Threshold }.Any(b => b.Value != Math.Truncate(b.Value)))
				throw new ArgumentException("指令数和黑白图片门限应为整数。");
			p.RemoveLeadingCommandCount = (int)_Leading.Value;
			p.RemoveTrailingCommandCount = (int)_Trailing.Value;
			p.BinaryImageThreshold = (byte)_Threshold.Value;
			p.UseThresholdAlgorithm = _UseThreshold.IsChecked == true;
			var v = p.ViewerPreferences;
			v.InitialView = Choice(_View, v.InitialView);
			v.Direction = Choice(_Direction, v.Direction);
			v.InitialMode = Choice(_Mode, v.InitialMode);
			v.CollapseBookmark = (BookmarkStatus)_BookmarkState.SelectedIndex;
			var page = p.UnifiedPageSettings;
			page.HorizontalAlign = (HorizontalAlignment)_Horizontal.SelectedIndex;
			page.VerticalAlign = (VerticalAlignment)_Vertical.SelectedIndex;
			page.PaperSize.PaperName = ((PaperSize)_Paper.SelectedItem).PaperName;
			if (_Width.IsEnabled) page.PaperSize.Width = (float)_Width.Value * Cm;
			if (_Height.IsEnabled) page.PaperSize.Height = (float)_Height.Value * Cm;
			var scale = _Unit.SelectedIndex == 1 ? 1 : Cm;
			page.Margins = new Margins((float)_Left.Value * scale, (float)_Top.Value * scale,
				(float)_Right.Value * scale, (float)_Bottom.Value * scale) { IsRelative = _Unit.SelectedIndex == 1 };
			_Merge?.Apply(p);
			DialogResult = true;
		}
		catch (ArgumentException ex) { Common.Dialogs.ShowError(ex.Message); }
	}

	static string Choice(ComboBox box, string previous) => box.SelectedIndex == 0 && previous == null ? null : (string)box.SelectedItem;

	static void Add<T>(DataGrid grid, T item) {
		if (!grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
		((List<T>)grid.ItemsSource).Add(item);
		grid.Items.Refresh();
		grid.SelectedItem = item;
		grid.ScrollIntoView(item);
	}

	static void Remove(DataGrid grid) {
		if (!grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
		var items = (System.Collections.IList)grid.ItemsSource;
		foreach (var item in grid.SelectedItems.Cast<object>().ToArray()) items.Remove(item);
		grid.Items.Refresh();
	}

	void AddLabel_Click(object sender, RoutedEventArgs e) => Add(_Labels, new PageLabel {
		PageNumber = Options.PageLabels.Select(l => l.PageNumber).DefaultIfEmpty().Max() + 1,
		StartPage = 1, Style = Constants.PageLabelStyles.Names[0]
	});
	void RemoveLabel_Click(object sender, RoutedEventArgs e) => Remove(_Labels);
	void AddRange_Click(object sender, RoutedEventArgs e) => Add(_Ranges, new PageBoxSettings());
	void RemoveRange_Click(object sender, RoutedEventArgs e) => Remove(_Ranges);
	void AddFont_Click(object sender, RoutedEventArgs e) {
		_Substitute.SetCurrentValue(CheckBox.IsCheckedProperty, true);
		Add(_Fonts, new FontSubstitution());
	}
	void RemoveFont_Click(object sender, RoutedEventArgs e) => Remove(_Fonts);
	void Characters_Click(object sender, RoutedEventArgs e) {
		if (!_Fonts.CommitEdit(DataGridEditingUnit.Row, true)) return;
		if (_Fonts.SelectedItem is not FontSubstitution font) {
			Common.Dialogs.ShowError("请先选择要编辑的字体。");
			return;
		}
		if (new FontCharactersDialog(font) { Owner = this }.ShowDialog() == true) _Fonts.Items.Refresh();
	}
	void CopyFont_Click(object sender, RoutedEventArgs e) => _CopiedFont = (_Fonts.SelectedItem as FontSubstitution)?.Substitution;
	void PasteFont_Click(object sender, RoutedEventArgs e) {
		if (String.IsNullOrEmpty(_CopiedFont) || !_Fonts.CommitEdit(DataGridEditingUnit.Row, true)) return;
		foreach (FontSubstitution f in _Fonts.SelectedItems) f.Substitution = _CopiedFont;
		_Fonts.Items.Refresh();
	}

	void Font_Loaded(object sender, RoutedEventArgs e) {
		var box = (ComboBox)sender;
		try {
			box.ItemsSource = FontUtility.InstalledFonts.Select(f => f.ToString()).ToArray();
		}
		catch (Exception ex) { Common.Dialogs.ShowError("无法列出系统字体，可手动输入替换字体", ex); }
	}

	void ListFonts_Click(object sender, RoutedEventArgs e) {
		var dialog = new DocumentFontsDialog(_Source) { Owner = this };
		if (dialog.ShowDialog() != true) return;
		var names = new HashSet<string>(Options.FontSubstitutions.Select(f => f.OriginalFont), StringComparer.CurrentCultureIgnoreCase);
		foreach (var name in dialog.SelectedFonts) {
			if (names.Add(name)) Add(_Fonts, new FontSubstitution { OriginalFont = name });
		}
		_Substitute.SetCurrentValue(CheckBox.IsCheckedProperty, true);
	}
}
