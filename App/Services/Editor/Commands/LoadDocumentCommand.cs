using System;
using PDFPatcher.Common;

namespace PDFPatcher.Functions.Editor
{
	sealed class LoadDocumentCommand : IEditorCommand
	{
		readonly bool _showDialog, _importBookmark;
		public LoadDocumentCommand(bool showDialog, bool importBookmark) {
			_showDialog = showDialog;
			_importBookmark = importBookmark;
		}

		public void Process(Controller controller, params string[] parameters) {
			var routeToShell = !_importBookmark && controller.View.HasShell;
			if (!routeToShell && controller.Model.Undo.IsDirty
				&& !Dialogs.ConfirmYesNo(Messages.ConfirmAbandonDocument)) {
				return;
			}
			var path = _showDialog ? controller.View.ChooseDocument(_importBookmark) : parameters[0];
			if (path == null) return;
			try {
				if (routeToShell) {
					controller.View.OpenInShell(path);
				}
				else {
					controller.LoadDocument(path, _importBookmark);
				}
			}
			catch (Exception ex) {
				Dialogs.ShowError("加载信息文件时出现错误", ex);
			}
		}
	}
}
