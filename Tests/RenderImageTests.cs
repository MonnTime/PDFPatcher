using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Views.Pages;

class RenderImageTests : ExtractPageTests
{
	static RenderImagePage _Page;
	static ComboBox Combo(string name) { return (ComboBox)_Page.FindName(name); }
	static void Check(string name, bool value) {
		((Control)_Page.FindName(name)).SetCurrentValue(CheckBox.IsCheckedProperty,value);
	}
	static string Render(string scenario, string[] files, string target, bool merge = false,
		string range = "1-3", bool error = false, int reply = 0, string mask = "0000", int format = 0) {
		var picker = _Page.FindName("_Source");
		picker.GetType().GetMethod("SelectFiles", Instance).Invoke(picker, new object[] { files });
		Check("_Merge", merge);
		Combo("_Format").SelectedIndex = format;
		Combo("_Mask").Text = mask;
		((TextBox)_Page.FindName("_Range")).Text = range;
		Combo("_Target").Text = target;
		var log = Execute(scenario, error, reply, delegate {
			((Button)_Page.FindName("_Render")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		});
		var expected = scenario == "locked second image" ? "部分失败" : error ? "失败"
			: reply == 2 || scenario == "cancel rendering" ? "已取消" : reply == 7 ? "全部跳过" : "成功";
		var status = ((TextBlock)Application.Current.MainWindow.FindName("_StatusText")).Text;
		Require(status.StartsWith(expected + "：") && log.Contains(status), scenario + ": " + status);
		return log;
	}

	static void VerifyPdf(string file, int count) {
		using (var pdf = new PdfReader(file)) {
			Require(!pdf.IsRebuilt() && pdf.NumberOfPages == count, file);
			Require(pdf.Info["Creator"]=="PDFPatcher "+ProductVersion,"image PDF Creator");
			CheckProducer(pdf);
			for (int i = 1; i <= count; i++) {
				Require(pdf.GetPageResources(i).GetAsDict(PdfName.XOBJECT).Size > 0, file);
			}
		}
	}
	static void Images(string folder, int count) {
		var files = Directory.GetFiles(folder);
		Require(files.Length == count, folder);
		foreach (var file in files) {
			using (var image = System.Drawing.Image.FromFile(file)) Require(image.Width > 0 && image.Height > 0, file);
		}
	}
	static void Test() {
		var context = typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext");
		var extractor = context.GetProperty("ImageExtracter").GetValue(null, null);
		var path = extractor.GetType().GetProperty("OutputPath");
		path.SetValue(extractor, "preserve", null);
		var a = Sample("A.pdf", "B", 12);
		var b = Sample("B.pdf", "C", 2);
		var ha = Hash(a);
		var hb = Hash(b);
		var one = new[] { a };
		var both = new[] { a, b };
		Render("source as folder", one, a, error: true);
		Require(Hash(a) == ha, "Original A");
		Render("pdf as folder", one, "new.PDF", error: true);
		Require(!File.Exists("new.PDF") && !Directory.Exists("new.PDF"), "PDF path");
		File.WriteAllText("occupied", "keep");
		Render("file as folder", one, "occupied", error: true);
		Require(File.ReadAllText("occupied") == "keep", "File as folder");
		Render("merge into source", one, ".", true, error: true);
		Render("merge into later input", both, "./b.PDF", true, error: true);
		Render("missing later input", new[] { a, "missing.pdf" }, "missing", error: true);
		Render("duplicate name", one, "same", mask: "\"fixed\"", error: true);
		Render("unsafe mask", one, "escape", mask: "\"../\"0", error: true);
		Require(!Directory.Exists("same") && !Directory.Exists("missing") && !Directory.Exists("escape"), "Preflight");
		Render("S07", one, "images", range: "");
		Images("images", 12);
		var recent=context.GetProperty("Recent").GetValue(null,null);
		var folders=(System.Collections.IList)recent.GetType().GetProperty("Folders").GetValue(recent,null);
		var sources=(System.Collections.IList)recent.GetType().GetProperty("SourcePdfFiles").GetValue(recent,null);
		Require(folders.Count==1 && (string)folders[0]=="images" && sources.Count==1 && (string)sources[0]==a,"Single history");
		File.Copy(b, "images/0001.png", true);
		Render("skip image", one, "images", range: "1", reply: 7);
		Require(Hash("images/0001.png") == hb, "Skipped image");
		Render("replace image", one, "images", range: "1", reply: 6);
		Images("images", 12);
		Render("multiple", both, "multi", range: "1-2", format: 1);
		Images("multi/A", 2);
		Images("multi/B", 2);
		Require(folders.Count==1 && sources.Count==1,"Batch history");
		Render("tiff", one, "tiff", range: "1", format: 2);
		Images("tiff", 1);
		Render("merge folder", both, "out", true, "1-2");
		VerifyPdf("out/A.pdf", 4);
		var renderer = context.GetProperty("ImageRenderer").GetValue(null, null);
		Require((string)renderer.GetType().GetProperty("ExtractImagePath").GetValue(renderer, null) == Path.GetFullPath("out/A.pdf"), "Merge path");
		_Page.Reload();
		Require(((CheckBox)_Page.FindName("_Merge")).IsChecked==true && Combo("_Target").Text==Path.GetFullPath("out/A.pdf"),"Restore merge");
		Render("decline", one, b, true, reply: 7);
		Require(Hash(b) == hb, "Decline");
		Render("cancel", one, b, true, reply: 2);
		Require(Hash(b) == hb, "Cancel");
		File.Copy(b, "old.pdf");
		Render("replace", one, "old.pdf", true, reply: 6);
		VerifyPdf("old.pdf", 3);
		using (File.Open(b, FileMode.Open, FileAccess.Read, FileShare.None)) {
			Render("locked PDF", one, b, true, reply: 6, error: true);
		}
		var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(5) };
		bool cancelled = false;
		timer.Tick += delegate {
			if (Directory.GetFiles(".", ".pdfpatcher-*.pdf").Length == 0) return;
			timer.Stop();
			cancelled = true;
			((Button)Application.Current.MainWindow.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		};
		timer.Start();
		var log = Render("cancel rendering", one, b, true, "1-12", reply: 6);
		timer.Stop();
		Require(cancelled && log.Contains("已经取消操作") && Hash(b) == hb, "Cancel rendering");
		Directory.CreateDirectory("partial");
		File.Copy(b, "partial/0002.png");
		using (File.Open("partial/0002.png", FileMode.Open, FileAccess.Read, FileShare.None)) {
			Render("locked second image", one, "partial", reply: 6, error: true);
		}
		Require(File.Exists("partial/0001.png") && Hash("partial/0002.png") == hb && !File.Exists("partial/0003.png"), "Partial output");
		Combo("_Dpi").Text="144";
		Combo("_Rotation").SelectedIndex=1;
		Check("_Gray",true);
		Render("rotate",one,"rotate",range:"2",mask:"图片000");
		using(var image=System.Drawing.Image.FromFile("rotate/图片002.png"))
			Require(image.Width==1684 && image.Height==1190,"Rotated dimensions "+image.Size);
		Combo("_Rotation").SelectedIndex=0;
		var width=_Page.FindName("_Width");
		width.GetType().GetProperty("Value").SetValue(width,300d,null);
		Check("_ByWidth",true);
		Render("fixed width",one,"width",range:"1");
		using(var image=System.Drawing.Image.FromFile("width/0001.png")) Require(image.Width==300,"Width "+image.Size);
		var forms=new[]{Sample("forms.pdf","forms",3)};
		Render("visible",forms,"visible",range:"1");
		Check("_Hide",true);
		Render("hidden",forms,"hidden",range:"1");
		Require(Hash("visible/0001.png")!=Hash("hidden/0001.png"),"Annotations");
		var doc=new iTextSharp.text.Document();
		var writer=PdfWriter.GetInstance(doc,File.Create("color.pdf"));
		doc.Open();
		var canvas=writer.DirectContent;
		canvas.SetRGBColorFill(255,0,0);
		canvas.Rectangle(0,600,200,200);
		canvas.Fill();
		doc.Close();
		var color=new[]{Path.GetFullPath("color.pdf")};
		Render("gray",color,"gray",range:"1");
		Check("_Rgb",true);
		Render("rgb",color,"rgb",range:"1");
		using(var gray=new System.Drawing.Bitmap("gray/0001.png"))
		using(var rgb=new System.Drawing.Bitmap("rgb/0001.png")) {
			var g=gray.GetPixel(50,50);
			var r=rgb.GetPixel(50,50);
			Require(g.R==g.G && g.G==g.B && g.R<255 && r.R>200 && r.G<50,"Color "+g+" "+r);
		}
		Check("_Horizontal",true);
		Check("_Vertical",true);
		Render("flip",color,"flip",range:"1");
		using(var flip=new System.Drawing.Bitmap("flip/0001.png")) {
			var r=flip.GetPixel(flip.Width-50,flip.Height-50);
			Require(r.R>200 && r.G<50 && flip.GetPixel(50,50).G>200,"Flip "+r);
		}
		Check("_ByRatio",true);
		var ratio=_Page.FindName("_Ratio");
		ratio.GetType().GetProperty("Value").SetValue(ratio,0.5d,null);
		Combo("_Dpi").Text="72";
		Render("scale",one,"scaled",range:"1");
		using(var image=System.Drawing.Image.FromFile("scaled/0001.png")) Require(Math.Abs(image.Width-298)<=1 && image.Height==421,"Scale "+image.Size);
		((TabControl)_Page.FindName("_Tabs")).SelectedIndex=1;
		_Page.UpdateLayout();
		Combo("_Mask").Text="页000";
		Combo("_Format").SelectedIndex=1;
		Require(((TextBlock)_Page.FindName("_Preview")).Text.Contains("页001.jpg"),"Preview format");
		Combo("_Mask").Text="图00";
		Require(((TextBlock)_Page.FindName("_Preview")).Text.Contains("图01.jpg"),"Preview text");
		Require(Hash(a) == ha && Hash(b) == hb, "Original files");
		Require((string)path.GetValue(extractor, null) == "preserve", "Extractor settings");
		Console.WriteLine("PASS render");
	}

	[STAThread]
	static int Main() {
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		var app = new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
			try {
				Dialogs.Current = new RenderImageTests();
				var window = app.MainWindow;
				_Runner = window.GetType().GetField("_Runner", Instance).GetValue(window);
				((ListBox)window.FindName("_Navigation")).SelectedIndex = 6;
				var host = ((ContentControl)window.FindName("_ContentHost")).Content;
				_Page = (RenderImagePage)host;
				app.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
				Test();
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
