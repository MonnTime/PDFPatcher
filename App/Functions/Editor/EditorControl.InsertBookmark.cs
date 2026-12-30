using System;
using System.ComponentModel;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using PDFPatcher.Common;
using PDFPatcher.Functions.Editor;
using PDFPatcher.Model;

namespace PDFPatcher.Functions;

public sealed partial class EditorControl
{
	static readonly Regex __RemoveOcrWhiteSpace = new(@"\s{2,}", RegexOptions.Compiled);
	static readonly Regex __FirstChildPatterns = new(@"^ *[（\(\<【〖]?(?:第一[篇章节部節]|一[、\.，\)） 】〗]|1[\)）、])", RegexOptions.Compiled);
	InsertBookmarkForm _insertForm;
	bool IEditView.InsertWithoutText => ModifierKeys == Keys.Control;

	void IEditView.ShowInsertBookmark(Point mousePoint, EditModel.Region region) {
		var p = region.Position;
		if (p.Page == 0) {
			return;
		}
		var f = GetInsertDialog();
		var v = _ViewerBox;
		Point fp;
		var sr = v.SelectionRegion;
		if (sr != RectangleF.Empty) {
			fp = v.TransposeVirtualImageToClient(sr.Left, sr.Top);
			if (v.HorizontalFlow && v.IsReversalLayout) {
				fp.X += sr.Width.ToInt32() + 20;
			}
			fp.Y -= f.Height + 20;
		}
		else {
			fp = new Point(mousePoint.X + 20, mousePoint.Y - f.Height);
		}
		var l = v.PointToScreen(fp);
		if (l.Y < 0) {
			l.Y = l.Y + (int)sr.Height + f.Height + 40;
			if (l.Y + f.Height > Screen.PrimaryScreen.WorkingArea.Height) {
				l.Y = Screen.PrimaryScreen.WorkingArea.Height - f.Height;
			}
		}
		if (l.X < v.PointToScreen(Point.Empty).X) {
			l.X = v.PointToScreen(Point.Empty).X;
		}
		f.Location = l;
		f.TargetPosition = p.PageY;
		if (!String.IsNullOrEmpty(region.Text)) {
			f.Title = __RemoveOcrWhiteSpace.Replace(region.Text, " ").Trim();
			if (__FirstChildPatterns.IsMatch(f.Title)) {
				f.SetInsertMode(InsertBookmarkPositionType.AsChild);
			}
		}
		f.Comment = region.LiteralTextSource;
		if (!f.Visible) f.Show(this);
		f.TargetPageNumber = p.Page;
	}

	InsertBookmarkForm GetInsertDialog() {
		if (_insertForm?.IsDisposed == false) return _insertForm;
		_insertForm = new InsertBookmarkForm();
		_insertForm.OkClicked += (object sender, CancelEventArgs e) => {
			var f = (InsertBookmarkForm)sender;
			var t = f.Title;
			if (string.IsNullOrEmpty(t) && f.InsertMode != 0) {
				f.Comment = "书签标题不能为空。";
				f.FocusTitleBox();
				e.Cancel = true;
				return;
			}
			_controller.Model.LockDownViewer = true;
			try {
				_controller.InsertBookmark(t, f.TargetPageNumber, f.TargetPosition, f.InsertMode);
			}
			finally {
				_controller.Model.LockDownViewer = false;
			}
		};
		_insertForm.VisibleChanged += (s, args) => {
			if (!_ViewerBox.IsDisposed) _ViewerBox.ShowPinPoint = _insertForm.Visible;
		};
		return _insertForm;
	}

}
