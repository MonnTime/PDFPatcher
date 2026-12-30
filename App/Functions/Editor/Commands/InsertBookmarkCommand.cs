namespace PDFPatcher.Functions.Editor;

sealed class InsertBookmarkCommand : IEditorCommand
{
	public void Process(Controller controller, params string[] parameters) {
		var v = controller.View.Viewer;
		var point = v.TransposeVirtualImageToClient(v.PinPoint.X, v.PinPoint.Y);
		var position = v.TransposeClientToPagePosition(point.X, point.Y);
		if (position.Page == 0) return;
		if (controller.View.InsertWithoutText) {
			v.PinPoint = v.PointToImage(point);
			controller.View.ShowInsertBookmark(point, new EditModel.Region(position, null, EditModel.TextSource.Empty));
		}
		else controller.View.ShowInsertBookmark(point, controller.CopyText(point, position));
	}
}
