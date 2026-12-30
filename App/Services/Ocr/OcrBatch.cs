using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PDFPatcher.Common;
using PDFPatcher.Processor;
using PDFPatcher.Model;

namespace PDFPatcher.Services.Ocr;

internal sealed class OcrBatch
{
	internal sealed class Job(string source, string xml, string output)
	{
		internal readonly string Source = source, Xml = xml, Output = output;
		internal string SourceHash, XmlHash, OutputHash;
		internal string Confirmation;
		internal bool Skip;
	}

	readonly List<Job> _Jobs = [];
	readonly List<BatchPath> _Inputs = [], _Outputs = [];

	internal OcrBatch(string[] files, string result, string target, bool import) {
		if (files.Length == 0 || import && (String.IsNullOrWhiteSpace(result) || String.IsNullOrWhiteSpace(target))) {
			throw new IOException("请指定源文件、识别结果和写回目标。");
		}
		for (int i = 0; i < files.Length; i++) _Inputs.Add(new BatchPath(i + 1, files[i]));
		Preflight();
		for (int i = 0; i < files.Length; i++) {
			var source = Path.GetFullPath(files[i]);
			var name = Path.GetFileNameWithoutExtension(source);
			var root = Path.GetDirectoryName(source);
			string info = null, output = null;
			if (!String.IsNullOrWhiteSpace(result)) {
				info = Path.Combine(root, result);
				if (Directory.Exists(info) || String.IsNullOrEmpty(Path.GetFileName(info))) {
					if (files.Length == 1) throw new IOException("请指定识别结果文件名。");
					info = Path.Combine(info, name + ".xml");
				}
				if (!Path.HasExtension(info)) info += ".xml";
				var ext = Path.GetExtension(info).ToLowerInvariant();
				if (ext != ".xml" && (import || ext != ".txt")) throw new IOException("请指定 XML 识别结果，纯文本仅可导出。");
				if (files.Length > 1) info = Path.Combine(Path.GetDirectoryName(info), name + ext);
				info = Path.GetFullPath(info);
			}
			if (import) {
				_Inputs.Add(new BatchPath(i + 1, info));
				string path;
				if (!target.Contains("<") && (target.EndsWith("\\") || target.EndsWith("/") || Directory.Exists(Path.Combine(root, target)))) {
					path = Path.Combine(root, target, name + ".pdf");
				}
				else {
					using var pdf = PdfHelper.OpenPdfFile(source, true, false);
					var expanded = Worker.ReplaceTargetFileNameMacros(source, target, pdf);
					if (files.Length > 1 && expanded == target) throw new IOException("多份写回请选择目标目录或使用文件名替代符。");
					path = Path.Combine(root, expanded);
					if (!Path.HasExtension(path)) path += ".pdf";
				}
				if (!FileHelper.HasExtension(path, ".pdf")) throw new IOException("目标必须为 PDF 文件。");
				output = Path.GetFullPath(path);
			}
			else output = info;
			if (output != null) _Outputs.Add(new BatchPath(i + 1, output));
			_Jobs.Add(new Job(source, import ? info : null, output));
		}
		Preflight();
	}

	internal static void ValidatePages(string text, int pages) {
		if (String.IsNullOrWhiteSpace(text)) return;
		if (text.Split(',', ';').Any(String.IsNullOrWhiteSpace)) throw new ArgumentException("识别页码包含空项。");
		var tokens = text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
		bool Valid(string s) => Int32.TryParse(s, out int n) && n != 0 && n >= -pages && n <= pages;
		foreach (var token in tokens) {
			int sep = token.IndexOf('-', 1);
			if (sep < 0 ? !Valid(token) : !Valid(token.Substring(0, sep)) || !Valid(token.Substring(sep + 1))) {
				throw new ArgumentException($"识别页码无效：{token}，文档共 {pages} 页。");
			}
		}
		var ranges = PageRangeCollection.Parse(text, 1, pages, false);
		var seen = new HashSet<int>();
		if (ranges.Count != tokens.Length) throw new ArgumentException("无法完整解析识别页码。");
		foreach (var range in ranges) {
			foreach (int p in range) {
				if (!seen.Add(p)) throw new ArgumentException("识别页码重复：" + p);
			}
		}
	}

	void Preflight() {
		var problem = BatchPathPreflight.Check(BatchOperation.Write, _Inputs, _Outputs).FirstOrDefault(i => i.Blocking);
		if (problem != null) throw new IOException(problem.Message);
	}

	internal static void CheckCancellation() {
		if (AppContext.Abort) throw new OperationCanceledException();
	}

	static string Fingerprint(string file) {
		if (file == null || !File.Exists(file)) return null;
		using var hash = SHA256.Create();
		using var input = File.OpenRead(file);
		return Convert.ToBase64String(hash.ComputeHash(input));
	}

	void Recheck(Job job) {
		CheckCancellation();
		Preflight();
		if (Fingerprint(job.Source) != job.SourceHash || Fingerprint(job.Xml) != job.XmlHash || Fingerprint(job.Output) != job.OutputHash) {
			throw new IOException("源文件、识别结果或目标已变化，请重新确认。");
		}
		CheckCancellation();
	}

	internal void Run(Action<Job> validate, Action<Job, string> generate, bool reportItems, Action accepted = null, Func<Job, bool> confirm = null) {
		if (reportItems) Tracker.SetTotalProgressGoal(_Jobs.Count);
		foreach (var job in _Jobs) {
			CheckCancellation();
			job.SourceHash = Fingerprint(job.Source) ?? throw new IOException("找不到源文件。");
			job.XmlHash = Fingerprint(job.Xml);
			job.OutputHash = Fingerprint(job.Output);
			validate(job);
		}
		foreach (var job in _Jobs) {
			Recheck(job);
			if (job.Confirmation != null && !(confirm?.Invoke(job) ?? Dialogs.ConfirmYesNo(job.Confirmation))) throw new OperationCanceledException();
			if (job.OutputHash != null) job.Skip = !FileHelper.CheckOverwrite(job.Output);
		}
		CheckCancellation();
		accepted?.Invoke();
		foreach (var job in _Jobs) {
			Recheck(job);
			if (job.Skip) {
				if (reportItems) Tracker.ReportItem(ShellEventKind.Skipped);
				continue;
			}
			Tracker.TraceMessage(Tracker.Category.InputFile, job.Source);
			if (job.Output == null) {
				generate(job, null);
				Recheck(job);
				Tracker.TraceMessage(Tracker.Category.Alert, "分析文档完毕。");
			}
			else {
				var folder = Path.GetDirectoryName(job.Output);
				var stage = Path.Combine(folder, ".ocr-" + Guid.NewGuid().ToString("N"));
				var file = Path.Combine(stage, "result" + Path.GetExtension(job.Output));
				if (Directory.Exists(stage)) throw new IOException("识别暂存目录已存在。");
				Directory.CreateDirectory(stage);
				try {
					CheckStage(file);
					generate(job, file);
					Recheck(job);
					CheckStage(file);
					if (job.OutputHash == null) File.Move(file, job.Output);
					else File.Replace(file, job.Output, null);
				}
				finally {
					try {
						CheckStage(file);
						File.Delete(file);
						Directory.Delete(stage, false);
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
						Tracker.TraceMessage(Tracker.Category.Notice, "未能清理识别暂存目录：" + stage);
					}
				}
				Tracker.TraceMessage(Tracker.Category.OutputFile, job.Output);
				if (job.Xml != null) Tracker.TraceMessage(Tracker.Category.ImportantMessage, "成功写入识别结果到文件：<<" + job.Output + ">>。");
				else Tracker.TraceMessage(Tracker.Category.Alert, "已完成导出信息文件到 <<" + job.Output + ">>。");
			}
			if (reportItems) Tracker.ReportItem(ShellEventKind.Succeeded);
		}
	}

	static void CheckStage(string file) {
		if (BatchPathPreflight.Check(BatchOperation.Write, [], [new BatchPath(1, file)]).Any(i => i.Blocking)) {
			throw new IOException("识别暂存路径异常。");
		}
	}
}
