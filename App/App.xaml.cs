using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using PDFPatcher.Common;
using PDFPatcher.Views;

namespace PDFPatcher
{
	/// <summary>
	/// 应用程序入口。保留原有的单实例与参数转发逻辑。
	/// </summary>
	public partial class App : Application
	{
		Mutex _Mutex;

		[DllImport("user32.dll")]
		static extern bool AllowSetForegroundWindow(int processId);

		protected override void OnStartup(StartupEventArgs e) {
			// 保留宿主在启动前注入的服务，以便接收配置加载阶段的错误。
			if (Dialogs.Current is WinFormsDialogService) Dialogs.Current = new Services.WpfDialogService(this);
			base.OnStartup(e);
			// 转发前按启动进程的工作目录解析相对路径，避免另一实例打开同名文件。
			var files = e.Args.Where(File.Exists).Select(Path.GetFullPath).ToArray();
			// 与原 Program.Main 一致：用互斥体保证只运行一个实例
			_Mutex = new Mutex(true, Constants.AppEngName);
			if (FormHelper.IsCtrlKeyDown || _Mutex.WaitOne(100)) {
				var window = new MainWindow();
				MainWindow = window;
				window.Show();
				window.OpenStartupFiles(files);
			}
			else {
				// 已有实例在运行：找到它，把命令行参数转发过去，然后退出
				Shutdown(ForwardFiles(files) ? 0 : 1);
			}
		}

		static bool ForwardFiles(string[] files) {
			// 双击多个文件时，先启动的实例可能刚取得互斥体，尚未显示窗口。
			var timer = Stopwatch.StartNew();
			do {
				var processes = Process.GetProcesses();
				try {
					foreach (var instance in processes) {
						try {
							if (!instance.MainWindowTitle.HasPrefix($"{Constants.AppName} [")) {
								continue;
							}
							AllowSetForegroundWindow(instance.Id);
							instance.SendCopyDataMessage(String.Join("\n", files));
							return true;
						}
						catch (InvalidOperationException) when (instance.HasExited) {
							// 枚举后该进程已退出。
						}
					}
				}
				finally {
					foreach (var process in processes) {
						process.Dispose();
					}
				}
				Thread.Sleep(100);
			} while (timer.ElapsedMilliseconds < 3000);
			return false;
		}

		protected override void OnExit(ExitEventArgs e) {
			_Mutex?.Dispose();
			base.OnExit(e);
		}
	}
}
