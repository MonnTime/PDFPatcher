using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.ViewModels;

internal sealed class MergerViewModel(OperationRunner runner)
{
	internal SourceItem Root { get; } = SourceItem.Create();
	internal HashSet<SourceItem> Folded { get; } = [];

	internal sealed class Row(SourceItem item, SourceItem parent, int depth, bool folded) : System.ComponentModel.INotifyPropertyChanged
	{
		public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
		internal void Changed() => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(null));
		public SourceItem Item { get; } = item;
		internal SourceItem Parent { get; } = parent;
		public string Name => Item.FileName ?? "<空白页>";
		public string Arrow => !Item.HasSubItems ? "" : folded ? "▶" : "▼";
		public System.Windows.Thickness Indent => new(depth * 16, 0, 0, 0);
		public int Pages => Item is SourceItem.Folder ? Item.RecursivePageCount : Item.PageCount;
		public string Range {
			get => (Item as SourceItem.Pdf)?.PageRanges;
			set {
				if (Item is not SourceItem.Pdf pdf) return;
				PatchDocumentBatch.ValidateRange(value, pdf.FilePageCount);
				pdf.PageRanges = value;
				Changed();
			}
		}
		public string Title {
			get => Item.Bookmark?.Title;
			set {
				if (String.IsNullOrEmpty(value)) Item.Bookmark = null;
				else (Item.Bookmark ??= new BookmarkSettings()).Title = value;
				Changed();
			}
		}
		public System.Windows.FontWeight Weight => Item.Bookmark?.IsBold == true ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal;
		public System.Windows.FontStyle Style => Item.Bookmark?.IsItalic == true ? System.Windows.FontStyles.Italic : System.Windows.FontStyles.Normal;
		public System.Windows.Media.Brush Color => Item.Bookmark?.ForeColor is { A: > 0 } c
			? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B))
			: System.Windows.SystemColors.ControlTextBrush;
	}

	internal IEnumerable<Row> Rows(SourceItem parent, int depth = 0) {
		foreach (var item in parent.Items) {
			var folded = Folded.Contains(item);
			yield return new Row(item, parent, depth, folded);
			if (!folded && item.HasSubItems)
				foreach (var child in Rows(item, depth + 1)) yield return child;
		}
	}

	internal static IEnumerable<SourceItem> Tree(IEnumerable<SourceItem> items) {
		foreach (var item in items) {
			yield return item;
			if (item.HasSubItems)
				foreach (var child in Tree(item.Items)) yield return child;
		}
	}

	internal SourceItem[] Move(Row[] rows, SourceItem parent, int index, bool copy) {
		var children = new HashSet<SourceItem>(rows.Where(r => r.Item.HasSubItems).SelectMany(r => Tree(r.Item.Items)));
		if (children.Contains(parent) || rows.Any(r => r.Item == parent)) throw new ArgumentException("不能将项目放到自身或其子项下。");
		var roots = rows.Where(r => !children.Contains(r.Item)).ToArray();
		var items = roots.Select(r => copy ? r.Item.SnapshotForMerge() : r.Item).ToArray();
		if (!copy) {
			index -= roots.Count(r => r.Parent == parent && parent.Items.IndexOf(r.Item) < index);
			foreach (var r in roots) r.Parent.Items.Remove(r.Item);
		}
		parent.Items.InsertRange(index, items);
		Folded.Remove(parent);
		return items;
	}

	internal static MergerOptions Copy(MergerOptions p) {
		var copy = new MergerOptions {
			AutoBookmarkTitle = p.AutoBookmarkTitle, IgnoreLeadingNumbers = p.IgnoreLeadingNumbers,
			CajSort = p.CajSort, NumericAwareSort = p.NumericAwareSort, SubFolder = p.SubFolder,
			Deduplicate = p.Deduplicate, KeepBookmarks = p.KeepBookmarks, RemoveOrphanBookmarks = p.RemoveOrphanBookmarks,
			ExtraEmptyPageForOddPdf = p.ExtraEmptyPageForOddPdf, FullCompression = p.FullCompression,
			AutoScaleUp = p.AutoScaleUp, AutoScaleDown = p.AutoScaleDown, AutoMaskBWImages = p.AutoMaskBWImages,
			RecompressWithJbig2 = p.RecompressWithJbig2, DeskewImages = p.DeskewImages, DpiX = p.DpiX, DpiY = p.DpiY,
			UnifyPageOrientation = p.UnifyPageOrientation, RotateVerticalPages = p.RotateVerticalPages,
			RotateAntiClockwise = p.RotateAntiClockwise, PageSettings = PatcherViewModel.Copy(p.PageSettings),
			MetaData = PatcherViewModel.Copy(p.MetaData), ViewerPreferences = PatcherViewModel.Copy(p.ViewerPreferences)
		};
		copy.PageLabels.AddRange(p.PageLabels.Select(l => new PageLabel {
			PageNumber = l.PageNumber, Prefix = l.Prefix, StartPage = l.StartPage, Style = l.Style
		}));
		return copy;
	}

	internal void Run(string target, string info, bool individual) {
		if (runner.IsBusy || AppContext.MainForm.IsTaskBusy) return;
		if (!FileHelper.IsPathValid(target) || FileHelper.HasFileNameMacro(target) || String.IsNullOrWhiteSpace(Path.GetFileName(target)))
			throw new ArgumentException("请指定有效的目标文件名。合并文件不支持替代符。");
		var items = Root.Items.ConvertAll(i => i.SnapshotForMerge());
		var open = AppContext.MainForm.ShellBridge.OtherDocumentPaths(null);
		var merger = AppContext.Merger;
		var importer = AppContext.Importer;
		var options = Copy(merger);
		var import = InfoSettings.Copy(importer);
		var dispatcher = Dispatcher.CurrentDispatcher;
		var batch = new MergeDocumentBatch();
		void Accepted() => dispatcher.Invoke(() => {
			AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, target);
			if (!individual && info.Length > 0) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.InfoDocuments, info);
		});
		runner.Run(() => {
			// Worker 读取全局配置；仅在外壳互斥期间提供快照。
			try {
				AppContext.Merger = options;
				AppContext.Importer = import;
				batch.Run(items, target, info, individual, Accepted, open);
			}
			finally {
				AppContext.Merger = merger;
				AppContext.Importer = importer;
			}
		}, batch.ShowMessage);
	}
}
