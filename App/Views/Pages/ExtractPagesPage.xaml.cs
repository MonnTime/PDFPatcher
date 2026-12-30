using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views.Pages
{
	public partial class ExtractPagesPage : UserControl, IResettableControl, IDocumentSource
	{
		readonly OperationRunner _Runner;

		internal ExtractPagesPage(OperationRunner runner) {
			InitializeComponent();
			_Runner = runner;
			_Target.SuggestFileName = () => {
				var file = _Source.Files.FirstOrDefault();
				return FileHelper.IsPathValid(file)
					? FileHelper.GetNewFileNameFromSourceFile(file, Constants.FileExtensions.Pdf) : null;
			};
			Reload();
		}

		internal void OpenFiles() => _Source.BrowseFile();
		string IDocumentSource.DocumentPath => _Source.Text;
		internal void SetSource(string path) => _Source.SelectFiles([path]);

		void File_DragOver(object sender, DragEventArgs e) {
			if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
				e.Effects = DragDropEffects.Copy;
				e.Handled = true;
			}
		}

		void File_Drop(object sender, DragEventArgs e) {
			if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) {
				e.Handled = true;
				var picker = (Controls.FilePickerBox)sender;
				var files = paths.Where(p => p.EndsWith(Constants.FileExtensions.Pdf, StringComparison.OrdinalIgnoreCase))
					.Take(picker.Multiselect ? paths.Length : 1).ToArray();
				if (files.Length > 0) {
					picker.SelectFiles(files);
				}
			}
		}

		void IResettableControl.Reset() {
			AppContext.ExtractPage = new ExtractPageOptions();
			Reload();
		}

		public void Reload() {
			var model = new ExtractPagesViewModel(_Runner);
			DataContext = model;
			_Pages.Value = model.Options.SeparateByPage;
		}

		void Range_Changed(object sender, TextChangedEventArgs e) {
			AppContext.Exporter.ExtractPageRange = _Range.Text;
		}

		void Extract_Click(object sender, RoutedEventArgs e) => RunDefaultAction();

		internal void RunDefaultAction() {
			if (AppContext.MainForm.IsTaskBusy) {
				return;
			}
			var pages = _Pages.Value;
			if (pages < 1 || pages > 10000 || pages != Math.Truncate(pages)) {
				if (_Mode.SelectedIndex == 2) {
					Common.Dialogs.ShowError("每个文档的页数必须是 1 到 10000 之间的整数。");
					return;
				}
				pages = ((ExtractPagesViewModel)DataContext).Options.SeparateByPage;
			}
			((ExtractPagesViewModel)DataContext).Extract(_Source.Files, _Target.Text, _Range.Text, _Exclude.Text, (int)pages);
		}
	}
}
