using System.Windows;

namespace PDFPatcher.Views.Dialogs
{
	public partial class RenamePreviewDialog : Window
	{
		public RenamePreviewDialog() {
			InitializeComponent();
		}

		void Close_Click(object sender, RoutedEventArgs e) => Close();
	}
}
