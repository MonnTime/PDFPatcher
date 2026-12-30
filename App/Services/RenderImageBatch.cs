using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using iTextSharp.text.pdf;
using ImageRendererOptions = MuPDF.ImageRendererOptions;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;

namespace PDFPatcher.Services;

internal sealed class RenderImageBatch
{
	readonly ImageRendererOptions _Options;
	readonly bool _Merge;
	readonly string _StageName = ".pdfpatcher-" + Guid.NewGuid().ToString("N");
	int _Completed, _Skipped;

	internal RenderImageBatch(ImageRendererOptions options, bool merge) {
		_Options = options;
		_Merge = merge;
	}

	internal bool ShowMessage(string message) => !message.Contains(_StageName);

	internal void Run(string[] files, Action<string> accepted) {
		try {
			var inputs = files.Select((file, i) => new BatchPath(i + 1, file)).ToArray();
			Check(inputs, Array.Empty<BatchPath>());
			var target = _Options.ExtractImagePath;
			var pdf = String.Equals(Path.GetExtension(target.TrimEnd('\\', '/')), ".pdf", StringComparison.OrdinalIgnoreCase);
			if (!_Merge && pdf) {
				throw new IOException("逐页转换请选择输出文件夹，不能指定 PDF 文件。");
			}
			if (_Merge && !pdf) {
				target = Path.Combine(target, Path.GetFileNameWithoutExtension(files[0]) + ".pdf");
			}
			var outputs = new List<BatchPath>();
			if (_Merge) {
				outputs.Add(new BatchPath(1, target));
			}
			int total = 0;
			foreach (var input in inputs) {
				CheckCancellation();
				using var source = MuPdfHelper.OpenMuDocument(input.FileName);
				var ranges = PageRangeCollection.Parse(_Options.ExtractPageRange, 1, source.PageCount, true);
				if (ranges.TotalPages <= 0) {
					throw new IOException("没有可转换的页面：" + input.FileName);
				}
				total = checked(total + ranges.TotalPages);
				if (_Merge) {
					continue;
				}
				var folder = files.Length == 1 ? target : Path.Combine(target, Path.GetFileNameWithoutExtension(input.FileName));
				foreach (var range in ranges) {
					foreach (var page in range) {
						var name = page.ToString(_Options.FileMask) + _Options.FileFormatExtension;
						if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) {
							throw new IOException("图片文件名格式不能包含路径或非法字符：" + name);
						}
						outputs.Add(new BatchPath(input.Row, Path.Combine(folder, name)));
					}
				}
			}
			Check(inputs, outputs);
			CheckCancellation();
			target = Path.GetFullPath(target);
			accepted(target);
			Tracker.SetTotalProgressGoal(_Merge ? 1 : outputs.Count);
			if (_Merge) {
				Merge(files, target, total);
			}
			else {
				foreach (var group in outputs.GroupBy(o => o.Row)) {
					CheckCancellation();
					Render(files[group.Key - 1], group.Select(o => Path.GetFullPath(o.FileName)).ToArray());
				}
			}
		}
		catch (OperationCanceledException) {
			Tracker.ReportCancellation();
		}
		catch (Exception ex) {
			Tracker.TraceMessage(ex);
			Dialogs.ShowError("转换图片失败：" + ex.Message);
		}
		finally {
			Tracker.TraceMessage($"转换完成 {_Completed} 份，跳过 {_Skipped} 份。");
		}
	}

	static void Check(BatchPath[] inputs, IEnumerable<BatchPath> outputs) {
		var issue = BatchPathPreflight.Check(BatchOperation.Write, inputs, outputs).FirstOrDefault(i => i.Blocking);
		if (issue != null) {
			throw new IOException(issue.Message);
		}
	}

	static void CheckCancellation() {
		if (AppContext.Abort) {
			throw new OperationCanceledException();
		}
	}

	void Merge(string[] files, string target, int pages) {
		var exists = File.Exists(target);
		if (exists && !FileHelper.CheckOverwrite(target)) {
			_Skipped++;
			Tracker.ReportItem(ShellEventKind.Skipped);
			return;
		}
		var folder = Path.GetDirectoryName(target);
		Directory.CreateDirectory(folder);
		var temp = Path.Combine(folder, _StageName + ".pdf");
		_Options.ExtractImagePath = temp;
		var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write);
		try {
			using (stream) {
				var doc = new iTextSharp.text.Document();
				using var writer = PdfWriter.GetInstance(doc, stream);
				writer.CloseStream = false;
				doc.Open();
				doc.AddCreator(Application.ProductName + " " + Application.ProductVersion);
				doc.SetMargins(0, 0, 0, 0);
				foreach (var file in files) {
					CheckCancellation();
					Worker.RenderPagesToPdf(file, _Options, doc);
					CheckCancellation();
				}
				doc.Close();
			}
			// Worker 自行捕获渲染异常，不能仅凭正常返回判定成功。
			using (var result = new PdfReader(temp)) {
				if (result.IsRebuilt() || result.NumberOfPages != pages) {
					throw new IOException("图片 PDF 结构或页数不符：" + target);
				}
				for (int i = 1; i <= pages; i++) {
					CheckCancellation();
					var objects = result.GetPageResources(i)?.GetAsDict(PdfName.XOBJECT);
					if (objects == null || !objects.Keys.Any(k => PdfName.IMAGE.Equals(objects.GetAsStream(k)?.GetAsName(PdfName.SUBTYPE)))) {
						throw new IOException($"图片 PDF 第 {i} 页缺少图片。");
					}
				}
			}
			Commit(temp, target, exists);
		}
		finally {
			File.Delete(temp);
		}
	}

	void Render(string source, string[] targets) {
		var stage = Path.Combine(Path.GetDirectoryName(targets[0]), _StageName);
		if (Directory.Exists(stage)) {
			throw new IOException("临时目录已存在，停止转换。");
		}
		Directory.CreateDirectory(stage);
		try {
			_Options.ExtractImagePath = stage;
			Worker.RenderPages(source, _Options);
			CheckCancellation();
			if (Directory.GetFiles(stage).Length != targets.Length) {
				throw new IOException("生成图片数量不符：" + source);
			}
			Tracker.TraceMessage("正在校验并提交图片。");
			Tracker.SetProgressGoal(targets.Length);
			foreach (var target in targets) {
				CheckCancellation();
				var temp = Path.Combine(stage, Path.GetFileName(target));
				using (var stream = File.OpenRead(temp))
				using (var image = System.Drawing.Image.FromStream(stream, false, true)) {
					if (image.Width <= 0 || image.Height <= 0) {
						throw new IOException("图片尺寸无效：" + target);
					}
				}
				var exists = File.Exists(target);
				if (exists && !FileHelper.CheckOverwrite(target)) {
					_Skipped++;
					Tracker.ReportItem(ShellEventKind.Skipped);
				}
				else {
					Commit(temp, target, exists);
				}
				Tracker.ReportItem(ShellEventKind.ProgressDelta);
			}
		}
		finally {
			Directory.Delete(stage, true);
		}
	}

	void Commit(string temp, string target, bool exists) {
		CheckCancellation();
		if (exists) {
			File.Replace(temp, target, null);
		}
		else {
			File.Move(temp, target);
		}
		_Completed++;
		Tracker.ReportItem(ShellEventKind.Succeeded);
		Tracker.TraceMessage(Tracker.Category.OutputFile, target);
		Tracker.TraceMessage(Tracker.Category.Alert, $"成功转换到 <<{target}>>。");
	}
}
