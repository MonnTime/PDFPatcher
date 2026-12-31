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
					if (controller.View.Viewer is IBookmarkCoordinates coordinates)
						controller.ProcessBookmarks(new CurrentDestination(pp.Page, coordinates.ToPdf(pp.Page, pp.PageX, pp.PageY)));
					else controller.ProcessBookmarks(new ChangePageCoordinateProcessor(Constants.Coordinates.Top, pp.Page, pp.PageX, pp.PageY));
					break;
				case "_BookmarkAction":
					b.ShowBookmarkProperties(b.FirstSelected);
					break;
				default:
					controller.ProcessBookmarks(new ChangeZoomRateProcessor(_viewType));
					break;
			}
		}

		sealed class CurrentDestination(int page, System.Drawing.PointF point) : IPdfInfoXmlProcessor
		{
			public string Name => "设置当前位置";
			public IUndoAction Process(System.Xml.XmlElement item) {
				var changes = new UndoActionGroup();
				changes.SetAttribute(item, Constants.DestinationAttributes.Action, Constants.ActionType.Goto);
				changes.SetAttribute(item, Constants.DestinationAttributes.Page, page.ToText());
				changes.SetAttribute(item, Constants.DestinationAttributes.View, Constants.DestinationAttributes.ViewType.XYZ);
				changes.SetAttribute(item, Constants.Coordinates.Left, point.X.ToText());
				changes.SetAttribute(item, Constants.Coordinates.Top, point.Y.ToText());
				return changes;
			}
		}

	}
}
