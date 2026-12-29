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
			// 与旧 MainForm.Worker_DoWork 的顺序一致：先报告 0 表示任务开始
			w.DoWork += (s, e) => {
				w.ReportProgress(0);
				FileHelper.ResetOverwriteMode();
				AppContext.Abort = false;
				doWork();
			};
			// 与旧 MainForm.Worker_ProgressChanged 的约定一致：UserState 为 INC/GOAL/TINC/TGOAL 时是进度事件，
			// 否则负的 ProgressPercentage 是 Tracker.Category，表示一条日志消息
			w.ProgressChanged += (s, e) => {
				var state = e.UserState as string;
				var value = e.ProgressPercentage;
				switch (state) {
					case "INC": _Report(ShellEventKind.ProgressDelta, value); break;
					case "GOAL": _Report(ShellEventKind.ProgressGoal, value); break;
					case "TINC": _Report(ShellEventKind.TotalDelta, value); break;
					case "TGOAL": _Report(ShellEventKind.TotalGoal, value); break;
					default:
						if (value > 0) {
							_Report(ShellEventKind.Progress, value);
						}
						else if (value == 0 && state == null) {
							_Report(ShellEventKind.Started, 0);
						}
						else if (value < 0 && state != null && (showMessage == null || showMessage(state))) {
							Reported?.Invoke(this, new ShellEventArgs(ShellEventKind.Message, 0, (Tracker.Category)value, state));
						}
						break;
				}
			};
			w.RunWorkerCompleted += (s, e) => {
				if (e.Error != null) {
					Reported?.Invoke(this, new ShellEventArgs(ShellEventKind.Message, 0, Tracker.Category.Error, e.Error.Message));
				}
				_Report(ShellEventKind.Finished, 0);
			};
			_Worker = w;
			Tracker.SetWorker(w);
			w.RunWorkerAsync();
		}

		/// <summary>请求取消当前任务。</summary>
		public void Cancel() {
			_Worker?.CancelAsync();
		}

		void _Report(ShellEventKind kind, int value) {
			Reported?.Invoke(this, new ShellEventArgs(kind, value, Tracker.Category.Message, null));
		}
	}
}
