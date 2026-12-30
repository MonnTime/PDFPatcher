using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PageFields = PDFPatcher.Constants.Content.PageSettings;

namespace PDFPatcher.Services;

internal sealed class InfoExportBatch(ExporterOptions options, string[] openDocuments)
{
	sealed class Job(int row, string source, string target) {
		internal readonly int Row = row;
		internal readonly string Source = source, Target = target;
		internal string Stage, SourceHash, TargetHash;
		internal bool Skip;
		internal readonly List<Output> Outputs = [];
	}

	sealed record Output(string Temporary, string Target, string OriginalHash);
	readonly string _StageName = ".pdfpatcher-" + Guid.NewGuid().ToString("N");
	readonly List<BatchPath> _Inputs = [], _Outputs = [];
	readonly HashSet<string> _Opened = new(openDocuments.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
	internal bool ShowMessage(string message) => !message.Contains(_StageName) && message != "完成导出任务。";

	static void CancelIfRequested() {
		if (AppContext.Abort) throw new OperationCanceledException();
	}

	static string Hash(string path) {
		if (!File.Exists(path)) return null;
		using var stream = File.OpenRead(path);
		using var sha = SHA256.Create();
		return Convert.ToBase64String(sha.ComputeHash(stream));
	}

	void Check() {
		CancelIfRequested();
		var issue = BatchPathPreflight.Check(BatchOperation.Write, _Inputs, _Outputs).FirstOrDefault(i => i.Blocking);
		if (issue != null) throw new IOException(issue.Message);
		foreach (var output in _Outputs)
			if (_Opened.Contains(Path.GetFullPath(output.FileName))) throw new IOException("不能覆盖已打开的文档：" + output.FileName);
	}

	static string Expand(string source, string target, bool multiple) {
		var root = Path.GetDirectoryName(source);
		var ext = Path.GetExtension(target);
		if (multiple) {
			// 旧页面的无目录批量名称（如 out.xml）表示每个源目录下的 out 子目录。
			var dir = Path.GetDirectoryName(target);
			if (String.IsNullOrEmpty(dir)) dir = Path.GetFileNameWithoutExtension(target);
			if (Directory.Exists(Path.Combine(root, target))) { dir = target; ext = ".xml"; }
			target = Path.Combine(dir, Path.GetFileNameWithoutExtension(source) + ext);
		}
		if (String.IsNullOrWhiteSpace(Path.GetFileName(target))) throw new IOException("请指定信息文件名。");
		if (ext.Length == 0) target += ".xml";
		else if (ext.ToLowerInvariant() is not (".xml" or ".txt")) throw new IOException("请选择 XML 或 TXT 文件。");
		if (String.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(target))) throw new IOException("信息文件名不能为空。");
		return Path.Combine(root, target);
	}

	internal void Run(string[] sources, string target, Action accepted) {
		Tracker.SetTotalProgressGoal(sources.Length);
		var jobs = new List<Job>();
		try {
			foreach (string file in sources) {
				int row = jobs.Count + 1;
				var source = Path.GetFullPath(file);
				var output = Expand(source, target, sources.Length > 1);
				_Inputs.Add(new BatchPath(row, file));
				_Outputs.Add(new BatchPath(row, output));
				jobs.Add(new Job(row, source, Path.GetFullPath(output)));
			}
			Check();
			foreach (var job in jobs) {
				CancelIfRequested();
				job.SourceHash = Hash(job.Source) ?? throw new IOException("找不到源文件：" + job.Source);
				job.TargetHash = Hash(job.Target);
				ValidateSource(job);
			}
			foreach (var job in jobs) {
				CancelIfRequested();
				job.Skip = job.TargetHash != null && !FileHelper.CheckOverwrite(job.Target);
			}
			// 数据流和图片的实际名称只有生成后才知道。所有附属文件也须先整批检查。
			foreach (var job in jobs.Where(j => !j.Skip)) Generate(job);
			Check();
			foreach (var job in jobs.Where(j => !j.Skip)) {
				foreach (var output in job.Outputs) {
					CancelIfRequested();
					if (output.Target != job.Target && output.OriginalHash != null && !FileHelper.CheckOverwrite(output.Target)) {
						job.Skip = true;
						break;
					}
				}
			}
			CancelIfRequested();
			accepted();
			foreach (var job in jobs) {
				Check();
				if (job.Skip) {
					Tracker.TraceMessage(Tracker.Category.Notice, "跳过信息文件及其附属文件：" + job.Target);
					Tracker.ReportItem(ShellEventKind.Skipped);
					continue;
				}
				Commit(job);
				Tracker.ReportItem(ShellEventKind.Succeeded);
				Tracker.TraceMessage(Tracker.Category.OutputFile, job.Target);
				Tracker.TraceMessage(Tracker.Category.Alert, "成功导出信息文件到 <<" + job.Target + ">>。");
			}
		}
		catch (Exception ex) when (ex.Message.Contains(_StageName)) {
			throw new IOException(ex.Message.Replace(_StageName, "信息文件暂存目录"), ex);
		}
		finally {
			foreach (var job in jobs.Where(j => j.Stage != null)) {
				try {
					CheckPath(Path.Combine(job.Stage, "check"));
					Directory.Delete(job.Stage, true);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
					Tracker.TraceMessage(Tracker.Category.Notice, "无法清理暂存目录，目标为：" + job.Target);
				}
			}
		}
	}

	static void CheckPath(string file) {
		var issue = BatchPathPreflight.Check(BatchOperation.Write, [], [new BatchPath(1, file)]).FirstOrDefault(i => i.Blocking);
		if (issue != null) throw new IOException(issue.Message);
	}

	void ValidateSource(Job job) {
		using var pdf = PdfHelper.OpenPdfFile(job.Source, true, false);
		var encoding = (Encoding)options.GetEncoding().Clone();
		encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
		try {
			encoding.GetBytes("PDF信息程序名称文件位置导出时间页数版本文档书签标题");
			if (FileHelper.HasExtension(job.Target, ".txt")) {
				pdf.ConsolidateNamedDestinations();
				using var text = new StringWriter();
				var exporter = new DocInfoExporter(pdf, options);
				DocInfoExporter.WriteDocumentInfoAttributes(text, job.Source, pdf.NumberOfPages);
				exporter.ExportDocument(text);
				exporter.ExportBookmarks(OutlineManager.GetBookmark(pdf, new UnitConverter()), text, 0, false);
				encoding.GetByteCount(text.ToString());
				return;
			}
		}
		catch (EncoderFallbackException) { throw new IOException("所选编码不能完整表示信息文件，请使用 UTF-8：" + job.Source); }
		if (options.ExtractPageContent) {
			PatchDocumentBatch.ValidateRange(options.ExtractPageRange, pdf.NumberOfPages);
			if (options.ExtractImages) {
				var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (var page in PageRangeCollection.Parse(options.ExtractPageRange, 1, pdf.NumberOfPages, true).SelectMany(r => r)) {
					var name = page.ToString(String.IsNullOrEmpty(options.Images.FileMask) ? "0" : options.Images.FileMask);
					if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !names.Add(name))
						throw new IOException("图片文件名无效或重复：" + name);
					CheckPath(Path.Combine(Path.GetDirectoryName(job.Target), Path.GetFileNameWithoutExtension(job.Target), "图片文件", name + ".dat"));
				}
			}
		}
		if (options.ExportBinaryStream) {
			// 旧处理器把 PDF 字典键及字体名拼入文件名，写入前排除路径字符。
			CheckNames(pdf.Trailer);
			for (int i = 1; i < pdf.XrefSize; i++) {
				CancelIfRequested();
				CheckNames(pdf.GetPdfObjectRelease(i));
			}
		}
	}

	static void CheckNames(PdfObject value) {
		static void CheckName(string name) {
			if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new IOException("PDF 中的名称不能安全用作数据流文件名。");
		}
		if (value is PdfDictionary dict) {
			if (dict.GetAsString(PdfName.FONTFAMILY) is PdfString family) CheckName(family.ToString());
			if (dict.GetAsName(PdfName.FONTNAME) is PdfName font) CheckName(font.ToString().Substring(1));
			foreach (var pair in dict) {
				CheckName(PdfHelper.DecodeKeyName(pair.Key));
				CheckNames(pair.Value);
			}
		}
		else if (value is PdfArray array) foreach (var child in array.ArrayList) CheckNames(child);
	}

	void Generate(Job job) {
		Check();
		var folder = Path.GetDirectoryName(job.Target);
		var stage = Path.Combine(folder, _StageName + "-" + job.Row);
		var temp = Path.Combine(stage, "result" + Path.GetExtension(job.Target));
		CheckPath(temp);
		if (Directory.Exists(stage)) throw new IOException("信息文件暂存目录已存在。");
		Directory.CreateDirectory(stage);
		job.Stage = stage;
		CheckPath(temp);
		using var held = File.OpenRead(job.Source);
		if (Hash(job.Source) != job.SourceHash) throw new IOException("源文件已变化：" + job.Source);
		bool completed = false, failed = false;
		void Observe(Tracker.Category category, string message) {
			failed |= category == Tracker.Category.Error;
			completed |= category == Tracker.Category.Alert && message.Contains(temp);
		}
		// ExportInfo 从全局读取设置并改写图片目录。外壳互斥期间仅暴露独立副本。
		var original = AppContext.Exporter;
		AppContext.Exporter = options;
		Tracker.MessageObserver += Observe;
		try { Worker.ExportInfo(job.Source, temp); }
		finally {
			Tracker.MessageObserver -= Observe;
			AppContext.Exporter = original;
		}
		CancelIfRequested();
		if (!completed || failed) throw new IOException("信息文件导出失败：" + job.Source);
		Verify(job.Source, temp);
		foreach (var file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories)) {
			if (file == temp) continue;
			CheckPath(file);
			var dir = Directory.GetParent(file);
			if (dir.Parent?.FullName != Path.Combine(stage, "result") || dir.Name is not ("数据流" or "图片文件")
				|| new FileInfo(file).Length == 0) throw new IOException("附属文件位置或长度异常。");
			if (dir.Name == "图片文件") ExtractImageBatch.Validate(file);
			var path = Path.Combine(folder, Path.GetFileNameWithoutExtension(job.Target), dir.Name, Path.GetFileName(file));
			CheckPath(path);
			_Outputs.Add(new BatchPath(job.Row, path));
			job.Outputs.Add(new Output(file, path, Hash(path)));
		}
		job.Outputs.Add(new Output(temp, job.Target, job.TargetHash));
	}

	void Verify(string source, string temp) {
		using var pdf = PdfHelper.OpenPdfFile(source, true, false);
		if (FileHelper.HasExtension(temp, ".txt")) {
			PatchDocumentBatch.CheckInfo(temp);
			var doc = new PdfInfoXmlDocument();
			OutlineManager.ImportSimpleBookmarks(temp, doc);
			pdf.ConsolidateNamedDestinations();
			var tree = OutlineManager.GetBookmark(pdf, new UnitConverter());
			var info = DocInfoExporter.RewriteDocInfoWithEncoding(pdf, AppContext.Encodings.DocInfoEncoding);
			if (doc.PdfDocumentPath != source || !Entries(tree).SequenceEqual(Entries(doc.BookmarkRoot))
				|| (doc.InfoNode.Title ?? "") != (info.Title ?? "") || (doc.InfoNode.Author ?? "") != (info.Author ?? "")
				|| (doc.InfoNode.Subject ?? "") != (info.Subject ?? "") || (doc.InfoNode.Keywords ?? "") != (info.Keywords ?? ""))
				throw new IOException("简易文本无法保留书签，请使用 XML：" + source);
		}
		else {
			var xml = AutoBookmarkBatch.ReadXml(temp);
			if (xml.PdfDocumentPath != source || xml.DocumentElement.GetAttribute(Constants.Info.PageNumber) != pdf.NumberOfPages.ToString()
				|| options.ExportBookmarks && xml.DocumentElement[Constants.DocumentBookmark] == null)
				throw new IOException("导出的信息文件不完整：" + source);
			if (options.ExtractPageSettings) VerifyPageSettings(pdf, xml, source);
		}
	}

	void VerifyPageSettings(PdfReader pdf, PdfInfoXmlDocument xml, string source) {
		// 生成器只写连续正向区间。不能让通用页码解析器把空范围回退成全页。
		int next = 1;
		var groups = xml.DocumentElement.SelectNodes(PageFields.ThisName + "/" + Constants.Content.Page);
		foreach (XmlElement group in groups) {
			var range = group.GetAttribute(Constants.PageRange);
			var ends = range.Split('-');
			if (ends.Length > 2 || !Int32.TryParse(ends[0], out int first) || first != next
				|| !Int32.TryParse(ends[ends.Length - 1], out int last) || last < first || last > pdf.NumberOfPages
				|| group.HasAttribute(Constants.PageFilterTypes.ThisName))
				throw new InvalidDataException($"导出的页面设置范围不连续或无效：{range}，文件：{source}");
			var actual = new PageSettings {
				PageSize = group.GetValue(PageFields.MediaBox), CropBox = group.GetValue(PageFields.CropBox),
				TrimBox = group.GetValue(PageFields.TrimBox), ArtBox = group.GetValue(PageFields.ArtBox),
				BleedBox = group.GetValue(PageFields.BleedBox), Rotation = Int32.Parse(group.GetValue(PageFields.Rotation, "0"))
			};
			for (; next <= last; next++) {
				CancelIfRequested();
				var expected = PageSettings.FromReader(pdf, next, options.UnitConverter);
				if (!PageSettings.HavingSameDimension(expected, actual))
					throw new InvalidDataException($"导出后第 {next} 页尺寸、裁剪或旋转复读不一致：{source}");
			}
		}
		if (next <= pdf.NumberOfPages) throw new InvalidDataException($"导出的页面设置缺少第 {next} 页：{source}");
	}

	static IEnumerable<(int, string, string)> Entries(XmlElement parent, int depth = 0) {
		if (parent == null) yield break;
		foreach (XmlElement entry in parent.SelectNodes(Constants.Bookmark)) {
			yield return (depth, entry.GetAttribute(Constants.BookmarkAttributes.Title), entry.GetAttribute(Constants.DestinationAttributes.Page));
			foreach (var child in Entries(entry, depth + 1)) yield return child;
		}
	}

	void Commit(Job job) {
		if (Hash(job.Source) != job.SourceHash) throw new IOException("源文件已变化：" + job.Source);
		var committed = new Stack<(Output File, string Backup, string GeneratedHash)>();
		var stage = job.Stage;
		try {
			foreach (var output in job.Outputs) {
				CancelIfRequested();
				CheckPath(output.Temporary);
				CheckPath(output.Target);
				bool primary = output.Target == job.Target;
				var generatedHash = primary ? null : Hash(output.Temporary);
				if (Hash(output.Target) != output.OriginalHash) throw new IOException("目标已变化：" + output.Target);
				Directory.CreateDirectory(Path.GetDirectoryName(output.Target));
				CancelIfRequested();
				string backup = null;
				if (output.OriginalHash == null) File.Move(output.Temporary, output.Target);
				else {
					backup = primary ? null : Path.Combine(stage, Guid.NewGuid().ToString("N"));
					File.Replace(output.Temporary, output.Target, backup);
				}
				if (!primary) committed.Push((output, backup, generatedHash));
			}
		}
		catch {
			foreach (var (file, backup, generatedHash) in committed) {
				try {
					CheckPath(file.Target);
					if (Hash(file.Target) != generatedHash) throw new IOException("附属文件已被其他程序改变：" + file.Target);
					if (backup == null) File.Move(file.Target, file.Temporary);
					else File.Replace(backup, file.Target, null);
				}
				catch (Exception ex) {
					job.Stage = null;
					Tracker.TraceMessage(Tracker.Category.Error, "附属文件回退失败：" + file.Target);
					Dialogs.ShowError("请保留并检查备份目录：" + stage, ex);
				}
			}
			throw;
		}
	}
}
