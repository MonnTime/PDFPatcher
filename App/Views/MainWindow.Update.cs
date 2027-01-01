using System;
using System.Threading;
using System.Xml;
using PDFPatcher.Services;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views;

public partial class MainWindow
{
	readonly UpdateChecker _checker = new();
	CancellationTokenSource _checking;

	void CheckAutomatically() {
		var days = AppContext.CheckUpdateInterval;
		if (days is not (7 or 14 or 30) || AppContext.CheckUpdateDate >= DateTime.Today) return;
		// 旧配置可能缺少日期。首次只安排检查，避免载入不完整配置时立即联网。
		bool scheduled = AppContext.CheckUpdateDate != default;
		AppContext.CheckUpdateDate = DateTime.Today.AddDays(days);
		if (scheduled) RunCheck(null);
	}

	void ShowUpdate() {
		var dialog = new UpdateDialog { Owner = this };
		dialog.Loaded += (_, _) => RunCheck(dialog);
		dialog.ShowDialog();
	}

	async void RunCheck(UpdateDialog dialog) {
		_checking?.Cancel();
		using var cancel = _checking = new CancellationTokenSource(TimeSpan.FromSeconds(15));
		var owner = (System.Windows.Window)dialog ?? this;
		void Stop(object sender, EventArgs args) => cancel.Cancel();
		owner.Closed += Stop;
		try {
			var result = await _checker.Check(cancel.Token);
			cancel.Token.ThrowIfCancellationRequested();
			if (_Closing || !owner.IsVisible) return;
			if (dialog != null) dialog.SetResult(result.Message, result.Url);
			else if (result.Newer && !IsTaskBusy && IsEnabled && AppContext.CheckUpdateInterval != int.MaxValue) {
				var notice = new UpdateDialog { Owner = this };
				notice.SetResult(result.Message, result.Url);
				notice.ShowDialog();
			}
		}
		catch (Exception ex) {
			if (dialog?.IsVisible == true) {
				dialog.SetResult(ex is XmlException ? "版本信息文件格式错误，请稍候重试。"
					: cancel.IsCancellationRequested ? "检查新版本超时。" : "检查新版本失败：" + ex.Message);
			}
		}
		finally {
			owner.Closed -= Stop;
			if (_checking == cancel) _checking = null;
		}
	}
}
