using System;
using System.Windows.Forms;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;

namespace PDFPatcher.Functions
{
	public sealed partial class EditorControl
	{
		InsertPageLabelForm _labelForm;
		void IEditView.ShowPageLabel(int page) {
			_labelForm?.Dispose();
			var labels = _controller.Model.PageLabels;
			var f = new InsertPageLabelForm {
				Location = Cursor.Position.Transpose(-16, -16),
				PageNumber = page,
				Model = _controller.Model,
				Viewer = _ViewerBox
			};
			_labelForm = f;
			f.FormClosing += InsertPageLabelFormClosed;
			f.Show(this);
			var pl = labels.Find(page);
			if (!pl.IsEmpty) {
				f.SetValues(pl);
			}
		}

		static void InsertPageLabelFormClosed(object sender, EventArgs e) {
			var form = sender as InsertPageLabelForm;
			form.FormClosing -= InsertPageLabelFormClosed;
			if (form.DialogResult is not (DialogResult.OK or DialogResult.Abort)) {
				return;
			}
			EditorPageLabels.Change(form.Model, form.Viewer, form.PageLabel, form.DialogResult == DialogResult.Abort);
		}
	}
}
