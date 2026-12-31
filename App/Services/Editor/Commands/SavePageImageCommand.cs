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
			if (path == null) return;
			if (System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".bmp" or ".jpg" or ".jpeg" or ".tif" or ".tiff" or ".gif"))
				throw new System.IO.IOException("请选择支持的图片扩展名。");
			using var save = Services.DocumentSave.Confirm(controller.View, v.Document.FilePath, path, false);
			save?.SaveImage(v.GetPageImage(p.Page));
		}
	}
}
