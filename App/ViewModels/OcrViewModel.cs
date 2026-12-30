using System;
using System.Linq;
using System.Windows.Threading;
using PDFPatcher.Processor;
using PDFPatcher.Services;
using PDFPatcher.Services.Ocr;

namespace PDFPatcher.ViewModels;

internal sealed class OcrViewModel(OperationRunner runner)
{
	public OcrOptions Options { get; } = Copy(AppContext.Ocr);
	internal OcrEngine Engine { get; set; } = OcrEngineCatalog.HasModi(AppContext.Ocr.OcrLangID) ? OcrEngine.Modi : OcrEngine.None;

	static OcrOptions Copy(OcrOptions o) => new() {
		PageRanges = o.PageRanges, OcrLangID = o.OcrLangID, PreserveColor = o.PreserveColor,
		OrientPage = o.OrientPage, StretchPage = o.StretchPage, WritingDirection = o.WritingDirection,
		DetectColumns = o.DetectColumns, DetectContentPunctuations = o.DetectContentPunctuations,
		CompressWhiteSpaces = o.CompressWhiteSpaces, RemoveWhiteSpacesBetweenChineseCharacters = o.RemoveWhiteSpacesBetweenChineseCharacters,
		OutputOriginalOcrResult = o.OutputOriginalOcrResult, PrintOcrResult = o.PrintOcrResult,
		QuantitativeFactor = o.QuantitativeFactor, SaveOcredImagePath = o.SaveOcredImagePath
	};

	internal void Run(string[] files, string result, string target, bool import, Func<OcrBatch.Job, bool> confirm) {
		var options = Copy(Options);
		var engine = Engine;
		var dispatcher = Dispatcher.CurrentDispatcher;
		var sources = files.ToArray();
		void Accepted() => dispatcher.Invoke(() => {
			AppContext.SourceFiles = sources;
			AppContext.BookmarkFile = result;
			AppContext.TargetFile = target;
			if (!import) AppContext.Ocr = Copy(options);
			if (sources.Length == 1) {
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, sources[0]);
				if (result.Length > 0) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.InfoDocuments, result);
			}
			if (import) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, target);
		});
		runner.Run(() => {
			if (import) Worker.ImportOcr(sources, result, target, true, Accepted, confirm);
			else Worker.Ocr(sources, result, options, true, engine, Accepted);
		}, message => !message.Contains(".ocr-"));
	}
}
