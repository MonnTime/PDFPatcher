using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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

		internal List<PreviewRow> Preview(IEnumerable<SourceItem.Pdf> items) {
			var template = Template.Trim();
			var rows = items.Select((item, index) => new PreviewRow(index + 1, item, template)).ToList();
			var issues = BatchPathPreflight.Check(BatchOperation.Rename,
				rows.Select(r => new BatchPath(r.Row, r.Source)),
				rows.Where(r => !r.HasError).Select(r => new BatchPath(r.Row, r.Target)));
			foreach (var issue in issues) {
				rows[issue.Item.Row - 1].Report(issue);
				if (issue.Blocking && issue.Related != null && issue.Related.Row != issue.Item.Row) {
					rows[issue.Related.Row - 1].Report(issue);
				}
			}
			if (!KeepSource) {
				foreach (var group in rows.GroupBy(r => r.Source, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) {
					foreach (var row in group) {
						row.AddError($"第 {row.Row} 行：不能多次移动同一源文件：{row.Source}");
					}
				}
			}
			return rows;
		}

		internal void Rename(List<SourceItem.Pdf> items) {
			if (_Runner.IsBusy || AppContext.MainForm.IsTaskBusy) {
				Dialogs.ShowInfo("已有任务正在运行。");
				return;
			}
			var rows = Preview(items);
			var invalid = rows.FirstOrDefault(r => r.HasError);
			if (invalid != null) {
				Dialogs.ShowError("无法执行重命名，请点击“测试命名模板”查看全部冲突。\n" + invalid.Status);
				return;
			}
			var template = Template.Trim();
			var keepSource = KeepSource;
			foreach (var item in items) {
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, item.FilePath.ToString());
			}
			AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, template);
			AppContext.TargetFile = template;
			_Runner.Run(() => Execute(rows, keepSource));
		}

		static void Execute(List<PreviewRow> rows, bool keepSource) {
			int completed = 0, skipped = 0;
			try {
				Tracker.SetTotalProgressGoal(rows.Count);
				foreach (var row in rows) {
					if (AppContext.Abort) {
						throw new OperationCanceledException();
					}
					Tracker.TraceMessage(Tracker.Category.InputFile, row.Source);
					Tracker.TraceMessage(Tracker.Category.OutputFile, row.Target);
					try {
						if (row.Skip || (row.Overwrite && !ConfirmOverwrite(row.Target))) {
							Tracker.TraceMessage(Tracker.Category.Notice, $"跳过第 {row.Row} 行：{row.Target}");
							skipped++;
							Tracker.ReportItem(ShellEventKind.Skipped);
						}
						else {
							RenameFileWriter.Write(row.Source, row.Target, row.Overwrite, keepSource);
							completed++;
							Tracker.ReportItem(ShellEventKind.Succeeded);
							Tracker.TraceMessage(Tracker.Category.ImportantMessage, $"已重命名：{row.Source} → {row.Target}");
						}
					}
					catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
						Tracker.TraceMessage(Tracker.Category.Error, $"第 {row.Row} 行重命名失败：{ex.Message}");
						Tracker.ReportItem(ShellEventKind.Failed);
					}
				}
			}
			catch (OperationCanceledException) {
				Tracker.ReportCancellation();
			}
			finally {
				Tracker.TraceMessage($"重命名完成 {completed}/{rows.Count}，跳过 {skipped}。");
			}
		}

		static bool ConfirmOverwrite(string target) {
			return Dialogs.ConfirmYesNoCancel("是否覆盖已存在的 PDF 文件：" + target)
				?? throw new OperationCanceledException();
		}

		internal sealed class PreviewRow
		{
			public string SourceName { get; }
			public string SourceFolder { get; }
			public string TargetName { get; }
			public string TargetFolder { get; }
			public int Row { get; }
			public bool HasError { get; private set; }
			public string Status { get; private set; }
			internal string Source { get; }
			internal string Target { get; }
			internal bool Skip { get; private set; }
			internal bool Overwrite { get; private set; }

			internal PreviewRow(int row, SourceItem.Pdf item, string template) {
				Row = row;
				SourceName = item.FileName;
				SourceFolder = item.FolderName;
				Source = item.FilePath.ToString();
				try {
					Source = Path.GetFullPath(Source);
					Target = Worker.GetExpandedFileName(item, template);
					TargetName = Path.GetFileName(Target);
					TargetFolder = Path.GetDirectoryName(Target);
				}
				catch (Exception ex) {
					AddError($"第 {Row} 行路径展开失败：{ex.Message}");
				}
			}

			internal void AddError(string message) {
				HasError = true;
				Status = Status == null ? message : Status + Environment.NewLine + message;
			}

			internal void Report(PathIssue issue) {
				HasError |= issue.Blocking;
				Skip |= issue.Kind == PathIssueKind.SkipRename;
				Overwrite |= issue.Kind == PathIssueKind.ConfirmOverwrite;
				Status = Status == null ? issue.Message : Status + Environment.NewLine + issue.Message;
			}
		}
	}
}
