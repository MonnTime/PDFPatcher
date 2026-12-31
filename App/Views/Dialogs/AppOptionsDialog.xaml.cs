using System;
using System.Windows;
using System.Windows.Controls;
using ModernWpf;

namespace PDFPatcher.Views.Dialogs;

public partial class AppOptionsDialog : Window
{
	readonly bool _associated = ShellHelper.CheckPdfOpenWithAssociation();

	internal AppOptionsDialog() {
		InitializeComponent();
		Closed += (_, _) => ThemeManager.Current.ApplicationTheme = AppContext.Theme;
		_ThemeBox.SelectedIndex = AppContext.Theme switch {
			ApplicationTheme.Light => 1, ApplicationTheme.Dark => 2, _ => 0
		};
		_AddContextMenuBox.IsChecked = _associated;
		_DefaultOverwritePdfFileBox.IsChecked = AppContext.Editor.DefaultOverwriteDocument;
		LoadOptions(AppContext.SaveAppSettings, AppContext.LoadPartialPdfFile, AppContext.Encodings);
	}

	void LoadOptions(bool save, bool partial, EncodingOptions encodings) {
		_SaveAppSettingsBox.IsChecked = save;
		_LoadPartialFileBox.IsChecked = partial;
		_LoadEntireFileBox.IsChecked = !partial;
		static void Select(ComboBox box, string value) {
			box.ItemsSource = Constants.Encoding.EncodingNames;
			box.SelectedItem = value;
			if (box.SelectedIndex < 0) box.SelectedIndex = 0;
		}
		Select(_BookmarkEncodingBox, encodings.BookmarkEncodingName);
		Select(_DocInfoEncodingBox, encodings.DocInfoEncodingName);
		Select(_TextEncodingBox, encodings.TextEncodingName);
		Select(_FontNameEncodingBox, encodings.FontNameEncodingName);
	}

	void PreviewTheme(object sender, SelectionChangedEventArgs e) {
		ThemeManager.Current.ApplicationTheme = _ThemeBox.SelectedIndex switch {
			1 => ApplicationTheme.Light, 2 => ApplicationTheme.Dark, _ => null
		};
	}

	void Reset(object sender, RoutedEventArgs e) {
		_ThemeBox.SelectedIndex = 0;
		LoadOptions(true, false, new EncodingOptions());
	}

	void Accept(object sender, RoutedEventArgs e) {
		if (_CreateShortcut.IsChecked == true) {
			try { ShellHelper.CreateShortcut(); }
			catch (Exception ex) { Common.Dialogs.ShowError("无法创建桌面快捷方式", ex); return; }
		}
		if (_AddContextMenuBox.IsChecked != _associated) {
			if (_associated) ShellHelper.RemovePdfOpenWithAssociation();
			else ShellHelper.AddPdfOpenWithAssociation();
		}
		AppContext.SaveAppSettings = _SaveAppSettingsBox.IsChecked == true;
		AppContext.LoadPartialPdfFile = _LoadPartialFileBox.IsChecked == true;
		AppContext.Editor.DefaultOverwriteDocument = _DefaultOverwritePdfFileBox.IsChecked == true;
		AppContext.Encodings = new EncodingOptions {
			BookmarkEncodingName = (string)_BookmarkEncodingBox.SelectedItem,
			DocInfoEncodingName = (string)_DocInfoEncodingBox.SelectedItem,
			TextEncodingName = (string)_TextEncodingBox.SelectedItem,
			FontNameEncodingName = (string)_FontNameEncodingBox.SelectedItem
		};
		AppContext.Theme = ThemeManager.Current.ApplicationTheme;
		DialogResult = true;
	}
}
