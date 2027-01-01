using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views.Pages;

public partial class HomePage : UserControl
{
	readonly Action<string> _open;

	internal HomePage(IEnumerable<NavigationItem> items, Action<Function> select, Action choose, Action<string> open) {
		InitializeComponent();
		_open = open;
		_HomeOpen.Click += (_, _) => choose();
		foreach (var item in items.Where(i => i.Function != Function.FrontPage)) {
			AddShortcut(item.Title, item.Function);
		}
		AddShortcut("程序配置", Function.Options);
		Loaded += (_, _) => Refresh();

		void AddShortcut(string title, Function function) {
			var button = new Button { Content = title, Tag = function, Margin = new Thickness(0, 0, 8, 8), MinWidth = 132 };
			button.Click += (_, _) => select(function);
			_Shortcuts.Children.Add(button);
		}
	}

	internal void Refresh() {
		_Recent.Children.Clear();
		var recent = AppContext.Recent;
		foreach (var path in recent.SourcePdfFiles.Concat(recent.InfoDocuments)
			.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase)) {
			var button = new Button {
				Content = new TextBlock { Text = path, TextTrimming = TextTrimming.CharacterEllipsis },
				ToolTip = path, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
				HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4)
			};
			button.Click += (_, _) => {
				if (File.Exists(path)) _open(path);
				else _Message.Text = "文件不存在或暂时无法访问：" + path;
			};
			_Recent.Children.Add(button);
		}
		_Message.Text = _Recent.Children.Count == 0 ? "暂无最近文件。" : "";
	}

	void Clean(object sender, RoutedEventArgs e) {
		if (!Common.Dialogs.ConfirmYesNo("清理无法访问的 PDF、信息文件和文件夹记录？暂时离线的路径也会被移除。不会删除文件。")) return;
		var recent = AppContext.Recent;
		AppContext.CleanUpInexistentFiles(recent.SourcePdfFiles);
		AppContext.CleanUpInexistentFiles(recent.InfoDocuments);
		AppContext.CleanUpInexistentFolders(recent.Folders);
		Refresh();
	}
}
