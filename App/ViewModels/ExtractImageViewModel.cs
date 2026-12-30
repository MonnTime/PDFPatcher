using PDFPatcher.Services;

namespace PDFPatcher.ViewModels;

internal sealed class ExtractImageViewModel(OperationRunner runner)
{
	public ImageExtracterOptions Options { get; } = AppContext.ImageExtracter.CopyForWorker();
	public bool AutoOutput {
		get => Options.AutoOutputFolder;
		set => AppContext.ImageExtracter.AutoOutputFolder = Options.AutoOutputFolder = value;
	}

	internal void Extract(string[] files) {
		AppContext.SourceFiles = files;
		AppContext.ImageExtracter = Options.CopyForWorker();
		if (files.Length == 1) {
			AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, files[0]);
			AppContext.RecentItems.AddHistoryItem(AppContext.Recent.Folders, Options.OutputPath);
		}
		var batch = new ExtractImageBatch(Options.CopyForWorker());
		runner.Run(() => batch.Run(files), batch.ShowMessage);
	}
}
