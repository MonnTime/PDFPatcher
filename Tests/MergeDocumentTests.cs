using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using WF = System.Windows.Forms;

class MergeDocumentTests : ExtractPageTests
{
	static MergerControl _Page;
	static object Field(string name) {
		return typeof(MergerControl).GetField(name, Instance).GetValue(_Page);
	}
	static SourceItem Item(string file) {
		return (SourceItem)typeof(SourceItem).GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static,
			null, new[] { typeof(string) }, null).Invoke(null, new object[] { Path.GetFullPath(file) });
	}
	static void SetItems(params SourceItem[] items) {
		var root = (SourceItem)Field("_itemsContainer");
		root.Items.Clear();
		root.Items.AddRange(items);
		var list = Field("_ItemList");
		list.GetType().GetProperty("Objects").SetValue(list, root.Items, null);
	}
	static string Merge(string name, string target, bool individual = false, bool error = false, int reply = 0, string info = "") {
		((WF.CheckBox)Field("_IndividualMergerModeBox")).Checked = individual;
		((WF.Control)Field("_BookmarkControl")).Text = info;
		((WF.Control)Field("_TargetPdfFile")).Text = target;
		var log = Execute(name, error, reply, _Page.DefaultButton.PerformClick);
		var expected = error ? "失败" : reply == 2 || name == "cancel writing" ? "已取消" : reply == 7 ? "全部跳过" : "成功";
		var status = ((TextBlock)Application.Current.MainWindow.FindName("_StatusText")).Text;
		Require(status.StartsWith(expected + "：") && log.Contains(status), name + ": " + status);
		return log;
	}
	static void Verify(string target, params string[] sources) {
		using (var pdf = new PdfReader(target)) {
			int index = 0;
			foreach (var file in sources) {
				using (var input = new PdfReader(file)) {
					for (int i = 1; i <= input.NumberOfPages; i++) {
						Require(input.GetPageContent(i).SequenceEqual(pdf.GetPageContent(++index)), target + " page " + index);
					}
				}
			}
			Require(index == pdf.NumberOfPages && !pdf.IsRebuilt(), target);
		}
	}
	static void Test() {
		string a = Sample("A.pdf", "B", 12), b = Sample("B.pdf", "C", 2);
		string ha = Hash(a), hb = Hash(b);
		_Page.ExecuteCommand("OpenFile", a, b);
		var deadline = DateTime.UtcNow.AddSeconds(10);
		while (((BackgroundWorker)Field("_AddDocumentWorker")).IsBusy) {
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
			Require(DateTime.UtcNow < deadline, "Add timeout");
		}
		Merge("A+B into B", b, error: true);
		Merge("implicit extension", "./a", error: true);
		Require(Hash(a) == ha && Hash(b) == hb, "Collision");
		var log = Merge("S04", "out/merged");
		Verify("out/merged.pdf", a, b);
		Require(log.Contains("成功合并 14 页到：<<" + Path.GetFullPath("out/merged.pdf")), log);
		Merge("individual", "out/ignored.pdf", true);
		Verify("out/A.pdf.pdf", a);
		Verify("out/B.pdf.pdf", b);
		File.Copy(b, "old.pdf");
		Merge("decline", "old.pdf", reply: 7);
		Require(Hash("old.pdf") == hb, "Decline");
		Merge("cancel", "old.pdf", reply: 2);
		Require(Hash("old.pdf") == hb, "Cancel");
		using (File.Open("old.pdf", FileMode.Open, FileAccess.Read, FileShare.None)) {
			Merge("locked", "old.pdf", error: true, reply: 6);
		}
		Require(Hash("old.pdf") == hb, "Locked");
		Merge("overwrite", "old.pdf", reply: 6);
		Verify("old.pdf", a, b);
		var old = Hash("old.pdf");
		Merge("info conflict", "old.pdf", error: true, info: "old.pdf");
		Merge("missing info", "old.pdf", error: true, info: "missing.xml");
		Directory.CreateDirectory("group/sub");
		File.Copy(b, "group/sub/B.pdf");
		var group = Item("group");
		Require(group.HasSubItems && group.Items[0].HasSubItems, "Nested folder");
		SetItems(Item(a), group);
		Merge("nested collision", "group/sub/B.pdf", error: true);
		Require(Hash("group/sub/B.pdf") == hb, "Nested input");
		Merge("folder output", "groups/ignored.pdf", true);
		Verify("groups/group.pdf", b);
		Verify("groups/A.pdf.pdf", a);
		var parent = Item(a);
		parent.Items.Add(Item(b));
		SetItems(parent);
		Merge("child collision", b, error: true);
		Merge("grouped", "grouped.pdf");
		Verify("grouped.pdf", a, b);
		SetItems(Item(a), Item(a));
		Merge("repeated input", "twice.pdf");
		Verify("twice.pdf", a, a);
		Merge("duplicate outputs", "duplicates/unused.pdf", true, true);
		Require(!Directory.Exists("duplicates"), "Duplicate output");
		Directory.CreateDirectory("cross");
		File.Copy(b, "cross/B.pdf.pdf");
		SetItems(Item(a), Item(b), Item("cross/B.pdf.pdf"));
		Merge("later derived collision", "cross/ignored.pdf", true, true);
		Require(!File.Exists("cross/A.pdf.pdf") && Hash("cross/B.pdf.pdf") == hb, "Cross row");
		SetItems(Item(a), Item(b));
		Merge("later cancel", "cross/ignored.pdf", true, reply: 2);
		Verify("cross/A.pdf.pdf", a);
		Require(Hash("cross/B.pdf.pdf") == hb, "Later cancel");
		File.Copy(b, "removed.pdf");
		SetItems(Item(a), Item("removed.pdf"));
		File.Delete("removed.pdf");
		Merge("missing input", "missing/ignored.pdf", true, true);
		Require(!Directory.Exists("missing"), "Missing input");
		File.WriteAllText("bad.png", "invalid");
		SetItems(Item(a), Item("bad.png"));
		Merge("bad second image", "old.pdf", error: true, reply: 6);
		Require(Hash("old.pdf") == old, "Incomplete PDF replaced target");
		File.WriteAllText("bad.xml", "<invalid");
		SetItems(Item(a));
		Merge("invalid info", "old.pdf", error: true, reply: 6, info: "bad.xml");
		Require(Hash("old.pdf") == old, "Invalid info");
		SetItems(Item(Sample("long.pdf", "test", 500)));
		var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(3) };
		bool cancelled = false;
		timer.Tick += delegate {
			if (!Directory.GetDirectories(".", ".pdfpatcher-*").Any(d => File.Exists(Path.Combine(d, "merged.pdf")))) return;
			timer.Stop();
			cancelled = true;
			((Button)Application.Current.MainWindow.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		};
		timer.Start();
		log = Merge("cancel writing", "old.pdf", reply: 6);
		timer.Stop();
		Require(cancelled && log.Contains("已经取消操作") && Hash("old.pdf") == old, "Cancel writing");
		using (var bmp = new System.Drawing.Bitmap(128, 128)) {
			bmp.Save("pic.jpg", System.Drawing.Imaging.ImageFormat.Jpeg);
		}
		var pic = Item("pic.jpg");
		var crop = pic.GetType().GetProperty("Cropping").GetValue(pic, null);
		crop.GetType().GetProperty("Left").SetValue(crop, 16, null);
		pic.Items.Add(Item(b));
		SetItems(pic);
		var hash = Hash("pic.jpg");
		Merge("cropped JPEG", "photo.pdf");
		Require(Hash("pic.jpg") == hash, "JPEG input");
		using (var pdf = new PdfReader("photo.pdf")) {
			Require(pdf.NumberOfPages == 3, "Image child");
			var images = pdf.GetPageResources(1).GetAsDict(PdfName.XOBJECT);
			Require(images.GetAsStream(images.Keys.First()).GetAsNumber(PdfName.WIDTH).IntValue == 112, "JPEG crop");
		}
		File.Copy("pic.jpg", "0001.jpg");
		var source = Item("photo.pdf");
		source.GetType().GetProperty("ImportImagesOnly").SetValue(source, true, null);
		SetItems(source);
		Merge("images only", "images.pdf");
		Require(Hash("0001.jpg") == hash, "Extraction side effect");
		using (var pdf = new PdfReader("images.pdf")) Require(pdf.NumberOfPages == 1, "Extracted image");
		CheckBookmarkImport();
		Require(Hash(a) == ha && Hash(b) == hb, "Original PDFs");
		Console.WriteLine("PASS merge");
	}

	static void CheckBookmarkImport() {
		var context = typeof(SourceItem).Assembly.GetType("PDFPatcher.AppContext");
		var importer = (PDFPatcher.ImporterOptions)context.GetProperty("Importer").GetValue(null, null);
		var merger = (PDFPatcher.MergerOptions)context.GetProperty("Merger").GetValue(null, null);
		var labels = (System.Collections.Generic.List<PageLabel>)typeof(PDFPatcher.DocumentOptions)
			.GetProperty("PageLabels", Instance).GetValue(merger, null);
		var item = Item("chapters.pdf");
		var hash = Hash("chapters.pdf");
		item.GetType().GetProperty("PageRanges").SetValue(item, "2-4", null);
		SetItems(item);
		Require(importer.ImportBookmarks && merger.KeepBookmarks && labels.Count == 0, "Initial settings");
		labels.Add(new PageLabel { PageNumber = 1, StartPage = 7, Prefix = "Part-" });
		try {
			Merge("range and labels", "range.pdf");
			using (var baseline = new PdfReader("baseline/range.pdf"))
			using (var current = new PdfReader("range.pdf"))
			using (var input = new PdfReader("chapters.pdf")) {
				Require(current.NumberOfPages == 3 && PdfPageLabels.GetPageLabels(current)
					.SequenceEqual(new[]{"Part-7","Part-8","Part-9"}), "Labels");
				for (int i = 1; i <= 3; i++) {
					Require(current.GetPageContent(i).SequenceEqual(baseline.GetPageContent(i))
						&& current.GetPageContent(i).SequenceEqual(input.GetPageContent(i + 1)), "Range " + i);
				}
				foreach (var reader in new[]{baseline,current}) {
					var root = reader.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST);
					Require(root.GetAsString(PdfName.TITLE).ToUnicodeString() == "chapters", "Automatic bookmark");
					var child = root.GetAsDict(PdfName.FIRST);
					for (int i = 2; i <= 4; i++) {
						Require(child.GetAsString(PdfName.TITLE).ToUnicodeString() == "Chapter" + i, "Child " + i);
						child = child.GetAsDict(PdfName.NEXT);
					}
					Require(child == null, "Orphan bookmark");
				}
			}
			importer.ImportBookmarks = false;
			Merge("disabled bookmark import", "range.pdf", reply: 6);
			CheckResult("range.pdf", false, true, true, false);
			File.WriteAllText("external.xml", "<PDF信息><文档信息 标题=\"ImportedTitle\"/>"
				+ "<文档书签><书签 文本=\"External\" 页码=\"2\"/></文档书签>"
				+ "<页码样式><样式 实际页码=\"1\" 起始页码=\"3\" 页码前缀=\"Xml-\"/></页码样式></PDF信息>");
			var xmlHash = Hash("external.xml");
			var title = item.Bookmark;
			foreach (bool import in new[]{true,false})
			foreach (bool keep in new[]{true,false})
			foreach (bool list in new[]{true,false})
			foreach (bool external in new[]{true,false}) {
				importer.ImportBookmarks = import;
				merger.KeepBookmarks = keep;
				item.Bookmark = list ? title : null;
				var file = "merge-" + import + "-" + keep + "-" + list + "-" + external + ".pdf";
				Merge(file, file, info: external ? "external.xml" : "");
				CheckResult(file, import, keep, list, external);
				Require(importer.ImportBookmarks == import && merger.KeepBookmarks == keep, "Options changed");
			}
			item.Bookmark = title;
			Require(hash == Hash("chapters.pdf") && xmlHash == Hash("external.xml"), "Inputs changed");
		}
		finally {
			importer.ImportBookmarks = true;
			merger.KeepBookmarks = true;
			labels.Clear();
		}
		Merge("retry after enabling import", "retry.pdf");
		importer.ImportBookmarks = false;
	}

	static void CheckResult(string file, bool import, bool keep, bool list, bool external) {
		using (var pdf = new PdfReader(file))
		using (var input = new PdfReader("chapters.pdf")) {
			Require(!pdf.IsRebuilt() && pdf.NumberOfPages == 3, file);
			for (int i = 1; i <= 3; i++)
				Require(pdf.GetPageContent(i).SequenceEqual(input.GetPageContent(i+1)), file + " page " + i);
			if (external) Require(pdf.Info["Title"] == "ImportedTitle", file + " title");
			var labels = PdfPageLabels.GetPageLabels(pdf);
			Require(labels.SequenceEqual(external ? new[]{"Xml-3","Xml-4","Xml-5"} : new[]{"Part-7","Part-8","Part-9"}), file + " labels");
			var outlines = pdf.Catalog.GetAsDict(PdfName.OUTLINES);
			var entry = outlines == null ? null : outlines.GetAsDict(PdfName.FIRST);
			if (external && import) {
				CheckEntry(pdf, entry, "External", 2);
				Require(entry.Get(PdfName.NEXT) == null && entry.Get(PdfName.FIRST) == null, file + " external");
				return;
			}
			if (list) {
				CheckEntry(pdf, entry, "chapters", 1);
				Require(entry.Get(PdfName.NEXT) == null, file + " extra root");
				entry = entry.GetAsDict(PdfName.FIRST);
			}
			if (keep) {
				for (int i = 1; i <= 3; i++) {
					CheckEntry(pdf, entry, "Chapter" + (i+1), i);
					entry = entry.GetAsDict(PdfName.NEXT);
				}
			}
			Require(entry == null, file + " extra bookmark");
		}
	}

	static void CheckEntry(PdfReader pdf, PdfDictionary entry, string title, int page) {
		Require(entry != null && entry.GetAsString(PdfName.TITLE).ToUnicodeString() == title, title);
		var dest = entry.GetAsArray(PdfName.DEST) ?? entry.GetAsDict(PdfName.A).GetAsArray(PdfName.D);
		Require(dest.GetAsIndirectObject(0).Number == pdf.GetPageOrigRef(page).Number, title + " destination");
	}

	static void Restart() {
		var context = typeof(SourceItem).Assembly.GetType("PDFPatcher.AppContext");
		var importer = (PDFPatcher.ImporterOptions)context.GetProperty("Importer").GetValue(null, null);
		var merger = (PDFPatcher.MergerOptions)context.GetProperty("Merger").GetValue(null, null);
		Require(!importer.ImportBookmarks && merger.KeepBookmarks, "Restart settings");
		var item = Item("chapters.pdf");
		item.GetType().GetProperty("PageRanges").SetValue(item, "2-4", null);
		SetItems(item);
		Merge("disabled after restart", "restart.pdf", info: "external.xml");
		CheckResult("restart.pdf", false, true, true, true);
		Console.WriteLine("PASS merge restart");
	}

	[STAThread]
	static int Main(string[] args) {
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		var app = new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
			try {
				Dialogs.Current = new MergeDocumentTests();
				var window = app.MainWindow;
				_Runner = window.GetType().GetField("_Runner", Instance).GetValue(window);
				((ListBox)window.FindName("_Navigation")).SelectedIndex = 1;
				var host = ((ContentControl)window.FindName("_ContentHost")).Content;
				_Page = (MergerControl)host.GetType().GetProperty("Page").GetValue(host, null);
				app.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
				if (args.Length == 0) Test();
				else Restart();
				window.Close();
			}
			catch (Exception ex) {
				Console.Error.WriteLine(ex);
				app.Shutdown(1);
			}
		}));
		return app.Run();
	}
}
