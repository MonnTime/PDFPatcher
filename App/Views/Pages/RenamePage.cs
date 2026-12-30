using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Model;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Pages;

public sealed class RenamePage : PdfListPage
{
	RenameViewModel Model => (RenameViewModel)DataContext;

	internal RenamePage(OperationRunner runner) : base(new RenameViewModel(runner)) {
		_TargetLabel.Content = "命名模板(_M)：";
		_Choice.Content = "保留原始文件";
		_Choice.SetBinding(CheckBox.IsCheckedProperty, nameof(Model.KeepSource));
		_Options.Content = "测试命名模板";
		_Options.Click += Preview_Click;
		_Apply.Content = "重命名文件(_C)";
		_Apply.Click += Rename_Click;
	}

	void Preview_Click(object sender, RoutedEventArgs e) {
		if (CommitEdits() && Model.Validate()) {
			new RenamePreviewDialog {
				Owner = Window.GetWindow(this),
				DataContext = Model.Preview(_Files.Items.Cast<SourceItem.Pdf>())
			}.ShowDialog();
		}
	}

	void Rename_Click(object sender, RoutedEventArgs e) => RunDefaultAction();

	internal void RunDefaultAction() {
		if (PrepareTarget() && Model.Validate()) Model.Rename(_Files.Items.Cast<SourceItem.Pdf>().ToList());
	}
}
