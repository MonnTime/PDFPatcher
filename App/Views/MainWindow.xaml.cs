using System;
using System.Windows;
using System.Windows.Interop;
using PDFPatcher.Common;

namespace PDFPatcher.Views
{
	/// <summary>
	/// WPF 主窗口。
	/// </summary>
	public partial class MainWindow : Window
	{
		/// <summary>旧 WinForms 主窗体。从不显示，仅作为未迁移页面的服务宿主。</summary>
		readonly MainForm _LegacyMainForm;

		public MainWindow() {
			InitializeComponent();
			// 创建不显示的旧 MainForm：未迁移的页面通过 AppContext.MainForm 调用它提供的后台任务、对话框等服务
			_LegacyMainForm = new MainForm();
			AppContext.MainForm = _LegacyMainForm;
			Title = Constants.AppName + " [" + Version + "]";
			SourceInitialized += MainWindow_SourceInitialized;
		}

		/// <summary>获取程序版本号，用于窗口标题。</summary>
		static string Version => System.Windows.Forms.Application.ProductVersion;

		/// <summary>接收其他实例通过 WM_COPYDATA 发来的文件路径。</summary>
		void MainWindow_SourceInitialized(object sender, EventArgs e) {
			var source = (HwndSource)PresentationSource.FromVisual(this);
			source.AddHook(WndProc);
		}

		IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
			if (msg == FormHelper.ProcMsg) {
				var m = System.Windows.Forms.Message.Create(hwnd, msg, wParam, lParam);
				var files = FormHelper.GetCopyDataContent(ref m).Split('\n');
				foreach (var item in files) {
					var p = new FilePath(item);
					if (p.ExistsFile) {
						// T1.4 实现编辑器打开文件后，在此处调用
					}
				}
				handled = true;
				Activate();
			}
			return IntPtr.Zero;
		}
	}
}
