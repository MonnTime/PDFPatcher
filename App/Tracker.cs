using System;
using System.ComponentModel;
using System.Diagnostics;
using PDFPatcher.Services;

namespace PDFPatcher
{
	static class Tracker
	{
		internal enum Category
		{
			Message = -1,
			ImportantMessage = -2,
			Error = -3,
			Alert = -4,
			Notice = -5,
			InputFile = -10,
			OutputFile = -11
		}

		static BackgroundWorker __Worker;
		// 旧处理器会自行捕获异常；在工作线程同步观察结果，避免等待界面消息队列。
		[field: ThreadStatic]
		internal static event Action<Category, string> MessageObserver;
		[ThreadStatic]
		internal static string TemporaryOutput;

		///<summary>指定后台工作进程。</summary>
		internal static void SetWorker(BackgroundWorker value) {
			__Worker = value;
		}

		internal static void TrackProgress(int progress) {
			ReportProgress(progress, null);
		}

		internal static void IncrementProgress(int progress) {
			ReportProgress(progress, "INC");
		}

		internal static void IncrementTotalProgress() {
			ReportProgress(1, "TINC");
		}

		// 已提交的结果不能因同时收到取消请求而丢失。下一项开始前再检查取消。
		internal static void ReportItem(ShellEventKind result) {
			if (__Worker?.IsBusy == true) {
				__Worker.ReportProgress(1, result);
			}
		}

		internal static void ReportCancellation() {
			ReportItem(ShellEventKind.Cancelled);
			TraceMessage(Category.Notice, "已经取消操作。");
		}
		internal static void SetProgressGoal(int goalNumber) {
			ReportProgress(goalNumber, "GOAL");
		}
		internal static void SetTotalProgressGoal(int goalNumber) {
			ReportProgress(goalNumber, "TGOAL");
		}
		internal static void DebugMessage(string message) {
			Debug.Write(DateTime.Now.ToString("HH:mm:ss.fff "));
			Debug.WriteLine(message);
		}
		internal static void TraceMessage(Category level, string message) {
			MessageObserver?.Invoke(level, message);
			Trace.Write(DateTime.Now.ToString("HH:mm:ss.fff "));
			Trace.WriteLine(message);
			var worker = __Worker;
			if (worker?.IsBusy == true && (TemporaryOutput == null || !message.Contains(TemporaryOutput))) {
				worker.ReportProgress((int)level, message);
			}
		}
		internal static void TraceMessage(string message) {
			TraceMessage(Category.Message, message);
		}
		internal static void TraceMessage(Exception exception) {
			TraceMessage(Category.Error, exception.Message);
#if DEBUG
			TraceMessage(Category.Message, exception.StackTrace);
#endif
		}

		static void ReportProgress(int progress, string category) {
			var worker = __Worker;
			if (worker == null) {
				return;
			}
			if (worker.CancellationPending) {
				throw new OperationCanceledException();
			}
			worker.ReportProgress(progress, category);
		}
	}

}
