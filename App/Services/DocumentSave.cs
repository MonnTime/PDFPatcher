using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Processor.Imaging;

namespace PDFPatcher.Services;

// 生成和提交分开：提交前在界面线程重新核对打开的文档和覆盖授权。
internal sealed class DocumentSave : IDisposable
{
	readonly IDocumentEditor _Owner;
	readonly string _Source;
	readonly PathIssueKind? _Confirmation;
	internal string Target { get; }
	internal string Temporary { get; private set; }
	internal bool InPlace => _Confirmation == PathIssueKind.ConfirmInPlace;

	DocumentSave(IDocumentEditor owner, string source, string target) {
		_Owner = owner;
		_Source = source;
		_Confirmation = Check(target);
		Target = Path.GetFullPath(target);
	}

	PathIssueKind? Check(string target) {
		var inputs = new List<BatchPath> { new(1, _Source) };
		var others = AppContext.Shell?.OtherDocumentPaths(_Owner)
			?? throw new InvalidOperationException("无法核对已打开的文档，已停止保存。");
		foreach (var path in others.Distinct(StringComparer.OrdinalIgnoreCase)) {
			inputs.Add(new BatchPath(inputs.Count + 1, path));
		}
		var issues = BatchPathPreflight.Check(BatchOperation.SaveInPlace, inputs, [new BatchPath(1, target)]);
		var error = issues.FirstOrDefault(i => i.Blocking);
		if (error != null) {
			throw new IOException(error.Message);
		}
		return issues.FirstOrDefault()?.Kind;
	}

	internal static DocumentSave Confirm(IDocumentEditor owner, string source, string target, bool allowInPlace) {
		var save = new DocumentSave(owner, source, target);
		if (save.InPlace && !allowInPlace) {
			throw new IOException("输出路径与原文件相同。如需原位保存，请勾选“覆盖原始 PDF 文件”。");
		}
		if (save._Confirmation.HasValue && !Dialogs.ConfirmYesNo(
			(save.InPlace ? "是否覆盖原始 PDF 文件？" : "目标文件已存在，是否覆盖？") + Environment.NewLine + save.Target)) {
			return null;
		}
		save.Recheck();
		return save;
	}

	internal static DocumentSave ConfirmBookmarks(IDocumentEditor owner, string target) {
		var save = new DocumentSave(owner, owner.DocumentPath, target);
		if (save._Confirmation.HasValue && !Dialogs.ConfirmYesNo(
			(save.InPlace ? "是否覆盖原始书签文件？" : "目标文件已存在，是否覆盖？") + Environment.NewLine + save.Target))
			return null;
		save.Recheck();
		return save;
	}

	internal void SaveBookmarks(Action<string> write) {
		SaveVerified(write, path => PatchDocumentBatch.CheckInfo(path, false));
	}

	internal void SaveImage(System.Drawing.Bitmap image) {
		SaveVerified(path => image.SaveAs(path), path => {
			using var check = System.Drawing.Image.FromFile(path);
			if (check.Size != image.Size) throw new IOException("保存的页面图像尺寸不一致。");
		});
	}

	internal void SaveVerified(Action<string> write, Action<string> verify) {
		var path = Path.Combine(Path.GetDirectoryName(Target), ".pdfpatcher-" + Guid.NewGuid().ToString("N") + Path.GetExtension(Target));
		using (File.Open(path, FileMode.CreateNew, FileAccess.Write)) { }
		Temporary = path;
		write(path);
		verify(path);
		Commit();
	}

	internal void Generate(Action<string> write, int pages, Func<bool> cancelled) {
		if (cancelled()) {
			throw new OperationCanceledException();
		}
		var folder = Path.GetDirectoryName(Target);
		Directory.CreateDirectory(folder);
		var file = Path.Combine(folder, ".pdfpatcher-" + Guid.NewGuid().ToString("N") + ".pdf");
		using (new FileStream(file, FileMode.CreateNew, FileAccess.Write)) { }
		Temporary = file;
		write(file);
		using var pdf = new PdfReader(file);
		if (pdf.IsRebuilt() || pages < 1 || pdf.NumberOfPages != pages) {
			throw new IOException("保存结果结构或页数异常：" + Target);
		}
		for (int i = 1; i <= pages; i++) {
			if (cancelled()) {
				throw new OperationCanceledException();
			}
			pdf.GetPageContent(i);
		}
	}

	void Recheck() {
		if (Check(Target) != _Confirmation) {
			throw new IOException("目标文件状态已变化，请重新确认保存路径。");
		}
	}

	internal void Commit() {
		Recheck();
		if (_Confirmation.HasValue) {
			File.Replace(Temporary, Target, null);
		}
		else {
			File.Move(Temporary, Target);
		}
		Temporary = null;
	}

	// 探查器释放源句柄后若无法替换，保留已校验副本作为当前编辑内容。
	internal string TakeTemporary() {
		var path = Temporary;
		Temporary = null;
		return path;
	}

	public void Dispose() {
		if (Temporary != null) {
			File.Delete(Temporary);
		}
	}
}
