using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Services;

internal sealed class ExtractImageBatch(ImageExtracterOptions options)
{
	readonly string _StageName = ".pdfpatcher-" + Guid.NewGuid().ToString("N");

	internal bool ShowMessage(string message) => !message.Contains(_StageName);

	internal void Run(string[] files) {
		var stages = new List<string>();
		try {
			var inputs = files.Select((file, i) => new BatchPath(i + 1, file)).ToArray();
			Check(inputs, Array.Empty<BatchPath>());
			var plans = inputs.Select(input => Prepare(input, files.Length > 1)).ToArray();
			// 图片数量、扩展名和合并结果由提取器决定。先检查各自的工作目录，再检查实际输出。
			Check(inputs, plans.Select(p => new BatchPath(p.Input.Row, p.Stage)));
			var outputs = new List<BatchPath>();
			foreach (var plan in plans) {
				CheckCancellation();
				if (Directory.Exists(plan.Stage) || File.Exists(plan.Stage)) {
					throw new IOException("临时目录已存在。");
				}
				Directory.CreateDirectory(plan.Stage);
				stages.Add(plan.Stage);
				Extract(plan.Input.FileName, plan.Settings);
				var images = Directory.GetFiles(plan.Stage);
				Array.Sort(images, StringComparer.OrdinalIgnoreCase);
				if (images.Length == 0) {
					Tracker.TraceMessage("没有符合条件的图片：" + plan.Input.FileName);
				}
				foreach (var image in images) {
					CheckCancellation();
					Validate(image);
					outputs.Add(new BatchPath(plan.Input.Row, Path.Combine(plan.Folder, Path.GetFileName(image))));
				}
			}
			Check(inputs, outputs);
			if (outputs.Count == 0) {
				Tracker.SetTotalProgressGoal(inputs.Length);
				foreach (var _ in inputs) {
					Tracker.ReportItem(ShellEventKind.Skipped);
				}
				return;
			}
			Tracker.SetTotalProgressGoal(outputs.Count);
			Tracker.SetProgressGoal(0);
			foreach (var output in outputs) {
				Commit(plans[output.Row - 1].Stage, output.FileName);
			}
		}
		catch (OperationCanceledException) {
			Tracker.ReportCancellation();
		}
		catch (Exception ex) {
			Tracker.TraceMessage(ex);
			Dialogs.ShowError("提取图片失败：" + ex.Message.Replace(_StageName, "临时目录"));
		}
		finally {
			foreach (var stage in stages) {
				try {
					Directory.Delete(stage, true);
				}
				catch (Exception ex) {
					Tracker.TraceMessage(Tracker.Category.Error, "无法清理临时目录：" + ex.Message.Replace(_StageName, "临时目录"));
				}
			}
		}
	}

	internal static void Validate(string image) {
		var ext = Path.GetExtension(image);
		if (new FileInfo(image).Length == 0 || ext.Equals(Constants.FileExtensions.Tmp, StringComparison.OrdinalIgnoreCase)) {
			throw new IOException("提取图片不完整：" + Path.GetFileName(image));
		}
		// 无法识别的原始数据由旧提取器按 .dat 导出，不强制按位图解码。
		if (!ext.Equals(Constants.FileExtensions.Dat, StringComparison.OrdinalIgnoreCase)) {
			using var bitmap = FreeImageAPI.FreeImageBitmap.FromFile(image);
			if (bitmap.Width <= 0 || bitmap.Height <= 0) {
				throw new IOException("图片尺寸无效：" + Path.GetFileName(image));
			}
		}
	}

	static void Commit(string stage, string target) {
		CheckCancellation();
		var temp = Path.Combine(stage, Path.GetFileName(target));
		if (File.Exists(target)) {
			if (!FileHelper.CheckOverwrite(target)) {
				Tracker.ReportItem(ShellEventKind.Skipped);
				return;
			}
			CheckCancellation();
			File.Replace(temp, target, null);
		}
		else {
			File.Move(temp, target);
		}
		Tracker.ReportItem(ShellEventKind.Succeeded);
		Tracker.TraceMessage(Tracker.Category.OutputFile, target);
	}

	(BatchPath Input, string Folder, string Stage, ImageExtracterOptions Settings) Prepare(BatchPath input, bool multiple) {
		CheckCancellation();
		var file = Path.GetFullPath(input.FileName);
		using var pdf = PdfHelper.OpenPdfFile(file, true, false);
		var settings = options.CopyForWorker();
		string Expand(string text) => FileHelper.HasFileNameMacro(text) ? Worker.ReplaceTargetFileNameMacros(file, text, pdf) : text;
		var folder = Expand(options.OutputPath);
		if (String.IsNullOrWhiteSpace(folder)) {
			throw new IOException("输出图片位置不能为空。");
		}
		folder = new FilePath(folder).Normalize();
		if (multiple) {
			folder = Path.Combine(folder, Path.GetFileNameWithoutExtension(file));
		}
		settings.FileMask = Expand(options.FileMask);
		var mask = String.IsNullOrEmpty(settings.FileMask) ? "0" : settings.FileMask;
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var invalid = Path.GetInvalidFileNameChars();
		foreach (var range in PageRangeCollection.Parse(settings.PageRange, 1, pdf.NumberOfPages, true)) {
			foreach (int page in range) {
				CheckCancellation();
				var name = page.ToString(mask);
				if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(invalid) >= 0 || !names.Add(name)) {
					throw new IOException("图片文件名无效或重复：" + name);
				}
			}
		}
		settings.OutputPath = Path.Combine(folder, _StageName);
		return (input, folder, settings.OutputPath, settings);
	}

	static void Check(BatchPath[] inputs, IEnumerable<BatchPath> outputs) {
		var issue = BatchPathPreflight.Check(BatchOperation.Write, inputs, outputs).FirstOrDefault(i => i.Blocking);
		if (issue != null) {
			throw new IOException(issue.Message);
		}
	}

	static void CheckCancellation() {
		if (AppContext.Abort) {
			throw new OperationCanceledException();
		}
	}

	static void Extract(string file, ImageExtracterOptions settings) {
		// Worker 捕获错误后也会返回。临时目录中的结束消息不能直接计入已提交数。
		bool complete = false, failed = false;
		void Observe(Tracker.Category category, string message) {
			complete |= category == Tracker.Category.Alert && message.StartsWith("成功提取图片文件", StringComparison.Ordinal);
			failed |= category == Tracker.Category.Error;
		}
		Tracker.MessageObserver += Observe;
		try {
			Worker.ExtractImages(file, settings);
		}
		finally {
			Tracker.MessageObserver -= Observe;
		}
		CheckCancellation();
		if (!complete || failed) {
			throw new IOException("未能完整提取图片：" + file);
		}
	}
}
