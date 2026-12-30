using System;
using System.Text;
using System.Windows;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views.Dialogs;

public partial class InfoOptionsDialog : Window
{
	internal static void Edit(Window owner) {
		var dialog = new InfoOptionsDialog { Owner = owner };
		if (dialog.ShowDialog() != true) return;
		var settings = (InfoSettings)dialog.DataContext;
		AppContext.Exporter = settings.Export;
		AppContext.Importer = settings.Import;
	}

	internal InfoOptionsDialog() {
		InitializeComponent();
		_Encoding.ItemsSource = new[] { Constants.Encoding.SystemDefault, "GB18030", "UTF-8", "UTF-16", "Big5" };
		_Unit.ItemsSource = Constants.Units.Names;
		LoadSettings(false);
	}

	void LoadSettings(bool reset) {
		var settings = new InfoSettings(reset);
		DataContext = settings;
		_Encoding.Text = settings.Export.Encoding;
		_Unit.SelectedItem = settings.Export.UnitConverter.Unit;
		_Keep.IsChecked = settings.Import.KeepPageLinks;
		_Replace.IsChecked = !settings.Import.KeepPageLinks;
	}

	void Reset_Click(object sender, RoutedEventArgs e) {
		if (Common.Dialogs.ConfirmYesNo("是否恢复信息文件的默认设置？")) LoadSettings(true);
	}

	void Accept_Click(object sender, RoutedEventArgs e) {
		var settings = (InfoSettings)DataContext;
		var name = _Encoding.Text.Trim();
		try {
			if (name != Constants.Encoding.SystemDefault) Encoding.GetEncoding(name);
			settings.Export.Encoding = name;
			settings.Export.UnitConverter.Unit = (string)_Unit.SelectedItem;
			settings.Import.KeepPageLinks = _Keep.IsChecked == true;
			DialogResult = true;
		}
		catch (ArgumentException) { Common.Dialogs.ShowError("请输入有效的字符编码并选择尺寸单位。"); }
	}
}
