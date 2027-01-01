using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PDFPatcher.Functions;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views;

public partial class MainWindow
{
	WindowState? _beforeFullScreen;
	WindowStatus _fullScreenRestore;
	WeakReference<IInputElement> _fullScreenFocus;
	GridLength _navigationWidth;
	Visibility _logVisibility;
	ResizeMode _previousResizeMode;
	WindowStyle _previousStyle;
	bool _previousTopmost;

	WindowStatus CaptureWindow() {
		if (_fullScreenRestore != null) return _fullScreenRestore;
		var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
		return new WindowStatus {
			Left = (int)Math.Round(bounds.Left), Top = (int)Math.Round(bounds.Top),
			Width = (int)Math.Round(bounds.Width), Height = (int)Math.Round(bounds.Height),
			State = WindowState == WindowState.Maximized ? SavedWindowState.Maximized : SavedWindowState.Normal
		};
	}

	void ExitFullScreen_Click(object sender, RoutedEventArgs e) {
		if (_beforeFullScreen != null) ToggleFullScreen();
	}

	void ToggleFullScreen() {
		var entering = _beforeFullScreen == null;
		var focus = Keyboard.FocusedElement;
		if (_beforeFullScreen is WindowState previous) {
			_beforeFullScreen = null;
			_fullScreenRestore = null;
			WindowState = WindowState.Normal;
			Topmost = _previousTopmost;
			WindowStyle = _previousStyle;
			ResizeMode = _previousResizeMode;
			WindowState = previous;
			if (focus == _ExitFullScreen || !IsKeyboardFocusWithin) _fullScreenFocus.TryGetTarget(out focus);
			_fullScreenFocus = null;
		}
		else {
			_fullScreenRestore = CaptureWindow();
			_beforeFullScreen = WindowState;
			_fullScreenFocus = new WeakReference<IInputElement>(focus);
			_navigationWidth = _NavigationColumn.Width;
			_logVisibility = _LogPanel.Visibility;
			_previousStyle = WindowStyle;
			_previousResizeMode = ResizeMode;
			_previousTopmost = Topmost;
			WindowState = WindowState.Normal;
			WindowStyle = WindowStyle.None;
			ResizeMode = ResizeMode.NoResize;
			WindowState = WindowState.Maximized;
			Topmost = true;
		}
		_NavigationColumn.Width = entering ? new GridLength(0) : _navigationWidth;
		_LogPanel.Visibility = entering ? Visibility.Collapsed : _logVisibility;
		_Navigation.Visibility = _PageHeader.Visibility = _StatusBar.Visibility = entering ? Visibility.Collapsed : Visibility.Visible;
		_ToolbarHost.Visibility = !entering && AppContext.Toolbar.ShowGeneralToolbar ? Visibility.Visible : Visibility.Collapsed;
		_ExitFullScreen.Visibility = entering ? Visibility.Visible : Visibility.Collapsed;
		if (_ReadyToExit) return;
		UpdateLayout();
		if (focus is UIElement { IsVisible: true, IsEnabled: true } element && Window.GetWindow(element) == this && element.Focus()) return;
		if (entering) _ExitFullScreen.Focus();
		else _Navigation.Focus();
	}

	void RefreshToolbar() {
		var toolbar = AppContext.Toolbar;
		toolbar.Buttons.RemoveAll(b => b == null);
		toolbar.RemoveInvalidButtons();
		_ShowToolbar.IsChecked = toolbar.ShowGeneralToolbar;
		_ToolbarHost.Visibility = toolbar.ShowGeneralToolbar && _beforeFullScreen == null ? Visibility.Visible : Visibility.Collapsed;
		_GeneralToolbar.Children.Clear();
		foreach (var option in toolbar.Buttons.Where(b => b.Visible)) {
			var tool = option.GetToolkit();
			var function = (Function)Enum.Parse(typeof(Function), tool.Identifier);
			var nav = _Navigation.Items.Cast<NavigationItem>().FirstOrDefault(n => n.Function == function);
			var content = new StackPanel { Orientation = Orientation.Horizontal };
			content.Children.Add(new ModernWpf.Controls.FontIcon { Glyph = nav?.IconGlyph ?? "\uE713", FontSize = 16 });
			var name = option.DisplayName ?? tool.Name;
			if (option.ShowText) content.Children.Add(new TextBlock { Text = name, Margin = new Thickness(6, 0, 0, 0) });
			var button = new Button {
				Tag = function, Content = content, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0),
				ToolTip = name + "：" + (function == Function.Ocr ? "识别扫描 PDF 文档中的文字" : tool.Description)
			};
			AutomationProperties.SetName(button, name);
			button.Click += (_, _) => SelectFunction(function);
			_GeneralToolbar.Children.Add(button);
		}
	}

	void Settings_Click(object sender, RoutedEventArgs e) {
		_Settings.ContextMenu.PlacementTarget = _Settings;
		_Settings.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
		_Settings.ContextMenu.IsOpen = true;
	}

	void Setting_Click(object sender, RoutedEventArgs e) {
		if (e.OriginalSource is MenuItem { Tag: string command }) ExecutePageCommand(command);
		_ShowToolbar.IsChecked = AppContext.Toolbar.ShowGeneralToolbar;
	}

	void SettingsCommand(string command) {
		try {
			switch (command) {
				case Commands.AppOptions:
					new Dialogs.AppOptionsDialog { Owner = this }.ShowDialog();
					break;
				case Commands.ShowGeneralToolbar:
					AppContext.Toolbar.ShowGeneralToolbar = !AppContext.Toolbar.ShowGeneralToolbar;
					RefreshToolbar();
					break;
				case Commands.CustomizeToolbar:
				case "_CustomizeToolbarCommand":
					if (new Dialogs.ToolbarDialog { Owner = this }.ShowDialog() == true) RefreshToolbar();
					break;
				case Commands.RestoreOptions:
					var open = new OpenFileDialog { Filter = Constants.FileExtensions.JsonFilter, Title = "加载程序配置" };
					if (open.ShowDialog(this) != true) return;
					if (!AppContext.Load(open.FileName)) {
						Common.Dialogs.ShowError("无法加载指定的配置文件。");
						return;
					}
					ModernWpf.ThemeManager.Current.ApplicationTheme = AppContext.Theme;
					(ActivePage as Pages.HomePage)?.Refresh();
					RefreshToolbar();
					foreach (var page in _Pages.Values.OfType<IResettableControl>()) page.Reload();
					ExecutePageCommand(Functions.Editor.EditorCommands.ApplyOptions);
					break;
				case Commands.SaveOptions:
					var save = new SaveFileDialog {
						Filter = Constants.FileExtensions.JsonFilter, FileName = Constants.AppName + "配置文件.json",
						DefaultExt = ".json", Title = "保存程序配置", OverwritePrompt = false
					};
					if (save.ShowDialog(this) != true) return;
					if (!save.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
						throw new ArgumentException("程序配置须保存为 JSON 文件。");
					using (var output = DocumentSave.Confirm(null, typeof(MainWindow).Assembly.Location, save.FileName, false)) {
						output?.SaveVerified(path => AppContext.Save(path, false, false, CaptureWindow()), path => {
							if (PowerJson.Json.Parse(File.ReadAllText(path)) is not System.Collections.Generic.IDictionary<string, object> data
								|| !data.ContainsKey("保存程序设置")) throw new IOException("无法复读导出的程序配置。");
						});
					}
					break;
			}
		}
		catch (Exception ex) { Common.Dialogs.ShowError("处理程序配置时出错", ex); }
	}
}
