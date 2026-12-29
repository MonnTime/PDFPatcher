using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Services;

/// <summary>先检查所有派生路径，再按源文件调用原拆分器，逐份验证和提交。</summary>
internal sealed class ExtractPageBatch
{
	readonly ExtractPageOptions _Options;
	readonly string _StageName = ".pdfpatcher-" + Guid.NewGuid().ToString("N");
	int _Completed;
	int _Skipped;

	internal ExtractPageBatch(ExtractPageOptions options) {
		_Options = options;
	}

	// 原拆分器会在临时文件关闭时报告成功，正式结果只在提交后报告。
	internal bool ShowMessage(string message) => !message.Contains(_StageName);

	internal void Run(string[] files, string target, Action accepted) {
		var plans = new List<Plan>();
		try {
			var inputs = files.Select((file, i) => new BatchPath(i + 1, Path.GetFullPath(file))).ToArray();
			Check(inputs, Array.Empty<BatchPath>());
			var plain = files.Length > 1 && !FileHelper.HasFileNameMacro(target);
			foreach (var input in inputs) {
				CheckCancellation();
				var template = plain ? FileHelper.CombinePath(Path.GetDirectoryName(target),
					Path.GetFileNameWithoutExtension(input.FileName) + Constants.FileExtensions.Pdf) : target;
				var plan = Prepare(input, template);
				if (plan != null) {
					plans.Add(plan);
				}
			}
			Check(inputs, plans.SelectMany(p => p.Outputs.Select(o => new BatchPath(p.Input.Row, o.Target))));
			if (plans.Count == 0) {
				return;
			}
			CheckCancellation();
			accepted();
			Tracker.SetTotalProgressGoal(plans.Count);
			foreach (var plan in plans) {
				CheckCancellation();
				Extract(plan);
				Tracker.IncrementTotalProgress();
			}
		}
		catch (OperationCanceledException) {
			Tracker.TraceMessage(Tracker.Category.Alert, "已经取消操作");
		}
		catch (Exception ex) {
			Tracker.TraceMessage(ex);
			Dialogs.ShowError("提取页面失败：" + ex.Message);
		}
		finally {
			Tracker.TraceMessage($"提取完成 {_Completed} 份，跳过 {_Skipped} 份。");
		}
	}

	static void Check(BatchPath[] inputs, IEnumerable<BatchPath> outputs) {
		var error = BatchPathPreflight.Check(BatchOperation.Write, inputs, outputs).FirstOrDefault(i => i.Blocking);
		if (error != null) {
			throw new IOException(error.Message);
		}
	}

	static void CheckCancellation() {
		if (AppContext.Abort) {
			throw new OperationCanceledException();
		}
	}

	sealed class Plan(BatchPath input, string folder)
	{
		internal readonly BatchPath Input = input;
		internal readonly string Folder = folder;
		internal readonly List<(string Relative, string Target)> Outputs = new();
	}

	Plan Prepare(BatchPath input, string template) {
		var source = input.FileName;
		using var pdf = PdfHelper.OpenPdfFile(source, AppContext.LoadPartialPdfFile, false);
		if (!pdf.ConfirmUnethicalMode()) {
			throw new OperationCanceledException();
		}
		var pages = pdf.NumberOfPages;
		if (pages <= 1 || (_Options.SeparatingMode == 2 && pages <= _Options.SeparateByPage)) {
			Tracker.TraceMessage(Tracker.Category.Notice, $"文档页数不足，无法拆分：{source}");
			return null;
		}
		DocInfoExporter.RewriteDocInfoWithEncoding(pdf, AppContext.Encodings.DocInfoEncoding);
		var expanded = Worker.ReplaceTargetFileNameMacros(source, template, pdf);
		var target = FileHelper.MakePathRootedAndWithExtension(expanded, source, Constants.FileExtensions.Pdf, true)
			.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
		if (!Path.IsPathRooted(target) || String.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(target))) {
			throw new IOException($"第 {input.Row} 行输出文件名无效：{target}");
		}
		var folder = Path.GetDirectoryName(target);
		var stem = Path.GetFileNameWithoutExtension(target);
		var plan = new Plan(input, folder);
		if (_Options.SeparatingMode == 1) {
			var titles = BookmarkTitles(pdf, source);
			if (titles.Count == 0) {
				Tracker.TraceMessage(Tracker.Category.Notice, $"没有可用于拆分的书签：{source}");
				return null;
			}
			for (int i = 0; i < titles.Count; i++) {
				var prefix = _Options.NumberFileNames ? (i + 1).ToText() + " - " : String.Empty;
				var name = prefix + titles[i] + Constants.FileExtensions.Pdf;
				if (Path.GetFileName(name) != name) {
					throw new IOException("书签名称不能包含路径：" + name);
				}
				plan.Outputs.Add((Path.Combine("part", name), Path.Combine(folder, stem, name)));
			}
		}
		else {
			var count = _Options.SeparatingMode == 2 ? 1 + (pages - 1) / _Options.SeparateByPage
				: _Options.PageRanges.Split(';', '；').Length;
			for (int i = 1; i <= count; i++) {
				var numbered = _Options.NumberFileNames || i > 1;
				var suffix = (numbered ? $"[{i.ToText()}]" : String.Empty) + Constants.FileExtensions.Pdf;
				plan.Outputs.Add(("part" + suffix, numbered ? Path.Combine(folder, stem + suffix) : target));
			}
		}
		return plan;
	}

	// 与 PdfPageExtractor.SeparateByBookmarks 的有效顶层书签及前言规则一致。
	static List<string> BookmarkTitles(PdfReader pdf, string source) {
		pdf.ConsolidateNamedDestinations();
		var root = OutlineManager.GetBookmark(pdf, new UnitConverter());
		var titles = new List<string>();
		if (root == null) {
			return titles;
		}
		int previous = 0;
		foreach (XmlElement item in root.ChildNodes) {
			var action = item.GetAttribute(Constants.DestinationAttributes.Action);
			var page = item.GetAttribute(Constants.DestinationAttributes.Page).ToInt32();
			var title = FileHelper.GetValidFileName(item.GetAttribute(Constants.BookmarkAttributes.Title));
			if ((action.Length > 0 && action != Constants.ActionType.Goto)
				|| page <= previous || page > pdf.NumberOfPages || title.Length == 0) {
				continue;
			}
			if (previous == 0 && page > 1) {
				titles.Add(Path.GetFileNameWithoutExtension(source));
			}
			titles.Add(title);
			previous = page;
		}
		if (titles.Count == 1) {
			titles.Clear();
		}
		return titles;
	}

	void Extract(Plan plan) {
		var source = plan.Input.FileName;
		Tracker.TraceMessage(Tracker.Category.InputFile, source);
		var stage = Path.Combine(plan.Folder, _StageName);
		if (Directory.Exists(stage)) {
			throw new IOException("临时目录已存在，停止提取。");
		}
		Directory.CreateDirectory(stage);
		try {
			using (var pdf = PdfHelper.OpenPdfFile(source, AppContext.LoadPartialPdfFile, false)) {
				PdfPageExtractor.ExtractPages(_Options, source, Path.Combine(stage, "part.pdf"), pdf);
			}
			CheckCancellation();
			var actual = new HashSet<string>(Directory.GetFiles(stage, "*", SearchOption.AllDirectories), StringComparer.OrdinalIgnoreCase);
			if (!actual.SetEquals(plan.Outputs.Select(o => Path.Combine(stage, o.Relative)))) {
				throw new IOException($"拆分结果与预检清单不一致，未提交此文档：{source}");
			}
			foreach (var output in plan.Outputs) {
				CheckCancellation();
				Commit(Path.Combine(stage, output.Relative), output.Target);
			}
		}
		finally {
			Directory.Delete(stage, true);
		}
	}

	void Commit(string temp, string target) {
		using (var result = new PdfReader(temp)) {
			if (result.NumberOfPages <= 0 || result.IsRebuilt()) {
				throw new IOException("提取结果为空或文件结构损坏：" + target);
			}
		}
		Tracker.TraceMessage(Tracker.Category.OutputFile, target);
		var exists = File.Exists(target);
		if (exists && !FileHelper.CheckOverwrite(target)) {
			_Skipped++;
			return;
		}
		CheckCancellation();
		Directory.CreateDirectory(Path.GetDirectoryName(target));
		if (exists) {
			File.Replace(temp, target, null);
		}
		else {
			File.Move(temp, target);
		}
		_Completed++;
		Tracker.TraceMessage(Tracker.Category.Alert, $"成功提取文件内容到 <<{target}>>。");
	}
}
