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
				else {
					_Skipped++;
				}
			}
			Check(inputs, plans.SelectMany(p => p.Outputs.Select(o => new BatchPath(p.Input.Row, o.Target))));
			Tracker.SetTotalProgressGoal(plans.Sum(p => p.Outputs.Count) + _Skipped);
			for (int i = 0; i < _Skipped; i++) {
				Tracker.ReportItem(ShellEventKind.Skipped);
			}
			if (plans.Count == 0) {
				return;
			}
			CheckCancellation();
			accepted();
			foreach (var plan in plans) {
				CheckCancellation();
				Extract(plan);
			}
		}
		catch (OperationCanceledException) {
			Tracker.ReportCancellation();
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
		var context = $"第 {input.Row} 行 {Path.GetFileName(source)}（共 {pages} 页）";
		var excluded = new HashSet<int>(ParseRanges(_Options.ExcludePageRanges, pages, context + "排除页码", false)
			.SelectMany(range => range));
		var groups = _Options.SeparatingMode == 0 ? _Options.PageRanges.Split(';', '；') : null;
		if (groups != null) {
			for (int i = 0; i < groups.Length; i++) {
				var ranges = ParseRanges(groups[i], pages, $"{context}第 {i + 1} 组页码", true);
				CheckGroup(i + 1, ranges);
			}
		}

		void CheckGroup(int group, PageRangeCollection ranges) {
			CheckCancellation();
			var count = ranges.SelectMany(range => range).Where(page => !excluded.Contains(page)).Distinct().Count();
			if (count == 0) {
				throw new ArgumentException($"{context}第 {group} 组没有可提取的页面，请检查页码和排除范围。");
			}
		}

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
			var titles = BookmarkSections(pdf, source);
			if (titles.Count == 0) {
				Tracker.TraceMessage(Tracker.Category.Notice, $"没有可用于拆分的书签：{source}");
				return null;
			}
			for (int i = 0; i < titles.Count; i++) {
				var prefix = _Options.NumberFileNames ? (i + 1).ToText() + " - " : String.Empty;
				var end = i + 1 < titles.Count ? titles[i + 1].Start - 1 : pages;
				CheckGroup(i + 1, PageRangeCollection.CreateSingle(titles[i].Start, end));
				var name = prefix + titles[i].Title + Constants.FileExtensions.Pdf;
				if (Path.GetFileName(name) != name) {
					throw new IOException("书签名称不能包含路径：" + name);
				}
				plan.Outputs.Add((Path.Combine("part", name), Path.Combine(folder, stem, name)));
			}
		}
		else {
			var count = groups?.Length ?? 1 + (pages - 1) / _Options.SeparateByPage;
			for (int i = 1; i <= count; i++) {
				if (groups == null) {
					var start = (i - 1) * _Options.SeparateByPage + 1;
					CheckGroup(i, PageRangeCollection.CreateSingle(start, Math.Min(pages, start + _Options.SeparateByPage - 1)));
				}
				var numbered = _Options.NumberFileNames || i > 1;
				var suffix = (numbered ? $"[{i.ToText()}]" : String.Empty) + Constants.FileExtensions.Pdf;
				plan.Outputs.Add(("part" + suffix, numbered ? Path.Combine(folder, stem + suffix) : target));
			}
		}
		return plan;
	}

	// 旧解析器会忽略坏项、裁剪越界范围，甚至回退到全部页。先验证每个端点，再沿用其倒序和负页码语义。
	PageRangeCollection ParseRanges(string text, int pages, string field, bool include) {
		if (String.IsNullOrWhiteSpace(text) && (!include || String.IsNullOrWhiteSpace(_Options.PageRanges))) {
			return PageRangeCollection.Parse(null, 1, pages, include);
		}
		if (text.Split(',', ';').Any(String.IsNullOrWhiteSpace)) {
			throw new ArgumentException($"{field}无效，请填写有效页码或删除多余的分隔符。");
		}
		var tokens = text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
		bool Valid(string value) => Int32.TryParse(value, out var n) && n != 0 && n >= -pages && n <= pages;
		foreach (var token in tokens) {
			var split = token.IndexOf('-', 1);
			if (split < 0 ? !Valid(token) : !Valid(token.Substring(0, split)) || !Valid(token.Substring(split + 1))) {
				throw new ArgumentException($"{field}无效：“{token}”。请使用 1 至 {pages} 或 -1 至 -{pages} 的页码。");
			}
		}
		var ranges = PageRangeCollection.Parse(text, 1, pages, false);
		if (ranges.Count != tokens.Length) {
			throw new ArgumentException($"{field}无法完整解析，请检查页码格式。");
		}
		return ranges;
	}

	// 与 PdfPageExtractor.SeparateByBookmarks 的有效顶层书签及前言规则一致。
	static List<(int Start, string Title)> BookmarkSections(PdfReader pdf, string source) {
		pdf.ConsolidateNamedDestinations();
		var root = OutlineManager.GetBookmark(pdf, new UnitConverter());
		var titles = new List<(int Start, string Title)>();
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
				titles.Add((1, Path.GetFileNameWithoutExtension(source)));
			}
			titles.Add((page, title));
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
			Tracker.TraceMessage("正在校验并提交拆分文件。");
			Tracker.SetProgressGoal(plan.Outputs.Count);
			foreach (var output in plan.Outputs) {
				CheckCancellation();
				Commit(Path.Combine(stage, output.Relative), output.Target);
				Tracker.ReportItem(ShellEventKind.ProgressDelta);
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
			Tracker.ReportItem(ShellEventKind.Skipped);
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
		Tracker.ReportItem(ShellEventKind.Succeeded);
		Tracker.TraceMessage(Tracker.Category.Alert, $"成功提取文件内容到 <<{target}>>。");
	}
}
