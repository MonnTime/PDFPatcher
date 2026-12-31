using System.IO;

namespace PDFPatcher.Services;

internal static class RecentDocuments
{
	internal static void Add(string path) {
		switch (Path.GetExtension(path).ToLowerInvariant()) {
			case Constants.FileExtensions.Pdf:
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, path);
				break;
			case Constants.FileExtensions.Xml:
				AppContext.RecentItems.AddHistoryItem(AppContext.Recent.InfoDocuments, path);
				break;
		}
	}
}
