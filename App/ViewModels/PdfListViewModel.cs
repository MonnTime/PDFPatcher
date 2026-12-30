using System.Collections.ObjectModel;
using PDFPatcher.Model;

namespace PDFPatcher.ViewModels;

internal abstract class PdfListViewModel
{
	public ObservableCollection<SourceItem.Pdf> Files { get; } = new();
	public string Template { get; set; } = string.Empty;
	public bool AutoClear { get; set; } = true;
}
