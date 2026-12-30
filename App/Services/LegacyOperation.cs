using System;

namespace PDFPatcher.Services;

// 旧 Worker 会捕获异常，且有些打开失败只弹框。每次调用只接受该项自己的结束消息。
internal static class LegacyOperation
{
	internal static void Run(Action action) {
		if (AppContext.Abort) {
			throw new OperationCanceledException();
		}
		bool success = false, skipped = false, cancelled = false, error = false;
		void Observe(Tracker.Category category, string message) {
			if (category == Tracker.Category.Error) {
				error = true;
			}
			else if (category == Tracker.Category.ImportantMessage) {
				skipped |= message.StartsWith("取消覆盖文件：", StringComparison.Ordinal);
				cancelled |= message == "已经取消操作。";
				success |= message.StartsWith("成功写入识别结果到文件：", StringComparison.Ordinal);
			}
			else if (category == Tracker.Category.Alert) {
				success |= message.StartsWith("成功", StringComparison.Ordinal)
					|| message.StartsWith("已完成导出信息文件到 ", StringComparison.Ordinal) || message == "分析文档完毕。";
				error |= message.Contains("页在识别过程中出现错误");
			}
		}
		Tracker.SetProgressGoal(0);
		Tracker.MessageObserver += Observe;
		try {
			action();
		}
		finally {
			Tracker.MessageObserver -= Observe;
		}
		if (cancelled || (!success && AppContext.Abort)) {
			throw new OperationCanceledException();
		}
		if (error) {
			Tracker.ReportItem(ShellEventKind.Failed);
		}
		else if (!success && !skipped) {
			Tracker.TraceMessage(Tracker.Category.Error, "当前文件未报告处理成功，请检查输入和输出。");
		}
		Tracker.ReportItem(success ? ShellEventKind.Succeeded : skipped ? ShellEventKind.Skipped : ShellEventKind.Failed);
	}
}
