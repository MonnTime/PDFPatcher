namespace PDFPatcher.Functions.Editor;

sealed class PagePropertiesCommand : IEditorCommand
{
	public void Process(Controller controller, params string[] parameters) {
		var v = controller.View.Viewer;
		var l = v.PinPoint;
		var p = v.TransposeVirtualImageToPagePosition(l.X, l.Y);
		if (p.Page > 0) controller.View.ShowPageProperties(p.Page, v.TransposeVirtualImageToClient(l.X, l.Y));
	}

}
