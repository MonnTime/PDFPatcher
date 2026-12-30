using System.Xml;

namespace PDFPatcher.Functions.Editor;

sealed class PasteBookmarkItemCommand : IEditorCommand
{
	public void Process(Controller controller, params string[] parameters) {
		var focused = controller.View.Bookmark.Focused;
		controller.View.PasteBookmarks((XmlElement)focused ?? controller.Model.Document.BookmarkRoot, focused == null);
	}
}
