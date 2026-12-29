using System;
using System.Diagnostics;
using System.Linq;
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

		protected override void OnStartup(StartupEventArgs e) {
			base.OnStartup(e);
			// 与原 Program.Main 一致：用互斥体保证只运行一个实例
			_Mutex = new Mutex(true, Constants.AppEngName);
			if (FormHelper.IsCtrlKeyDown || _Mutex.WaitOne(100)) {
				var window = new MainWindow();
				MainWindow = window;
				window.Show();
			}
			else {
				// 已有实例在运行：找到它，把命令行参数转发过去，然后退出
				Process.GetProcesses()
					.FirstOrDefault(p => p.MainWindowTitle.HasPrefix($"{Constants.AppName} ["))
					?.SendCopyDataMessage(String.Join("\n", e.Args));
				Shutdown();
			}
		}

		protected override void OnExit(ExitEventArgs e) {
			_Mutex?.Dispose();
			base.OnExit(e);
		}
	}
}
