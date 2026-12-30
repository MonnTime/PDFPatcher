using MuPDF;
using PDFPatcher.Common;

namespace PDFPatcher.Functions.Editor;

/// <summary>
/// 更改书签编辑栏的字体（第1个参数）和尺寸（第2个参数）
/// </summary>
sealed class ApplyBookmarkOptionCommand : IEditorCommand
{
	public void Process(Controller context, params string[] parameters) {
		var option = AppContext.Reader;
		context.View.ApplyBookmarkFont(option.BookmarkFont, option.BookmarkFontSize);

		// DocumentLoaded 在阅读器赋值期间触发，此时模型可能仍指向上一份文档。
		var doc = context.View.Viewer.Document;
		if (doc is not null) {
			context.View.BookmarksVisible = option.BookmarkState switch {
				BookmarkState.Auto => doc.Trailer.Locate(PdfNames.Root, PdfNames.Outlines).IsDictionary,
				BookmarkState.Hide => false,
				_ => true
			};
		}
	}
}
