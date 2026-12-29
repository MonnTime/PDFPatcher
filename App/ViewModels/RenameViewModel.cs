using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services;

namespace PDFPatcher.ViewModels
{
	/// <summary>预览和实际重命名都使用原有的文件名展开规则。</summary>
	internal sealed class RenameViewModel
	{
		readonly OperationRunner _Runner;
		public ObservableCollection<SourceItem.Pdf> Files { get; } = new();
		public string Template { get; set; } = String.Empty;
		public bool KeepSource { get; set; } = true;
		public bool AutoClear { get; set; } = true;

		internal RenameViewModel(OperationRunner runner) {
			_Runner = runner;
		}

		internal bool Validate() {
			if (String.IsNullOrWhiteSpace(Template)) {
				Dialogs.ShowError(Messages.TargetFileNotSpecified);
				return false;
			}
			if (Files.Count == 0) {
				Dialogs.ShowInfo("请添加需要重命名的 PDF 文件。");
				return false;
			}
			return true;
		}

		internal void Rename(List<SourceItem.Pdf> items) {
			if (_Runner.IsBusy || AppContext.MainForm.IsWorkerBusy) {
				Dialogs.ShowInfo("已有任务正在运行。");
				return;
			}
			var template = Template.Trim();
			var keepSource = KeepSource;
			foreach (var item in items) {
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, item.FilePath.ToString());
			}
			AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, template);
			AppContext.TargetFile = template;
			_Runner.Run(() => {
				try {
					Worker.RenameFiles(items, template, keepSource);
				}
				catch (OperationCanceledException) {
					Tracker.TraceMessage(Tracker.Category.Alert, "已经取消操作");
				}
			});
		}

		internal sealed class PreviewRow
		{
			public string SourceName { get; }
			public string SourceFolder { get; }
			public string TargetName { get; }
			public string TargetFolder { get; }
			public bool HasError => TargetFolder == null;

			internal PreviewRow(SourceItem.Pdf item, string template) {
				SourceName = item.FileName;
				SourceFolder = item.FolderName;
				try {
					if (!item.FilePath.ExistsFile) {
						TargetName = $"(找不到 PDF 文件：{item.FilePath})";
						return;
					}
					var target = Worker.GetExpandedFileName(item, template);
					if (!FileHelper.IsPathValid(target)) {
						TargetName = "<输出文件名无效>";
					}
					else if (String.IsNullOrWhiteSpace(Path.GetFileName(target))) {
						TargetName = "<输出文件名为空>";
					}
					else {
						TargetName = Path.GetFileName(target);
						TargetFolder = Path.GetDirectoryName(target);
					}
				}
				catch (Exception ex) {
					TargetName = ex.Message;
				}
			}
		}
	}
}
