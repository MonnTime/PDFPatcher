using System;
using System.IO;
using PDFPatcher.Common;
using PDFPatcher.Services;

namespace PDFPatcher.ViewModels
{
	internal sealed class ExtractPagesViewModel
	{
		readonly OperationRunner _Runner;
		public ExtractPageOptions Options { get; }

		internal ExtractPagesViewModel(OperationRunner runner) {
			_Runner = runner;
			Options = CopySettings(AppContext.ExtractPage);
		}

		// 界面和后台各自持有副本，未执行的修改不写入配置。
		static ExtractPageOptions CopySettings(ExtractPageOptions saved) {
			return new ExtractPageOptions {
				EnableFullCompression = saved.EnableFullCompression,
				KeepBookmarks = saved.KeepBookmarks,
				KeepDocumentProperties = saved.KeepDocumentProperties,
				RemoveOrphanBookmarks = saved.RemoveOrphanBookmarks,
				RemoveDocumentRestrictions = saved.RemoveDocumentRestrictions,
				NumberFileNames = saved.NumberFileNames,
				SeparatingMode = saved.SeparatingMode is >= 0 and <= 2 ? saved.SeparatingMode : 0,
				SeparateByPage = Math.Min(10000, Math.Max(1, saved.SeparateByPage))
			};
		}

		internal void Extract(string[] files, string target, string range, string exclude, int pages) {
			if (_Runner.IsBusy || AppContext.MainForm.IsWorkerBusy) {
				Dialogs.ShowError("已有任务正在运行。");
				return;
			}
			if (files.Length == 0 || !File.Exists(files[0])) {
				Dialogs.ShowError(Messages.SourceFileNotFound);
				return;
			}
			if (String.IsNullOrWhiteSpace(target)) {
				Dialogs.ShowError(Messages.TargetFileNotSpecified);
				return;
			}
			var options = CopySettings(Options);
			options.PageRanges = range;
			options.ExcludePageRanges = exclude;
			options.SeparateByPage = pages;
			var batch = new ExtractPageBatch(options);
			var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
			void SaveSettings() {
				AppContext.SourceFiles = files;
				AppContext.TargetFile = target;
				if (files.Length == 1) {
					AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, files[0]);
					AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, target);
				}
				AppContext.ExtractPage = options;
			}
			_Runner.Run(() => batch.Run(files, target, () => dispatcher.Invoke(SaveSettings)), batch.ShowMessage);
		}
	}
}
