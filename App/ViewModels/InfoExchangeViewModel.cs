using System;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.ViewModels;

internal sealed class InfoExchangeViewModel(OperationRunner runner) : PdfListViewModel
{
	internal void Run(SourceItem.Pdf[] rows, string info, bool export) {
		if (runner.IsBusy || AppContext.MainForm.IsTaskBusy) return;
		if ((export || rows.Length == 1) && String.IsNullOrWhiteSpace(info)) throw new ArgumentException(Messages.InfoDocNotSpecified);
		var files = rows.Select(p => new SourceItem.Pdf(p.FilePath, p.PageRanges, p.PageCount, PatcherViewModel.Copy(p.DocInfo))).ToArray();
		var paths = files.Select(p => p.FilePath.ToString()).ToArray();
		var open = AppContext.MainForm.ShellBridge.OtherDocumentPaths(null);
		var target = Template.Trim();
		var dispatcher = Dispatcher.CurrentDispatcher;
		void Accepted() => dispatcher.Invoke(() => {
			AppContext.SourceFiles = paths;
			foreach (var file in paths) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, file);
			if (export || files.Length == 1) {
				AppContext.BookmarkFile = info;
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.InfoDocuments, info);
			}
			if (!export) {
				AppContext.TargetFile = target;
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, target);
			}
		});
		if (export) {
			var batch = new InfoExportBatch(InfoSettings.Copy(AppContext.Exporter), open);
			runner.Run(() => batch.Run(paths, info, Accepted), batch.ShowMessage);
		}
		else {
			if (target.Length == 0) throw new ArgumentException(Messages.TargetFileNotSpecified);
			var batch = new PatchDocumentBatch(PatcherViewModel.Copy(AppContext.Patcher), InfoSettings.Copy(AppContext.Importer));
			var input = files.Length == 1 ? Path.Combine(files[0].FolderName, info) : String.Empty;
			runner.Run(() => batch.Run(files, target, true, open, Accepted, input), batch.ShowMessage);
		}
	}
}

internal sealed class InfoSettings
{
	public ExporterOptions Export { get; }
	public ImporterOptions Import { get; }

	internal InfoSettings(bool reset) {
		Export = reset ? new ExporterOptions() : Copy(AppContext.Exporter);
		Import = reset ? new ImporterOptions() : Copy(AppContext.Importer);
	}

	internal static ImporterOptions Copy(ImporterOptions i) => new() {
		ImportDocProperties = i.ImportDocProperties, ImportBookmarks = i.ImportBookmarks,
		ImportPageLinks = i.ImportPageLinks, KeepPageLinks = i.KeepPageLinks,
		ImportViewerPreferences = i.ImportViewerPreferences, ImportPageSettings = i.ImportPageSettings
	};

	internal static ExporterOptions Copy(ExporterOptions e) {
		var copy = new ExporterOptions {
			Encoding = e.Encoding, UnitConverter = new UnitConverter { Unit = e.UnitConverter.Unit, Precision = e.UnitConverter.Precision },
			ExportDocProperties = e.ExportDocProperties, ExportBookmarks = e.ExportBookmarks, ExtractPageLinks = e.ExtractPageLinks,
			ExportViewerPreferences = e.ExportViewerPreferences, ExtractPageSettings = e.ExtractPageSettings,
			ConsolidateNamedDestinations = e.ConsolidateNamedDestinations, ExportCatalog = e.ExportCatalog,
			ExtractPageContent = e.ExtractPageContent, ExtractPageRange = e.ExtractPageRange,
			ExtractPageDictionary = e.ExtractPageDictionary, ExportBinaryStream = e.ExportBinaryStream,
			ExportContentOperators = e.ExportContentOperators, ExportDecodedText = e.ExportDecodedText, ExtractImages = e.ExtractImages
		};
		// Images 是只读子对象，保留用户已有的提取参数，Worker 写入的临时目录只留在工作副本中。
		foreach (var property in typeof(ImageExtracterOptions).GetProperties())
			if (property.CanWrite) property.SetValue(copy.Images, property.GetValue(e.Images));
		return copy;
	}
}
