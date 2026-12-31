using System;
using System.Linq;
using System.Windows;
using PDFPatcher.Common;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Services;

internal sealed class WpfDialogService(Application app) : IDialogService
{
	Window Owner => app.Windows.Cast<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
		?? (app.MainWindow?.IsVisible == true ? app.MainWindow : null);

	public bool TryGetPassword(string filePath, out string password) {
		password = app.Dispatcher.Invoke(() => {
			var dialog = new PasswordEntryDialog(filePath) { Owner = Owner };
			return dialog.ShowDialog() == true ? dialog.Password : null;
		});
		return password != null;
	}

	MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage icon) =>
		app.Dispatcher.Invoke(() => Owner is Window owner
			? MessageBox.Show(owner, message, Constants.AppName, buttons, icon)
			: MessageBox.Show(message, Constants.AppName, buttons, icon));

	public void ShowError(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Error);
	public void ShowError(string title, Exception exception) => ShowError(Dialogs.ErrorDetails(title, exception));
	public void ShowInfo(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Information);
	public bool ConfirmYesNo(string message) => Show(message, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
	public bool ConfirmOkCancel(string message) => Show(message, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
	public bool? ConfirmYesNoCancel(string message) => Show(message, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch {
		MessageBoxResult.Yes => true,
		MessageBoxResult.No => false,
		_ => null
	};
}
