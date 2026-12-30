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

namespace PDFPatcher.Services;

// PatchDocument 只接收本批独占的暂存路径，不让它创建同名 .tmp 或直接截断目标。
internal sealed class PatchDocumentBatch(PatcherOptions options, ImporterOptions importer)
{
	sealed class Item(SourceItem.Pdf pdf, int row, string info) {
		internal readonly SourceItem.Pdf Pdf = pdf;
		internal readonly int Row = row;
		internal readonly string Source = Path.GetFullPath(pdf.FilePath);
		internal readonly string Info = info;
		internal string Target, SourceHash, InfoHash, TargetHash;
		internal bool Skip;
		internal bool KeepBookmarks;
		internal bool InPlace => String.Equals(Source, Target, StringComparison.OrdinalIgnoreCase);
	}

	readonly List<BatchPath> _Inputs = [], _Outputs = [];
	readonly string _Stage = ".pdfpatcher-" + Guid.NewGuid().ToString("N");

	internal bool ShowMessage(string text) => !text.Contains(_Stage);

	static void CheckCancellation() {
		if (AppContext.Abort) throw new OperationCanceledException();
	}

	static string Hash(string file) {
		if (String.IsNullOrEmpty(file) || !File.Exists(file)) return null;
		using var sha = SHA256.Create();
		using var stream = File.OpenRead(file);
		return Convert.ToBase64String(sha.ComputeHash(stream));
	}

	void Preflight() {
		CheckCancellation();
		var error = BatchPathPreflight.Check(BatchOperation.SaveInPlace, _Inputs, _Outputs).FirstOrDefault(i => i.Blocking);
		if (error != null) throw new IOException(error.Message);
	}

	void Recheck(Item item) {
		Preflight();
		if (Hash(item.Source) != item.SourceHash || Hash(item.Info) != item.InfoHash
			|| !item.InPlace && Hash(item.Target) != item.TargetHash) {
			throw new IOException($"第 {item.Row} 行源文件、信息文件或目标已变化，请重新确认。");
		}
		CheckCancellation();
	}

	// 同名 OCR 导出也可能以 PDF信息 或 #版本 开头，不能将识别正文当书签导入。
	static void CheckInfo(string path) {
		const string wrongType = "同名文件是识别结果，请取消勾选“批量时导入同名 XML 或 TXT”：";
		if (FileHelper.HasExtension(path, Constants.FileExtensions.Xml)) {
			using var reader = XmlReader.Create(path, new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit });
			if (reader.MoveToContent() != XmlNodeType.Element || reader.Name != Constants.PdfInfo)
				throw new InvalidDataException("信息文件格式有误：" + path);
			while (reader.Read()) {
				CheckCancellation();
				if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1 && reader.Name == Constants.Ocr.Result)
					throw new InvalidDataException(wrongType + path);
			}
			return;
		}
		// 与 OutlineManager 的版本头探测一致，StreamReader 另按 BOM 识别编码。
		var prefix = new byte[20];
		using var input = File.OpenRead(path);
		if (input.Read(prefix, 0, prefix.Length) < prefix.Length) throw new InvalidDataException("简易书签内容不足：" + path);
		input.Position = 0;
		var encoding = Constants.Encoding.Encodings.FirstOrDefault(e => {
			if (e == null) return false;
			var header = e.GetString(prefix);
			return header.HasPrefix("#版本") || header.HasPrefix("＃版本");
		}) ?? Encoding.Default;
		using var text = new StreamReader(input, encoding);
		while (text.ReadLine() is string line) {
			CheckCancellation();
			if (line.HasPrefix("#识别页码=") || line.HasPrefix("#识别图片=")) throw new InvalidDataException(wrongType + path);
			// 旧导入器按缩进标记长度推进，空标记会让下一行无法结束。
			if (line.Length == 6 && (line.HasPrefix("#缩进标记") || line.HasPrefix("＃缩进标记")) && "=﹦＝:：".Contains(line[5]))
				throw new InvalidDataException("简易书签的缩进标记不能为空：" + path);
		}
	}

	string Expand(Item item, string template, bool multiple) {
		var info = item.Pdf.DocInfo;
		if (!String.IsNullOrEmpty(item.Info)) {
			CheckInfo(item.Info);
			var import = new DocInfoImporter(importer, item.Info);
			info = import.ImportDocumentInformation() ?? info;
			Tracker.TraceMessage("将导入同名信息文件：" + item.Info);
		}
		using var pdf = PdfHelper.OpenPdfFile(item.Source, true, false);
		if (pdf.NumberOfPages < 1 || pdf.NumberOfPages != item.Pdf.PageCount)
			throw new InvalidDataException("文档页数已变化，请重新添加：" + item.Source);
		item.KeepBookmarks = !options.RemoveBookmarks && pdf.Catalog.GetAsDict(PdfName.OUTLINES)?.Get(PdfName.FIRST) != null;
		foreach (var settings in options.PageSettings.Prepend(options.UnifiedPageSettings)) ValidateRange(settings.PageRanges, pdf.NumberOfPages);
		if (FileHelper.HasFileNameMacro(template)) {
			// 与 Worker 一致：先导入属性，再展开作者、标题等替代符。
			pdf.SeparateConjoinedRootAndInfo();
			DocInfoImporter.ImportDocumentInformation(options.MetaData.SpecifyMetaData ? options.MetaData : info, pdf, item.Source);
			template = Worker.ReplaceTargetFileNameMacros(item.Source, template, pdf);
		}
		else if (multiple) {
			var folder = Directory.Exists(Path.Combine(item.Pdf.FolderName, template)) ? template : Path.GetDirectoryName(template);
			template = FileHelper.CombinePath(folder, item.Pdf.FileName);
		}
		if (String.IsNullOrWhiteSpace(Path.GetFileName(template))) throw new IOException($"第 {item.Row} 行缺少目标文件名。");
		return FileHelper.MakePathRootedAndWithExtension(template, item.Source, Constants.FileExtensions.Pdf, true);
	}

	// 原解析器会在无有效项时回退到全页，不能把输入错误当作全选。
	internal static void ValidateRange(string range, int pages) {
		if (String.IsNullOrWhiteSpace(range)) return;
		bool Valid(string s) => int.TryParse(s, out int n) && n != 0 && n >= -pages && n <= pages;
		foreach (var group in range.Split(',', ';')) {
			if (String.IsNullOrWhiteSpace(group)) throw new ArgumentException("页码范围含有空项。");
			foreach (var token in group.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)) {
				int i = token.IndexOf('-', 1);
				if (i < 0 ? !Valid(token) : !Valid(token.Substring(0, i)) || !Valid(token.Substring(i + 1)))
					throw new ArgumentException($"页码无效：{token}，文档共 {pages} 页。");
			}
		}
	}

	internal void Run(SourceItem.Pdf[] files, string template, bool importInfo, string[] openDocuments, Action accepted) {
		Tracker.SetTotalProgressGoal(files.Length);
		var items = files.Select((file, i) => new Item(file, i + 1,
			importInfo && files.Length > 1 ? file.GetInfoFileName() : null)).ToArray();
		foreach (var item in items) {
			_Inputs.Add(new BatchPath(item.Row, item.Source));
			if (!String.IsNullOrEmpty(item.Info)) _Inputs.Add(new BatchPath(item.Row, item.Info));
		}
		Preflight();
		foreach (var item in items) {
			CheckCancellation();
			item.SourceHash = Hash(item.Source) ?? throw new IOException("找不到源文件：" + item.Source);
			item.InfoHash = Hash(item.Info);
			item.Target = Expand(item, template, items.Length > 1);
			_Outputs.Add(new BatchPath(item.Row, item.Target));
		}
		Preflight();
		var opened = new HashSet<string>(openDocuments.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
		foreach (var item in items) {
			item.Target = Path.GetFullPath(item.Target);
			if (opened.Contains(item.Target)) throw new IOException("不能覆盖编辑器或探查器中打开的文档：" + item.Target);
			item.TargetHash = item.InPlace ? item.SourceHash : Hash(item.Target);
		}
		foreach (var item in items) {
			Recheck(item);
			if (item.InPlace) {
				string info = String.IsNullOrEmpty(item.Info) ? "" : "\n同时导入：" + item.Info;
				item.Skip = !(Dialogs.ConfirmYesNoCancel($"第 {item.Row} 行将直接修改原始 PDF 文件，是否继续？\n{item.Target}{info}\n选择“否”跳过此文件。")
					?? throw new OperationCanceledException());
			}
			else if (item.TargetHash != null) item.Skip = !FileHelper.CheckOverwrite(item.Target);
		}
		CheckCancellation();
		accepted();
		foreach (var item in items) {
			Recheck(item);
			if (item.Skip) {
				Tracker.TraceMessage(Tracker.Category.Notice, $"跳过第 {item.Row} 行：{item.Target}");
				Tracker.ReportItem(ShellEventKind.Skipped);
				continue;
			}
			Generate(item);
			Tracker.ReportItem(ShellEventKind.Succeeded);
			Tracker.TraceMessage(Tracker.Category.OutputFile, item.Target);
			Tracker.TraceMessage(Tracker.Category.Alert, $"成功修改文档：<<{item.Target}>>。");
		}
	}

	void Generate(Item item) {
		var folder = Path.GetDirectoryName(item.Target);
		var temp = Path.Combine(folder, _Stage + ".pdf");
		if (!String.Equals(new FilePath(temp).Normalize().ToString(), temp, StringComparison.OrdinalIgnoreCase))
			throw new IOException("无法确认临时输出路径：" + folder);
		Directory.CreateDirectory(folder);
		Recheck(item);
		CheckTemporary(temp);
		bool cleanup = false;
		try {
			using (File.Open(temp, FileMode.CreateNew)) { cleanup = true; }
			CheckTemporary(temp);
			bool failed = false;
			void Observe(Tracker.Category category, string text) => failed |= category == Tracker.Category.Error;
			Tracker.MessageObserver += Observe;
			try {
				if (!Worker.PatchDocument(item.Pdf, temp, item.Info, importer, options, true)) failed = true;
			}
			finally { Tracker.MessageObserver -= Observe; }
			CheckCancellation();
			if (failed) throw new IOException($"第 {item.Row} 行未生成有效文档，未提交：{item.Target}");
			CheckTemporary(temp);
			using (var pdf = new PdfReader(temp)) {
				if (pdf.IsRebuilt() || pdf.NumberOfPages != item.Pdf.PageCount)
					throw new InvalidDataException("生成的 PDF 结构或页数异常：" + item.Target);
				if (item.KeepBookmarks && pdf.Catalog.GetAsDict(PdfName.OUTLINES)?.Get(PdfName.FIRST) == null)
					throw new InvalidDataException("书签意外丢失，请检查同名信息文件或取消导入：" + item.Target);
				for (int i = 1; i <= pdf.NumberOfPages; i++) {
					CheckCancellation();
					// GetPageSize 会将颠倒的坐标归一化，需直接检查裁减后的边界。
					var page = pdf.GetPageN(i);
					CheckBox(page.GetAsArray(PdfName.MEDIABOX), i);
					if (page.GetAsArray(PdfName.CROPBOX) is PdfArray crop) CheckBox(crop, i);
					pdf.GetPageContent(i);
				}
			}
			Recheck(item);
			CheckTemporary(temp);
			if (item.TargetHash == null) File.Move(temp, item.Target);
			else File.Replace(temp, item.Target, null);
			cleanup = false;
		}
		catch (Exception ex) when (ex.Message.Contains(_Stage)) {
			throw new IOException($"第 {item.Row} 行暂存或提交失败：{item.Target}", ex);
		}
		finally {
			if (cleanup) {
				try {
					CheckTemporary(temp);
					File.Delete(temp);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
					Tracker.TraceMessage(Tracker.Category.Notice, "未能清理暂存文件，目标为：" + item.Target);
				}
			}
		}
	}

	static void CheckBox(PdfArray box, int page) {
		if (box == null || box.Size != 4 || !(box.GetAsNumber(2)?.FloatValue > box.GetAsNumber(0)?.FloatValue
			&& box.GetAsNumber(3)?.FloatValue > box.GetAsNumber(1)?.FloatValue))
			throw new InvalidDataException($"第 {page} 页尺寸无效，请检查页面尺寸和留白设置。");
	}

	static void CheckTemporary(string path) {
		if (BatchPathPreflight.Check(BatchOperation.Write, [], [new BatchPath(1, path)]).Any(i => i.Blocking))
			throw new IOException("无法确认修改文档的暂存路径。");
	}
}
