using System;
using System.ComponentModel;
using PDFPatcher.Common;

namespace PDFPatcher.Services
{
	/// <summary>外壳从后台任务收到的事件类型。</summary>
	internal enum ShellEventKind
	{
		/// <summary>任务开始。</summary>
		Started,
		/// <summary>任务结束。</summary>
		Finished,
		Succeeded,
		Skipped,
		Failed,
		Cancelled,
		/// <summary>设置当前进度值。</summary>
		Progress,
		/// <summary>当前进度增量。</summary>
		ProgressDelta,
		/// <summary>设置当前进度目标值。</summary>
		ProgressGoal,
		/// <summary>总进度增量。</summary>
		TotalDelta,
		/// <summary>设置总进度目标值。</summary>
		TotalGoal,
		/// <summary>一条日志消息。</summary>
		Message
	}

	/// <summary>外壳事件的参数。</summary>
	sealed class ShellEventArgs : EventArgs
	{
		public ShellEventKind Kind { get; }
		public int Value { get; }
		public Tracker.Category Category { get; }
		public string Message { get; }

		public ShellEventArgs(ShellEventKind kind, int value, Tracker.Category category, string message) {
			Kind = kind;
			Value = value;
			Category = category;
			Message = message;
		}

		internal static ShellEventArgs FromProgress(ProgressChangedEventArgs e) {
			var value = e.ProgressPercentage;
			var kind = e.UserState switch {
				ShellEventKind result => result,
				"INC" => ShellEventKind.ProgressDelta,
				"GOAL" => ShellEventKind.ProgressGoal,
				"TINC" => ShellEventKind.TotalDelta,
				"TGOAL" => ShellEventKind.TotalGoal,
				null when value == 0 => ShellEventKind.Started,
				null => ShellEventKind.Progress,
				_ => ShellEventKind.Message
			};
			return new ShellEventArgs(kind, value, (Tracker.Category)value, e.UserState as string);
		}

		internal static ShellEventArgs Completion(RunWorkerCompletedEventArgs e) {
			if (e.Cancelled || e.Error is OperationCanceledException) {
				return new ShellEventArgs(ShellEventKind.Cancelled, 0, Tracker.Category.Notice, null);
			}
			return e.Error == null ? null : new ShellEventArgs(ShellEventKind.Message, 0, Tracker.Category.Error, e.Error.Message);
		}
	}

	/// <summary>
	/// 后台任务运行器。把 Tracker 报告的进度和日志转换为外壳事件。
	/// 新的 WPF 页面通过它启动后台任务。
	/// </summary>
	sealed class OperationRunner
	{
		/// <summary>收到进度或日志事件时触发。在界面线程上触发。</summary>
		public event EventHandler<ShellEventArgs> Reported;

		/// <summary>是否有任务正在运行。</summary>
		public bool IsBusy => _Worker?.IsBusy == true;

		BackgroundWorker _Worker;

		/// <summary>运行一个后台操作。</summary>
		/// <param name="doWork">在工作线程上执行的方法。</param>
		/// <param name="showMessage">可选的日志筛选，用于隐藏尚未提交的临时文件消息。</param>
		public void Run(Action doWork, Func<string, bool> showMessage = null) {
			if (IsBusy) {
				throw new InvalidOperationException("已有任务正在运行。");
			}
			var w = new BackgroundWorker {
				WorkerReportsProgress = true,
				WorkerSupportsCancellation = true
			};
			AppContext.Abort = false;
			w.DoWork += (s, e) => {
				w.ReportProgress(0);
				FileHelper.ResetOverwriteMode();
				doWork();
			};
			w.ProgressChanged += (s, e) => {
				var report = ShellEventArgs.FromProgress(e);
				if (report.Kind != ShellEventKind.Message || showMessage == null || showMessage(report.Message)) {
					Reported?.Invoke(this, report);
				}
				else if (report.Category == Tracker.Category.Error) {
					// 隐藏临时路径时仍须保留错误信号。
					Reported?.Invoke(this, new ShellEventArgs(ShellEventKind.Message, 0, Tracker.Category.Error, "处理临时输出时发生错误。"));
				}
			};
			w.RunWorkerCompleted += (s, e) => {
				if (ShellEventArgs.Completion(e) is { } result) {
					Reported?.Invoke(this, result);
				}
				_Report(ShellEventKind.Finished, 0);
			};
			_Worker = w;
			Tracker.SetWorker(w);
			w.RunWorkerAsync();
		}

		/// <summary>请求取消当前任务。</summary>
		public void Cancel() {
			AppContext.Abort = true;
			_Worker?.CancelAsync();
		}

		void _Report(ShellEventKind kind, int value) {
			Reported?.Invoke(this, new ShellEventArgs(kind, value, Tracker.Category.Message, null));
		}
	}
}
