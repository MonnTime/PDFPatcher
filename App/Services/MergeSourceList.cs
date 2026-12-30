using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Services;

// 文件夹和列表文件都可能指向不存在的文件。只有用户显式插入的空白页才能成为 Empty。
internal static class MergeSourceList
{
	internal static bool Supported(string path) => PdfDocumentCreator.SupportedFileTypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

	static void CheckPath(string path) {
		for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current)) {
			if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
				throw new IOException("不能通过重解析点添加文件：" + current);
		}
	}

	internal static async Task<SourceItem> Read(string path, Func<bool> cancelled, BookmarkElement entry = null) {
		await Dispatcher.Yield(DispatcherPriority.Background);
		if (cancelled()) throw new OperationCanceledException();
		SourceItem source;
		if (entry != null && String.IsNullOrEmpty(path)) source = SourceItem.Create();
		else {
			path = Path.GetFullPath(path);
			CheckPath(path);
			if (Directory.Exists(path)) source = new SourceItem.Folder(path);
			else {
				if (!Supported(path)) throw new IOException("不支持的文件：" + path);
				source = SourceItem.Create(path);
				if (source is SourceItem.Empty) throw new IOException("无法添加文件：" + path);
			}
		}
		if (entry != null) {
			var title = new BookmarkSettings(entry);
			source.Bookmark = String.IsNullOrEmpty(title.Title) ? null : title;
			if (source is SourceItem.Pdf pdf) {
				var range = entry.GetAttribute(Constants.PageRange);
				PatchDocumentBatch.ValidateRange(range, pdf.FilePageCount);
				pdf.PageRanges = range;
			}
		}
		else if (source is SourceItem.Folder) {
			var mode = AppContext.Merger.SubFolder;
			var files = Directory.GetFiles(path).Where(Supported).ToArray();
			var dirs = mode == MergerOptions.SubFolderPosition.Exclude ? Array.Empty<string>() : Directory.GetDirectories(path);
			if (mode == MergerOptions.SubFolderPosition.WithFiles) {
				files = files.Concat(dirs.Select(d => d + "\\")).ToArray();
				dirs = [];
			}
			SourceItem.SortFileList(files);
			foreach (var child in dirs.Concat(files)) source.Items.Add(await Read(child.TrimEnd('\\'), cancelled));
		}
		return source;
	}

	internal static async Task<List<SourceItem>> Load(string file, Func<bool> cancelled) {
		CheckPath(file);
		var xml = AutoBookmarkBatch.ReadXml(file);
		if (xml.Bookmarks.Count == 0) throw new IOException("文件中没有合并列表。");
		var folder = new FilePath(Path.GetDirectoryName(file));
		async Task<List<SourceItem>> Children(BookmarkContainer parent) {
			var result = new List<SourceItem>();
			foreach (BookmarkElement entry in parent.SubBookmarks) {
				var path = entry.GetAttribute(Constants.DestinationAttributes.Path);
				if (path.Length == 0 && entry.HasAttribute(Constants.DestinationAttributes.Page))
					throw new IOException("请加载合并列表，书签信息文件应在下方指定。");
				var item = await Read(path.Length == 0 ? "" : folder.Combine(path).ToString(), cancelled, entry);
				if (entry.HasSubBookmarks) item.Items.AddRange(await Children(entry));
				result.Add(item);
			}
			return result;
		}
		return await Children(xml.BookmarkRoot);
	}

	internal static void Save(List<SourceItem> items, string file, string info, string[] open) {
		if (!FileHelper.HasExtension(file, ".xml")) throw new IOException("列表应保存为 XML 文件。");
		if (open.Any(p => String.Equals(Path.GetFullPath(p), file, StringComparison.OrdinalIgnoreCase))
			|| info.Length > 0 && String.Equals(Path.GetFullPath(info), file, StringComparison.OrdinalIgnoreCase))
			throw new IOException("不能覆盖已打开的文档或指定的信息文件。");
		var inputs = ViewModels.MergerViewModel.Tree(items).Where(i => i is SourceItem.Pdf or SourceItem.Image)
			.Select((i, n) => new BatchPath(n + 1, i.FilePath)).ToList();
		void Check() {
			var issue = BatchPathPreflight.Check(BatchOperation.Write, inputs, [new BatchPath(1, file)]).FirstOrDefault(i => i.Blocking);
			if (issue != null) throw new IOException(issue.Message);
		}
		Check();
		var hash = PatchDocumentBatch.Hash(file);
		if (hash != null && !Dialogs.ConfirmYesNo("是否覆盖已有列表文件？\n" + file)) return;
		// 保持相对路径的基准目录，原序列化器按目标位置计算相对路径。
		var temp = Path.Combine(Path.GetDirectoryName(file), ".pdfpatcher-" + Guid.NewGuid().ToString("N") + ".xml");
		try {
			SourceItemSerializer.Serialize(items, temp);
			var xml = AutoBookmarkBatch.ReadXml(temp);
			if (xml.GetElementsByTagName(Constants.Bookmark).Count != ViewModels.MergerViewModel.Tree(items).Count())
				throw new IOException("保存的列表项目数不一致。");
			Check();
			if (PatchDocumentBatch.Hash(file) != hash) throw new IOException("列表文件已变化，请重新确认。");
			if (hash == null) File.Move(temp, file);
			else File.Replace(temp, file, null);
		}
		finally { if (File.Exists(temp)) File.Delete(temp); }
	}
}
