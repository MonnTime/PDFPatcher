namespace PDFPatcher.Functions.Editor;

sealed class BookmarkSearchReplaceCommand : IEditorCommand
{
	public void Process(Controller controller, params string[] parameters) => controller.View.ShowSearch();
}
