using System;
using System.Text;

namespace PDFPatcher.Common
{
	/// <summary>
	/// 对话框服务的抽象。界面层通过实现此接口提供弹出提示框的能力。
	/// </summary>
	public interface IDialogService
	{
		/// <summary>询问打开 PDF 所需的密码。取消时返回 false，密码为 null。</summary>
		bool TryGetPassword(string filePath, out string password);
		/// <summary>显示错误提示框。</summary>
		/// <param name="message">提示内容。</param>
		void ShowError(string message);
		/// <summary>显示带异常详情的错误提示框。</summary>
		/// <param name="title">提示框标题。</param>
		/// <param name="exception">要显示的异常。</param>
		void ShowError(string title, Exception exception);
		/// <summary>显示信息提示框。</summary>
		/// <param name="message">提示内容。</param>
		void ShowInfo(string message);
		/// <summary>询问用户"是/否"。</summary>
		/// <param name="message">询问内容。</param>
		/// <returns>用户选择"是"时返回 true。</returns>
		bool ConfirmYesNo(string message);
		/// <summary>询问用户"是/否/取消"。</summary>
		/// <param name="message">询问内容。</param>
		/// <returns>"是"返回 true，"否"返回 false，"取消"返回 null。</returns>
		bool? ConfirmYesNoCancel(string message);
		/// <summary>询问用户"确定/取消"。</summary>
		/// <param name="message">询问内容。</param>
		/// <returns>用户选择"确定"时返回 true。</returns>
		bool ConfirmOkCancel(string message);
	}

	/// <summary>
	/// 对话框服务的全局入口。处理层代码只允许通过此类弹出提示框。
	/// </summary>
	public static class Dialogs
	{
		/// <summary>获取或设置当前使用的对话框服务。</summary>
		public static IDialogService Current { get; set; } = new WinFormsDialogService();

		public static bool TryGetPassword(string filePath, out string password) => Current.TryGetPassword(filePath, out password);
		internal static string ErrorDetails(string title, Exception exception) {
			var s = new StringBuilder(title);
			if (exception == null) return s.ToString();
			s.AppendLine().AppendLine().AppendLine(exception.Message);
#if DEBUG
			s.AppendLine(exception.StackTrace);
#endif
			while ((exception = exception.InnerException) != null) s.AppendLine().Append(exception.Message);
			return s.ToString();
		}

		public static void ShowError(string message) => Current.ShowError(message);
		public static void ShowError(string title, Exception exception) => Current.ShowError(title, exception);
		public static void ShowInfo(string message) => Current.ShowInfo(message);
		public static bool ConfirmYesNo(string message) => Current.ConfirmYesNo(message);
		public static bool? ConfirmYesNoCancel(string message) => Current.ConfirmYesNoCancel(message);
		public static bool ConfirmOkCancel(string message) => Current.ConfirmOkCancel(message);
	}

	/// <summary>
	/// 过渡期使用的 WinForms 对话框服务。提示框的文案与样式沿用 FormHelper 的现有实现。
	/// </summary>
	sealed class WinFormsDialogService : IDialogService
	{
		public bool TryGetPassword(string filePath, out string password) {
			using var dialog = new PasswordEntryForm(filePath);
			password = dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.Password : null;
			return password != null;
		}

		public void ShowError(string message) {
			System.Windows.Forms.MessageBox.Show(message, Constants.AppName,
				System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
		}

		public void ShowError(string title, Exception exception) {
			ShowError(Dialogs.ErrorDetails(title, exception));
		}

		public void ShowInfo(string message) {
			System.Windows.Forms.MessageBox.Show(message, Constants.AppName,
				System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information);
		}

		public bool ConfirmYesNo(string message) {
			return FormHelper.YesNoBox(message) == System.Windows.Forms.DialogResult.Yes;
		}

		public bool? ConfirmYesNoCancel(string message) {
			switch (FormHelper.YesNoCancelBox(message)) {
				case System.Windows.Forms.DialogResult.Yes: return true;
				case System.Windows.Forms.DialogResult.No: return false;
				default: return null;
			}
		}

		public bool ConfirmOkCancel(string message) {
			return FormHelper.ConfirmOKBox(message);
		}
	}
}
