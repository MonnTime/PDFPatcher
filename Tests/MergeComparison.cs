using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using iTextSharp.text;
using iTextSharp.text.pdf;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Model;

// 只在 RunPageTests 创建的独立基线副本中运行。直接调用旧 Worker 会截断目标。
class MergeComparison {
	[DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
	delegate bool Callback(IntPtr window, IntPtr data);
	[DllImport("user32.dll")] static extern bool EnumThreadWindows(int id, Callback callback, IntPtr data);
	[DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr window, int id);
	[DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int msg, IntPtr w, IntPtr l);

	[STAThread]
	static void Main() {
		var input = Path.GetFullPath("chapters.pdf");
		using (var doc = new Document()) {
			var writer = PdfWriter.GetInstance(doc, File.Open(input, FileMode.CreateNew));
			doc.Open();
			for (int i = 1; i <= 4; i++) {
				doc.NewPage();
				doc.Add(new Paragraph("Chapter " + i));
				new PdfOutline(writer.RootOutline, new PdfDestination(PdfDestination.FIT), "Chapter" + i);
			}
		}
		var assembly = typeof(MergerOptions).Assembly;
		var context = assembly.GetType("PDFPatcher.AppContext");
		var importer = (ImporterOptions)context.GetProperty("Importer").GetValue(null, null);
		var merger = (MergerOptions)context.GetProperty("Merger").GetValue(null, null);
		var flags = BindingFlags.NonPublic | BindingFlags.Static;
		var merge = assembly.GetType("PDFPatcher.Processor.Worker").GetMethod("MergeDocuments", flags);
		var item = (SourceItem)typeof(SourceItem).GetMethod("Create", flags, null, new[]{typeof(string)}, null)
			.Invoke(null, new object[]{input});
		item.GetType().GetProperty("PageRanges").SetValue(item, "2-4", null);
		var labels = (List<PageLabel>)typeof(DocumentOptions).GetProperty("PageLabels", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(merger, null);
		labels.Add(new PageLabel { PageNumber = 1, StartPage = 7, Prefix = "Part-" });
		var output = Path.GetFullPath("baseline/range.pdf");
		var sources = new List<SourceItem>{item};
		merge.Invoke(null, new object[]{sources, new FilePath(output), null});
		using (var pdf = new PdfReader(output)) {
			if (pdf.NumberOfPages != 3 || PdfPageLabels.GetPageLabels(pdf)[2] != "Part-9")
				throw new Exception("Legacy range or labels");
			Console.WriteLine("PASS legacy range 2-4, labels Part-7 to Part-9");
		}
		foreach (int left in new[]{12,16}) {
			var photo = Path.GetFullPath("baseline/photo"+left+".jpeg");
			using(var bmp=new System.Drawing.Bitmap(128,128))bmp.Save(photo,System.Drawing.Imaging.ImageFormat.Jpeg);
			var image=(SourceItem)typeof(SourceItem).GetMethod("Create",flags,null,new[]{typeof(string)},null).Invoke(null,new object[]{photo});
			var crop=image.GetType().GetProperty("Cropping").GetValue(image,null);
			crop.GetType().GetProperty("Left").SetValue(crop,left,null);
			var target=Path.ChangeExtension(photo,".pdf");
			merge.Invoke(null,new object[]{new List<SourceItem>{image},new FilePath(target),null});
			using(var pdf=new PdfReader(target)) {
				var images=pdf.GetPageResources(1).GetAsDict(PdfName.XOBJECT);
				int width=images.GetAsStream(images.Keys.First()).GetAsNumber(PdfName.WIDTH).IntValue;
				Console.WriteLine("Legacy JPEG left={0}, width={1}",left,width);
				if(width!=(left==12?128:112))throw new Exception("Legacy JPEG baseline changed");
			}
		}
		var disabled = Path.GetFullPath("baseline/disabled.pdf");
		File.Copy(output, disabled);
		importer.ImportBookmarks = false;
		bool observed = false;
		AppDomain.CurrentDomain.FirstChanceException += delegate(object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) {
			if (e.Exception is NullReferenceException && e.Exception.TargetSite == merge) observed = true;
		};
		// 仅关闭当前测试线程的旧版单按钮错误框。
		var thread = GetCurrentThreadId();
		using (var timer = new System.Threading.Timer(delegate {
			EnumThreadWindows(thread, delegate(IntPtr window, IntPtr data) {
				var ok = GetDlgItem(window, 1);
				if (ok != IntPtr.Zero && GetDlgItem(window, 2) == IntPtr.Zero)
					PostMessage(ok, 0xf5, IntPtr.Zero, IntPtr.Zero);
				return true;
			}, IntPtr.Zero);
		}, null, 100, 100)) {
			try { merge.Invoke(null, new object[]{sources, new FilePath(disabled), null}); }
			catch (TargetInvocationException) { if (!observed) throw; }
		}
		Console.WriteLine("Legacy ImportBookmarks=false: NullReferenceException={0}, bytes={1}->{2}",
			observed, new FileInfo(output).Length, new FileInfo(disabled).Length);
		if (!observed) throw new Exception("Legacy bookmark error not reproduced");
	}
}
