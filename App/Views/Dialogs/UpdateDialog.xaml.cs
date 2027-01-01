using System;
using System.Diagnostics;
using System.Windows;

namespace PDFPatcher.Views.Dialogs;

// 由检查更新的调用方提供结果；窗口自身不会发出请求。
public partial class UpdateDialog : Window
{
	static readonly int[] Intervals = [7, 14, 30, int.MaxValue];
	Uri _download;

	internal UpdateDialog() {
		InitializeComponent();
		_Interval.ItemsSource = new[] { "每 7 天", "每 14 天", "每 30 天", "不自动检查" };
		_Interval.SelectedIndex = Array.IndexOf(Intervals, AppContext.CheckUpdateInterval);
	}

	internal void SetResult(string message, string downloadUrl = null) {
		_InfoBox.Text = message;
		_DownloadButton.IsEnabled = Uri.TryCreate(downloadUrl, UriKind.Absolute, out _download)
			&& _download.Scheme is "http" or "https";
	}

	void Accept(object sender, RoutedEventArgs e) {
		if (_Interval.SelectedIndex >= 0) {
			int days = Intervals[_Interval.SelectedIndex];
			AppContext.CheckUpdateInterval = days;
			if (days != int.MaxValue) AppContext.CheckUpdateDate = DateTime.Today.AddDays(days);
		}
		DialogResult = true;
	}

	void Home(object sender, RoutedEventArgs e) => Open(Constants.AppHomePage);
	void Download(object sender, RoutedEventArgs e) {
		if (_DownloadButton.IsEnabled) Open(_download.AbsoluteUri);
	}
	internal static void Open(string url) {
		try { Process.Start(url); }
		catch (Exception ex) { Common.Dialogs.ShowError("无法打开网页", ex); }
	}
}
