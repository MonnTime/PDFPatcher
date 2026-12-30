using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;
using Rule = PDFPatcher.AutoBookmarkOptions.LevelAdjustmentOption;

namespace PDFPatcher.ViewModels;

internal sealed class AutoBookmarkViewModel(OperationRunner runner)
{
	public AutoBookmarkOptions Options { get; } = Copy(AppContext.AutoBookmarker);
	public ObservableCollection<Rule> Rules { get; } = new(AppContext.AutoBookmarker.LevelAdjustment
		.Where(r => r?.Condition != null).Select(Clone));
	public ObservableCollection<MatchPattern> Patterns { get; } = new(AppContext.AutoBookmarker.IgnorePatterns
		.Where(p => !String.IsNullOrEmpty(p?.Text)).Select(Clone));

	static MatchPattern Clone(MatchPattern p) => new(p.Text, p.MatchCase, p.FullMatch, p.UseRegularExpression) { Name = p.Name };

	// 旧 Clone 不复制合并前筛选、条件标志和模板名称。
	internal static Rule Clone(Rule rule) => new() {
		AdjustmentLevel = rule.AdjustmentLevel, RelativeAdjustment = rule.RelativeAdjustment,
		FilterBeforeMergeTitle = rule.FilterBeforeMergeTitle, Condition = Clone(rule.Condition)
	};

	static AutoBookmarkCondition Clone(AutoBookmarkCondition condition) {
		AutoBookmarkCondition copy;
		if (condition is AutoBookmarkCondition.MultiCondition group) {
			var result = new AutoBookmarkCondition.MultiCondition();
			foreach (var child in group.Conditions) result.Conditions.Add(Clone(child));
			copy = result;
		}
		else if (condition is AutoBookmarkCondition.TextCondition text) {
			copy = new AutoBookmarkCondition.TextCondition { Pattern = text.Pattern == null ? new MatchPattern() : Clone(text.Pattern) };
		}
		else copy = (AutoBookmarkCondition)condition.Clone();
		copy.IsInclusive = condition.IsInclusive;
		return copy;
	}

	static AutoBookmarkOptions Copy(AutoBookmarkOptions o) => new() {
		PageRanges = o.PageRanges, TitleThreshold = o.TitleThreshold, FirstLineAsTitle = o.FirstLineAsTitle,
		IgnoreSingleCharacterTitle = o.IgnoreSingleCharacterTitle, IgnoreNumericTitle = o.IgnoreNumericTitle,
		MergeAdjacentTitles = o.MergeAdjacentTitles, MergeDifferentSizeTitles = o.MergeDifferentSizeTitles,
		MergeDifferentFontTitles = o.MergeDifferentFontTitles, IgnoreOverlappedText = o.IgnoreOverlappedText,
		AutoHierarchicalArrangement = o.AutoHierarchicalArrangement, DisplayFontStatistics = o.DisplayFontStatistics,
		DisplayAllFonts = o.DisplayAllFonts, WritingDirection = o.WritingDirection, MaxDistanceBetweenLines = o.MaxDistanceBetweenLines,
		DetectColumns = o.DetectColumns, CreateBookmarkForFirstPage = o.CreateBookmarkForFirstPage,
		YOffset = o.YOffset, PageTopForLevel = o.PageTopForLevel, ExportTextCoordinates = o.ExportTextCoordinates
	};

	AutoBookmarkOptions Snapshot() {
		var options = Copy(Options);
		foreach (var rule in Rules) options.LevelAdjustment.Add(Clone(rule));
		foreach (var p in Patterns) {
			if (!String.IsNullOrEmpty(p.Text)) options.IgnorePatterns.Add(Clone(p));
		}
		return options;
	}

	internal void Run(string[] files, string target) {
		if (runner.IsBusy || AppContext.MainForm.IsTaskBusy) return;
		if (!File.Exists(files.FirstOrDefault())) throw new ArgumentException(Messages.SourceFileNotFound);
		if (String.IsNullOrWhiteSpace(target)) throw new ArgumentException(Messages.InfoDocNotSpecified);
		if (files.Any(f => !f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
			throw new ArgumentException("源文件必须为 PDF。");
		var options = Snapshot();
		var saved = Snapshot();
		var open = AppContext.MainForm.ShellBridge.OtherDocumentPaths(null);
		var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
		void Save() {
			AppContext.AutoBookmarker = saved;
			AppContext.SourceFiles = files;
			AppContext.BookmarkFile = target;
			if (files.Length == 1) {
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, files[0]);
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.InfoDocuments, target);
			}
		}
		runner.Run(() => AutoBookmarkBatch.Run(files, target, options, open, () => dispatcher.Invoke(Save)));
	}
}
