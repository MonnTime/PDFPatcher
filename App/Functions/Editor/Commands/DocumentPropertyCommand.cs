namespace PDFPatcher.Functions.Editor
{
	sealed class DocumentPropertyCommand : IEditorCommand
	{
		public void Process(Controller controller, params string[] parameters) {
			controller.View.ShowDocumentProperties();
		}

	}
}
