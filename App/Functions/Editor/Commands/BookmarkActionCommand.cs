using System;
using PDFPatcher.Common;
using PDFPatcher.Processor;

namespace PDFPatcher.Functions.Editor
{
	sealed class BookmarkActionCommand : IEditorCommand
	{
		readonly string _viewType;

		public BookmarkActionCommand(string viewType) {
			_viewType = viewType;
		}

		public void Process(Controller controller, params string[] parameters) {
			var b = controller.View.Bookmark;
			if (b.Focused == null) {
				return;
			}
			switch (_viewType) {
				case Constants.DestinationAttributes.ViewType.XYZ:
					var z = controller.View.ChooseZoom();
					if (z == Constants.Coordinates.Unchanged) goto case Constants.Coordinates.Unchanged;
					if (z != null && z.TryParse(out float r)) controller.ProcessBookmarks(new ChangeZoomRateProcessor(r));
					break;
				case Constants.Coordinates.Unchanged:
					controller.ProcessBookmarks(new ChangeZoomRateProcessor(null));
					break;
				case "_ChangeCoordinates":
					if (controller.View.ChooseCoordinates() is { } c)
						controller.ProcessBookmarks(new ChangeCoordinateProcessor(c.Name, c.Value, c.Absolute, c.Proportional));
					break;
				case Commands.EditorBookmarkSetCurrentCoordinates:
					var pp = controller.View.Viewer.GetCurrentScrollPosition();
					if (pp.Page == 0) {
						return;
					}
					controller.ProcessBookmarks(new ChangePageCoordinateProcessor(Constants.Coordinates.Top, pp.Page, pp.PageX, pp.PageY));
					break;
				case "_BookmarkAction":
					b.ShowBookmarkProperties(b.FirstSelected);
					break;
				default:
					controller.ProcessBookmarks(new ChangeZoomRateProcessor(_viewType));
					break;
			}
		}

	}
}
