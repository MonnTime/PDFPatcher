using System.IO;
using System.Windows;

namespace PDFPatcher.Views.Dialogs;

internal partial class PasswordEntryDialog : Window
{
	public string Password => _PasswordBox.Password;

	internal PasswordEntryDialog(string filePath) {
		InitializeComponent();
		var name = Path.GetFileName(filePath);
		Title += "：" + name;
		_Message.Text = $"PDF 文件 {name} 已被加密，需要编辑权限密码才能打开。";
	}

	void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
