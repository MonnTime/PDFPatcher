namespace PDFPatcher.Functions.Editor;

sealed class InsertPageLabelCommand : IEditorCommand
{
	public void Process(Controller controller, params string[] parameters) {
		var reader = controller.View.Viewer;
		var position = reader.TransposeVirtualImageToPagePosition(reader.PinPoint.X, reader.PinPoint.Y);
		if (position.Page > 0) controller.View.ShowPageLabel(position.Page);
	}
}
