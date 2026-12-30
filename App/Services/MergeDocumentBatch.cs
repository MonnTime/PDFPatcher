using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FreeImageAPI;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using static PDFPatcher.Services.PatchDocumentBatch;

namespace PDFPatcher.Services;

internal sealed class MergeDocumentBatch
{
	readonly string _StageName = ".pdfpatcher-" + Guid.NewGuid().ToString("N");
	int _Completed, _Skipped;

	internal bool ShowMessage(string message) => !message.Contains(_StageName);

	internal void Run(List<SourceItem> items, string target, string info, bool individual, Action accepted, string[] open = null) {
		try {
			var inputs = new List<BatchPath>();
			CollectInputs(items, inputs);
			var plans = new List<(List<SourceItem> Items, BatchPath Output)>();
			if (individual) {
				info = null;
				var folder = Path.GetDirectoryName(target);
				for (int i = 0; i < items.Count; i++) {
					var item = items[i];
					if (!item.HasContent) {
						continue;
					}
					if (item.Type == SourceItem.ItemType.Empty || String.IsNullOrEmpty(item.FileName)) {
						throw new IOException($"第 {i + 1} 个首层项目没有可用的输出文件名。");
					}
					// 保留旧命名：源文件 A.pdf 生成 A.pdf.pdf，目录 A 生成 A.pdf。
					var output = Path.Combine(folder, item.FileName + Constants.FileExtensions.Pdf);
					plans.Add((item is SourceItem.Folder ? item.Items : [item], new BatchPath(i + 1, output)));
				}
			}
			else {
				if (!String.IsNullOrEmpty(info)) {
					inputs.Add(new BatchPath(inputs.Count + 1, info));
				}
				plans.Add((items, new BatchPath(1, new FilePath(target).EnsureExtension(Constants.FileExtensions.Pdf))));
			}
			if (plans.Count == 0) {
				throw new IOException("合并文件列表没有包含文件的首层项目。");
			}
			var issue = BatchPathPreflight.Check(BatchOperation.Write, inputs, plans.Select(p => p.Output))
				.FirstOrDefault(i => i.Blocking);
			if (issue != null) {
				throw new IOException(issue.Message);
			}
			var destinations = plans.Select(p => Path.GetFullPath(p.Output.FileName)).ToArray();
			var opened = new HashSet<string>((open ?? []).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
			var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var file in destinations) {
				if (opened.Contains(file)) throw new IOException("不能覆盖已打开的文档：" + file);
				targets[file] = Hash(file);
			}
			var originals = inputs.Select(i => i.FileName).Distinct(StringComparer.OrdinalIgnoreCase)
				.ToDictionary(p => p, p => Hash(p) ?? throw new IOException("找不到输入文件：" + p), StringComparer.OrdinalIgnoreCase);
			if (!String.IsNullOrEmpty(info)) {
				if (Path.GetExtension(info).ToLowerInvariant() is not (".xml" or ".txt")) throw new IOException("请选择 XML 或 TXT 信息文件。");
				CheckInfo(info);
			}
			ValidateSources(items);
			CheckCancellation();
			accepted();
			Tracker.SetTotalProgressGoal(plans.Count);
			for (int i = 0; i < plans.Count; i++) {
				CheckCancellation();
				Merge(plans[i].Items, destinations[i], info, originals, targets[destinations[i]]);
			}
		}
		catch (OperationCanceledException) {
			Tracker.ReportCancellation();
		}
		catch (Exception ex) {
			Tracker.TraceMessage(ex);
			Dialogs.ShowError("合并文件失败：" + ex.Message);
		}
		finally {
			Tracker.TraceMessage($"合并完成 {_Completed} 份，跳过 {_Skipped} 份。");
		}
	}

	static void ValidateSources(List<SourceItem> items) {
		foreach (var item in items) {
			CheckCancellation();
			if (item is SourceItem.Pdf pdf) {
				using var source = PdfHelper.OpenPdfFile(pdf.FilePath, true, false);
				if (source.NumberOfPages != pdf.FilePageCount || pdf.PageCount < 1)
					throw new IOException("源文档页数有误，请重新添加：" + pdf.FilePath);
				ValidateRange(pdf.PageRanges, source.NumberOfPages);
			}
			if (item.HasSubItems) ValidateSources(item.Items);
		}
	}

	static void CollectInputs(List<SourceItem> items, List<BatchPath> inputs) {
		foreach (var item in items) {
			if (item is SourceItem.Pdf or SourceItem.Image) {
				inputs.Add(new BatchPath(inputs.Count + 1, item.FilePath));
			}
			if (item.HasSubItems) {
				CollectInputs(item.Items, inputs);
			}
		}
	}

	static void CheckCancellation() {
		if (AppContext.Abort) {
			throw new OperationCanceledException();
		}
	}

	// PdfDocumentCreator 会删除提取的图片和 JPEG 裁剪结果，必须隔离这两类中间文件。
	static void PrepareImages(List<SourceItem> items, string stage) {
		for (int i = 0; i < items.Count; i++) {
			CheckCancellation();
			var item = items[i];
			if (item is SourceItem.Pdf pdf && pdf.ImportImagesOnly) {
				pdf.ExtractImageOptions.OutputPath = Path.Combine(stage, Guid.NewGuid().ToString("N"));
				pdf.ExtractImageOptions.FileMask = "0000";
			}
			if (item is SourceItem.Image image && image.Cropping.NeedCropping
				&& image.FilePath.HasExtension(Constants.FileExtensions.Jpg, Constants.FileExtensions.Jpeg)) {
				// 使用 .jpeg，让 EnsureExtension(".jpg") 另建文件。
				var file = Path.Combine(stage, Guid.NewGuid().ToString("N") + ".jpeg");
				File.Copy(image.FilePath, file);
				CheckJpegCrop(file, image);
				var copy = new SourceItem.Image(file) { Cropping = image.Cropping, Bookmark = image.Bookmark };
				if (image.HasSubItems) {
					copy.Items.AddRange(image.Items);
				}
				items[i] = item = copy;
			}
			if (item.HasSubItems) {
				PrepareImages(item.Items, stage);
			}
		}
	}

	// FreeImage 无损裁剪可能把左、上边界向外取整到图像块。先用隔离副本验证，
	// 防止用户要求移除的内容仍出现在已提交的 PDF 中。
	static void CheckJpegCrop(string file, SourceItem.Image image) {
		using var source = new FreeImageBitmap(file);
		var crop = image.Cropping;
		if (source.Width < crop.MinWidth || source.Height < crop.MinHeight) return;
		var right = source.Width - crop.Right;
		var bottom = source.Height - crop.Bottom;
		if (right <= crop.Left || bottom <= crop.Top) throw new IOException("JPEG 裁剪后尺寸必须大于零：" + image.FileName);
		var test = Path.ChangeExtension(file, ".check.jpg");
		if (!FreeImageBitmap.JPEGCrop(file, test, crop.Left, crop.Top, right, bottom))
			throw new IOException("无法验证 JPEG 裁剪尺寸：" + image.FileName);
		using var result = new FreeImageBitmap(test);
		if (result.Width != right - crop.Left || result.Height != bottom - crop.Top)
			throw new IOException($"JPEG 无损裁剪尺寸不符：{image.FileName}，要求 {right - crop.Left}×{bottom - crop.Top}，实际 {result.Width}×{result.Height}。请调整裁剪边界。");
	}

	void Merge(List<SourceItem> items, string target, string info, Dictionary<string, string> originals, string original) {
		Tracker.SetProgressGoal(0);
		var inputs = new List<BatchPath>();
		CollectInputs(items, inputs);
		if (!String.IsNullOrEmpty(info)) inputs.Add(new BatchPath(inputs.Count + 1, info));
		void Recheck() {
			var issue = BatchPathPreflight.Check(BatchOperation.Write, inputs, [new BatchPath(1, target)]).FirstOrDefault(i => i.Blocking);
			if (issue != null) throw new IOException(issue.Message);
			foreach (var path in inputs.Select(i => i.FileName).Distinct(StringComparer.OrdinalIgnoreCase)) {
				CheckCancellation();
				if (originals[path] != Hash(path)) throw new IOException("输入已变化：" + path);
			}
		}
		Recheck();
		if (Hash(target) != original) throw new IOException("目标已变化：" + target);
		var exists = original != null;
		if (exists && !FileHelper.CheckOverwrite(target)) {
			_Skipped++;
			Tracker.ReportItem(ShellEventKind.Skipped);
			return;
		}
		CheckCancellation();
		var stage = Path.Combine(Path.GetDirectoryName(target), _StageName);
		if (Directory.Exists(stage)) {
			throw new IOException("临时目录已存在，停止合并。");
		}
		Directory.CreateDirectory(stage);
		try {
			var temp = Path.Combine(stage, "merged.pdf");
			PrepareImages(items, stage);
			Generate(items, temp, info);
			int pages;
			using (var pdf = new PdfReader(temp)) {
				pages = pdf.NumberOfPages;
				if (pages < 1 || pages < MinimumPages(items) || pdf.IsRebuilt()) {
					throw new IOException("合并结果页数不足或文件结构损坏：" + target);
				}
				for (int i = 1; i <= pages; i++) {
					CheckCancellation();
					pdf.GetPageContent(i);
				}
			}
			Recheck();
			if (Hash(target) != original) throw new IOException("目标已变化：" + target);
			CheckCancellation();
			if (exists) {
				File.Replace(temp, target, null);
			}
			else {
				File.Move(temp, target);
			}
			_Completed++;
			Tracker.ReportItem(ShellEventKind.Succeeded);
			Tracker.TraceMessage(Tracker.Category.OutputFile, target);
			Tracker.TraceMessage(Tracker.Category.Alert, $"成功合并 {pages} 页到：<<{target}>>。");
		}
		finally {
			Directory.Delete(stage, true);
		}
	}

	// 多帧图片和仅导入图片的 PDF 页数不固定，后者可能没有符合筛选条件的图片。
	static int MinimumPages(List<SourceItem> items) {
		return items.Sum(item => (item is SourceItem.Pdf { ImportImagesOnly: true } ? 0 : item.PageCount)
			+ (item.HasSubItems ? MinimumPages(item.Items) : 0));
	}

	static void Generate(List<SourceItem> items, string temp, string info) {
		// Worker 在 Close 前报告成功，遇错后还会尝试关闭文档；仅凭文件可打开不能认定合并完整。
		bool reachedIndex = false, failed = false;
		void Observe(Tracker.Category category, string message) {
			if (category == Tracker.Category.Alert && message.Contains(temp)) {
				reachedIndex = true;
			}
			if (category == Tracker.Category.Error || message.StartsWith("无法添加文件：", StringComparison.Ordinal)
				|| message.StartsWith("忽略了没有权限处理的文件：", StringComparison.Ordinal)
				|| message.StartsWith("没有指定页面尺寸，无法插入空白页", StringComparison.Ordinal)) {
				failed = true;
			}
		}
		Tracker.MessageObserver += Observe;
		try {
			Worker.MergeDocuments(items, temp, info);
		}
		finally {
			Tracker.MessageObserver -= Observe;
		}
		CheckCancellation();
		if (!reachedIndex || failed) {
			throw new IOException("合并未完整完成，已保留原文件。请检查输入和日志。");
		}
	}
}
