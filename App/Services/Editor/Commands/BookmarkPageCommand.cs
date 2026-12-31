using System;
using PDFPatcher.Processor;

namespace PDFPatcher.Functions.Editor
{
	sealed class BookmarkPageCommand : IEditorCommand
	{
		readonly int _number;
		readonly bool _takeFollowing;

		public BookmarkPageCommand(int number, bool takeFollowing = false) {
			_number = number;
			_takeFollowing = takeFollowing;
		}

		public void Process(Controller controller, params string[] parameters) {
			var n = _number;
			var following = _takeFollowing;
			if (_number == 0) {
				if (controller.View.ChoosePageShift(following) is not { } shift
					|| shift.Shift == 0 && !shift.Following) return;
				(n, following) = shift;
			}
			controller.ProcessBookmarks(new ChangePageNumberProcessor(n, false, true, following));
		}

	}
}
