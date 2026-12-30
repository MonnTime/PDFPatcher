using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using PDFPatcher.Services.Ocr;
using C = PDFPatcher.Model.AutoBookmarkCondition;

namespace PDFPatcher.Services;

internal static class AutoBookmarkBatch
{
	internal static void Run(string[] files, string target, AutoBookmarkOptions options, string[] open, Action accepted) {
		Tracker.SetTotalProgressGoal(files.Length);
		if (Path.HasExtension(target) && Path.GetExtension(target).ToLowerInvariant() is not (".xml" or ".txt") && !Directory.Exists(target))
			throw new ArgumentException("请选择 XML 信息文件或 TXT 简易文本书签。");
		// 两个功能均为每份 PDF 输出同名 XML/TXT，复用同一套路径展开、确认、摘要和提交。
		var batch = new OcrBatch(files, target, null, false);
		var opened = new HashSet<string>(open.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
		foreach (var pattern in options.IgnorePatterns) pattern.CreateMatcher();
		void Validate(OcrBatch.Job job) {
			if (opened.Contains(job.Output)) throw new IOException("不能覆盖编辑器中打开的文档：" + job.Output);
			using var pdf = PdfHelper.OpenPdfFile(job.Source, true, false);
			int pages = pdf.NumberOfPages;
			ValidatePages(options.PageRanges, pages);
			foreach (var rule in options.LevelAdjustment) ValidateCondition(rule.Condition, pages);
		}
		batch.Run(Validate, (job, path) => Generate(job.Source, path, options), true, accepted);
	}

	static void ValidatePages(string text, int pages) {
		OcrBatch.ValidatePages(text, pages);
		if (PageRangeCollection.Parse(text, 1, pages, true).Any(r => r.StartValue > r.EndValue))
			throw new ArgumentException("自动生成书签不支持倒序页码：" + text);
	}

	internal static void ValidateCondition(C condition, int? pages = null) {
		switch (condition) {
			case C.MultiCondition group when group.Conditions.Count > 0:
				foreach (var child in group.Conditions) ValidateCondition(child, pages);
				return;
			case C.FontNameCondition font when !String.IsNullOrWhiteSpace(font.FontName): return;
			case C.TextSizeCondition size when size.MinSize >= 0 && size.MaxSize >= size.MinSize && size.MaxSize <= Single.MaxValue: return;
			case C.TextPositionCondition pos when pos.MinValue == pos.MaxValue:
				throw new ArgumentException("坐标范围不含两端，请指定不同的最小值和最大值。");
			case C.TextPositionCondition pos when pos.Position is >= 1 and <= 4 && pos.MinValue < pos.MaxValue
				&& pos.MinValue >= Single.MinValue && pos.MaxValue <= Single.MaxValue: return;
			case C.PageRangeCondition range when !String.IsNullOrWhiteSpace(range.PageRange):
				if (pages.HasValue) ValidatePages(range.PageRange, pages.Value);
				return;
			case C.TextCondition text when !String.IsNullOrEmpty(text.Pattern?.Text):
				text.Pattern.CreateMatcher();
				return;
		}
		throw new ArgumentException("请检查筛选条件：" + condition?.Name + "，内容不能为空，最小值不能超过最大值。");
	}

	internal static PdfInfoXmlDocument ReadXml(string path) {
		var doc = new PdfInfoXmlDocument { XmlResolver = null };
		using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
		doc.Load(reader);
		if (doc.DocumentElement?.Name != Constants.PdfInfo) throw new InvalidDataException("请选择 PDF 信息文件。");
		return doc;
	}

	static void Generate(string source, string path, AutoBookmarkOptions options) {
		bool failed = false, completed = false;
		void Observe(Tracker.Category category, string message) {
			failed |= category == Tracker.Category.Error;
			completed |= category == Tracker.Category.Alert && message.Contains(path);
		}
		Tracker.MessageObserver += Observe;
		Tracker.TemporaryOutput = path;
		try {
			Worker.CreateBookmark(source, path, options);
		}
		finally {
			Tracker.TemporaryOutput = null;
			Tracker.MessageObserver -= Observe;
		}
		OcrBatch.CheckCancellation();
		if (failed || !completed) throw new IOException("未能完成书签识别：" + source);
		var doc = ReadXml(path);
		if (doc.PdfDocumentPath != source || !Int32.TryParse(doc.DocumentElement.GetAttribute(Constants.Info.PageNumber), out var pages)
			|| !doc.BookmarkRoot.HasSubBookmarks) throw new InvalidDataException("未生成有效书签，请检查页码、标题尺寸及过滤条件：" + source);
		var text = path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
		var entries = Entries(doc.BookmarkRoot, pages, text).ToArray();
		if (text) WriteText(path, doc, pages, entries);
		// 旧处理器跳过首页正文时不计进度。只有确实生成并复读了首页书签才计入这一页。
		if (options.CreateBookmarkForFirstPage && PageRangeCollection.Parse(options.PageRanges, 1, pages, true).IsInRange(1))
			Tracker.IncrementProgress(1);
	}

	static void WriteText(string path, PdfInfoXmlDocument doc, int pages, (int, string, int)[] expected) {
		var source = doc.PdfDocumentPath;
		// CreateBookmark 即使接收 .txt 也写 XML。仅在隔离目录内转换，并用实际文件解析器复读。
		using (var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false, true))) {
			writer.WriteLine("#版本=" + Constants.InfoDocVersion);
			writer.WriteLine("#" + Constants.Info.DocumentPath + "=" + source);
			writer.WriteLine("#缩进标记=\t");
			writer.WriteLine("#首页页码=1");
			OutlineManager.WriteSimpleBookmark(writer, doc.BookmarkRoot, 0, "\t");
		}
		var result = new PdfInfoXmlDocument();
		OutlineManager.ImportSimpleBookmarks(path, result);
		if (result.PdfDocumentPath != source || !expected.SequenceEqual(Entries(result.BookmarkRoot, pages, true)))
			throw new InvalidDataException("简易文本不能完整保留书签，请改用 XML。");
	}

	static IEnumerable<(int, string, int)> Entries(BookmarkContainer parent, int pages, bool text, int depth = 0) {
		foreach (BookmarkElement item in parent.SubBookmarks) {
			OcrBatch.CheckCancellation();
			if (String.IsNullOrWhiteSpace(item.Title) || item.Page < 1 || item.Page > pages)
				throw new InvalidDataException("书签缺少标题或目标页码无效。");
			if (text && (item.Title[0] is '#' or '＃' && item.Title.IndexOfAny(['=', '﹦', '＝', ':', '：']) >= 0
				|| item.Title.IndexOfAny(['\r', '\n']) >= 0))
				throw new InvalidDataException("标题含简易书签指令或换行，请改用 XML。");
			yield return (depth, item.Title, item.Page);
			foreach (var entry in Entries(item, pages, text, depth + 1)) yield return entry;
		}
	}
}
