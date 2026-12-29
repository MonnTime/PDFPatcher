using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Processor;
using PDFPatcher.Model;

namespace PDFPatcher.Functions.Editor
{
	sealed class SaveDocumentCommand : IEditorCommand
	{
		readonly bool _showDialog, _saveAsBookmark;
		public SaveDocumentCommand(bool showDialog, bool saveAsBookmark) {
			_saveAsBookmark = saveAsBookmark;
			_showDialog = showDialog;
		}
		public void Process(Controller controller, params string[] parameters) {
			if (_saveAsBookmark) {
				SaveBookmark(controller, _showDialog);
			}
			else {
				SavePdf(controller);
			}
		}

		static void SaveBookmark(Controller controller, bool showDialog) {
			var infoDoc = controller.Model.Document;
			var mupdf = controller.Model.PdfDocument;
			var t = new FilePath(controller.Model.DocumentPath);
			if (infoDoc == null || infoDoc.DocumentElement == null || t.IsEmpty) {
				return;
			}

			if (!t.HasExtension(Constants.FileExtensions.Xml)
				|| showDialog) {
				using (var d = new SaveFileDialog() {
					DefaultExt = Constants.FileExtensions.Xml,
					Title = "指定保存文件的路径",
					Filter = Constants.FileExtensions.XmlFilter + "|" + Constants.FileExtensions.TxtFilter
				}) {
					if (t.ExistsFile) {
						d.InitialDirectory = t.Directory;
						d.FileName = t.FileNameWithoutExtension;
					}
					if (d.ShowDialog() != DialogResult.OK) {
						return;
					}
					t = d.FileName;
				}
			}

			if (t.HasExtension(Constants.FileExtensions.Txt)) {
				using (var writer = new StreamWriter(t)) {
					const string indentString = "\t";
					writer.WriteLine("#版本=" + Constants.InfoDocVersion);
					if (mupdf != null) {
						writer.WriteLine("#" + Constants.Info.DocumentPath + "=" + mupdf.FilePath);
					}
					writer.WriteLine("#缩进标记=" + indentString);
					writer.WriteLine("#首页页码=1");
					writer.WriteLine();
					OutlineManager.WriteSimpleBookmark(writer, infoDoc.BookmarkRoot, 0, indentString);
				}
			}
			else {
				t = t.EnsureExtension(Constants.FileExtensions.Xml);
				var ws = DocInfoExporter.GetWriterSettings();
				try {
					SaveBookmarkDocument(infoDoc, mupdf, t, ws);
				}
				catch (EncoderFallbackException) when (ws.Encoding != Encoding.UTF8) {
					ws.Encoding = Encoding.UTF8;
					SaveBookmarkDocument(infoDoc, mupdf, t, ws);
				}
				controller.View.DocumentPath = t;

				RecentFileMenuHelper.AddRecentHistoryFile(t);
			}
			controller.Model.Undo.MarkClean();
		}

		static void SaveBookmarkDocument(Model.PdfInfoXmlDocument infoDoc, MuPDF.Document mupdf, FilePath t, XmlWriterSettings ws) {
			using (var writer = XmlWriter.Create(t, ws)) {
				if (mupdf != null) {
					infoDoc.PdfDocumentPath = t.GetRelativePath(mupdf.FilePath);
				}
				infoDoc.WriteContentTo(writer);
			}
		}

		static void SavePdf(Controller controller) {
			var m = controller.Model;
			var vv = controller.View.Viewer;
			if (controller.IsBusy || AppContext.MainForm.IsWorkerBusy) {
				return;
			}
			using var f = new SavePdfForm((IDocumentEditor)controller.View, m.GetPdfFilePath(), m.LastSavedPdfPath, m.Document);
			if (f.ShowDialog() != DialogResult.OK) {
				return;
			}
			var save = f.Save;
			var source = f.SourceFilePath;
			var bookmarks = f.Bookmarks;
			var shell = AppContext.MainForm.ShellBridge;
			AppContext.MainForm.ResetWorker();
			var worker = AppContext.MainForm.GetWorker();
			void Generate(object sender, System.ComponentModel.DoWorkEventArgs args) {
				var input = new SourceItem.Pdf(source);
				save.Generate(temp => {
					Tracker.TemporaryOutput = temp;
					try {
						if (!Worker.PatchDocument(input, temp, bookmarks, AppContext.Importer, AppContext.Editor, true)) {
							if (worker.CancellationPending) {
								throw new OperationCanceledException();
							}
							throw new IOException("生成 PDF 文件失败。");
						}
					}
					finally {
						Tracker.TemporaryOutput = null;
					}
				}, input.PageCount, () => worker.CancellationPending);
			}
			void Complete(object sender, System.ComponentModel.RunWorkerCompletedEventArgs args) {
				worker.DoWork -= Generate;
				worker.RunWorkerCompleted -= Complete;
				try {
					using (save) {
						if (args.Cancelled || args.Error is OperationCanceledException || AppContext.Abort) {
							shell?.ReportSave(Tracker.Category.Notice, "已取消保存，未替换目标文件。");
							return;
						}
						if (args.Error != null) {
							Dialogs.ShowError("保存 PDF 文件失败", args.Error);
							return;
						}
						if (save.InPlace && vv.Document != null) {
							vv.ReplaceFile(save.Commit);
						}
						else {
							save.Commit();
						}
						m.Document.PdfDocumentPath = source;
						m.LastSavedPdfPath = save.Target;
						m.Undo.MarkClean();
						shell?.ReportSave(Tracker.Category.Alert, $"已保存 PDF 文件：<<{save.Target}>>。");
						AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, source);
						AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, save.Target);
					}
				}
				catch (Exception ex) {
					shell?.ReportSave(Tracker.Category.Error, "保存 PDF 文件失败：" + ex.Message);
					Dialogs.ShowError("保存 PDF 文件失败", ex);
				}
				finally {
					controller.IsSaving = false;
				}
			}
			worker.DoWork += Generate;
			worker.RunWorkerCompleted += Complete;
			worker.RunWorkerAsync();
			controller.IsSaving = true;
		}

	}
}
