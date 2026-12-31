using System;
using System.IO;
using System.Text;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Processor;
using PDFPatcher.Model;
using PDFPatcher.Services;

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
				try {
					SaveBookmark(controller, _showDialog);
				}
				catch (Exception ex) {
					Dialogs.ShowError("保存书签失败", ex);
				}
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
				var path = controller.View.ChooseBookmarkFile(t);
				if (path == null) return;
				t = path;
			}

			bool text = t.HasExtension(Constants.FileExtensions.Txt);
			if (!text) t = t.EnsureExtension(Constants.FileExtensions.Xml);
			using var save = DocumentSave.ConfirmBookmarks(controller.View, t);
			if (save == null) return;
			if (text) {
				save.SaveBookmarks(path => {
					using var writer = new StreamWriter(path);
					const string indentString = "\t";
					writer.WriteLine("#版本=" + Constants.InfoDocVersion);
					if (mupdf != null) {
						writer.WriteLine("#" + Constants.Info.DocumentPath + "=" + mupdf.FilePath);
					}
					writer.WriteLine("#缩进标记=" + indentString);
					writer.WriteLine("#首页页码=1");
					writer.WriteLine();
					OutlineManager.WriteSimpleBookmark(writer, infoDoc.BookmarkRoot, 0, indentString);
				});
				// 简易文本只能导出标题、层级和页码，不能作为完整文档的保存点。
				return;
			}
			else {
				var snapshot = new PdfInfoXmlDocument();
				using (var reader = infoDoc.CreateNavigator().ReadSubtree()) snapshot.Load(reader);
				if (mupdf != null) snapshot.PdfDocumentPath = t.GetRelativePath(mupdf.FilePath);
				var ws = DocInfoExporter.GetWriterSettings();
				save.SaveBookmarks(path => {
					void Write() {
						using var writer = XmlWriter.Create(path, ws);
						snapshot.WriteContentTo(writer);
					}
					try { Write(); }
					catch (EncoderFallbackException) when (ws.Encoding != Encoding.UTF8) {
						ws.Encoding = Encoding.UTF8;
						Write();
					}
				});
				if (mupdf != null) infoDoc.PdfDocumentPath = snapshot.PdfDocumentPath;
				controller.View.DocumentPath = t;

				RecentFileMenuHelper.AddRecentHistoryFile(t);
			}
			controller.Model.Undo.MarkClean();
		}

		static void SavePdf(Controller controller) {
			var m = controller.Model;
			var vv = controller.View.Viewer;
			var save = controller.View.ChoosePdfSave(out var source, out var bookmarks);
			if (save == null) return;
			bool clear = EditorPageLabels.Cleared(bookmarks);
			var worker = controller.View.PrepareSaveWorker();
			void Generate(object sender, System.ComponentModel.DoWorkEventArgs args) {
				var input = new SourceItem.Pdf(source);
				save.Generate(temp => {
					Tracker.TemporaryOutput = temp;
					try {
						if (!Worker.PatchDocument(input, temp, bookmarks, AppContext.Importer, AppContext.Editor, true, clear)) {
							if (worker.CancellationPending) {
								throw new OperationCanceledException();
							}
							throw new IOException("生成 PDF 文件失败。");
						}
						EditorPageLabels.Verify(temp, bookmarks, clear);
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
							controller.View.ReportSave(Tracker.Category.Notice, "已取消保存，未替换目标文件。");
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
						if (save.InPlace && (clear || bookmarks.PageLabels.Count > 0)) m.PageLabelRevision++;
						if (save.InPlace && bookmarks.DocumentElement[Constants.Info.ThisName]?.HasAttributes == true) m.DocumentInfoRevision++;
						m.Document.PdfDocumentPath = source;
						m.LastSavedPdfPath = save.Target;
						m.Undo.MarkClean();
						controller.View.ReportSave(Tracker.Category.Alert, $"已保存 PDF 文件：<<{save.Target}>>。");
						AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, source);
						AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, save.Target);
					}
				}
				catch (Exception ex) {
					controller.View.ReportSave(Tracker.Category.Error, "保存 PDF 文件失败：" + ex.Message);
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
