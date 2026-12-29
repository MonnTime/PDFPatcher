using System.Windows.Forms.Integration;
using PDFPatcher.Functions;

namespace PDFPatcher.Views.Controls
{
	/// <summary>
	/// 在 WPF 中承载一个尚未迁移的旧 WinForms 功能页。
	/// </summary>
	sealed class LegacyPageHost : WindowsFormsHost
	{
		/// <summary>获取所承载的旧页面。</summary>
		public FunctionControl Page { get; }

		public LegacyPageHost(FunctionControl page) {
			Page = page;
			Child = page;
		}
	}
}
