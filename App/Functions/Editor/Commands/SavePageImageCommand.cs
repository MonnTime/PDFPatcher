using System;
using PDFPatcher.Common;
using PDFPatcher.Processor.Imaging;

namespace PDFPatcher.Functions.Editor
{
	sealed class SavePageImageCommand : IEditorCommand
	{
		public void Process(Controller controller, params string[] parameters) {
			var v = controller.View.Viewer;
			var l = v.PinPoint;
			var p = v.TransposeVirtualImageToPagePosition(l.X, l.Y);
			if (p.Page == 0) return;
			var path = controller.View.ChoosePageImage(((FilePath)controller.Model.DocumentPath).FileNameWithoutExtension + "." + p.Page);
			if (path != null) v.GetPageImage(p.Page).SaveAs(path);
		}
	}
}
