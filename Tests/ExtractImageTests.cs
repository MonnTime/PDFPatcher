using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Views.Pages;
using Image = iTextSharp.text.Image;

class ExtractImageTests : ExtractPageTests {
	static ExtractImagePage Page;
	static ComboBox Combo(string id) { return (ComboBox)Page.FindName(id); }
	static void Check(string id, bool value) {
		((CheckBox)Page.FindName(id)).SetCurrentValue(CheckBox.IsCheckedProperty,value);
	}
	static void Extract(string[] files,string folder,string range="",string mask="0000",string state="成功",int reply=0) {
		var picker=Page.FindName("_Source");
		picker.GetType().GetMethod("SelectFiles",Instance).Invoke(picker,new object[]{files});
		Combo("_Target").Text=folder;
		Combo("_Mask").Text=mask;
		((TextBox)Page.FindName("_Range")).Text=range;
		var log=Execute(folder,state.Contains("失败"),reply,delegate {
			((Button)Page.FindName("_Extract")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		});
		var window=Application.Current.MainWindow;
		var status=((TextBlock)window.FindName("_StatusText")).Text;
		Require(status.StartsWith(state+"：") && log.Contains(status),folder+" "+status+" "+log);
		if(state=="成功") {
			var total=(ProgressBar)window.FindName("_TotalProgress");
			Require(total.Value==total.Maximum && total.Value==(reply==6?1:Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Length),folder+" progress");
		}
	}
	static Image Stripe(int width,int height,byte color) {
		var pixels=new byte[width*height*3];
		for(int i=0;i<width*height;i++) {
			pixels[i*3]=color;
			pixels[i*3+1]=(byte)(i/width*20);
		}
		return Image.GetInstance(width,height,3,8,pixels);
	}
	static string MakePdf() {
		var doc=new iTextSharp.text.Document();
		var writer=PdfWriter.GetInstance(doc,File.Create("stripes.pdf"));
		doc.Open();
		var canvas=writer.DirectContent;
		canvas.AddImage(Stripe(16,8,200),16,0,0,8,40,48);
		canvas.AddImage(Stripe(16,8,10),16,0,0,8,40,40);
		var stamp=PdfAnnotation.CreateStamp(writer,new iTextSharp.text.Rectangle(100,100,112,106),"stamp","Approved");
		var appearance=canvas.CreateAppearance(12,6);
		appearance.AddImage(Stripe(12,6,80),12,0,0,6,0,0);
		stamp.SetAppearance(PdfAnnotation.APPEARANCE_NORMAL,appearance);
		writer.AddAnnotation(stamp);
		doc.Close();
		return Path.GetFullPath("stripes.pdf");
	}
	static void Test() {
		var b=Sample("B.pdf","B",2);
		var original=Hash(b);
		var one=new[]{b};
		Extract(one,"single","1-2");
		var files=Directory.GetFiles("single").OrderBy(f=>f).ToArray();
		Require(files.Length==2,"S06");
		foreach(var f in files) using(var image=System.Drawing.Image.FromFile(f)) Require(image.Width==1 && image.Height==1,f);
		var context=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext");
		var recent=context.GetProperty("Recent").GetValue(null,null);
		var folders=(System.Collections.IList)recent.GetType().GetProperty("Folders").GetValue(recent,null);
		var sources=(System.Collections.IList)recent.GetType().GetProperty("SourcePdfFiles").GetValue(recent,null);
		Require(folders.Count==1 && (string)folders[0]=="single" && sources.Count==1 && (string)sources[0]==b,"History");
		File.Copy(b,"C.pdf");
		Extract(new[]{b,Path.GetFullPath("C.pdf")},"multi","2","图000");
		foreach(var folder in new[]{"multi/B","multi/C"}) {
			var file=Directory.GetFiles(folder).Single();
			Require(Path.GetFileNameWithoutExtension(file)=="图002" && Hash(file)==Hash(files[1]),file);
		}
		Page.Reload();
		Require(folders.Count==1 && sources.Count==1 && Combo("_Target").Text=="multi" && ((TextBox)Page.FindName("_Range")).Text=="2","Batch history/settings");
		var stripes=new[]{MakePdf()};
		var hash=Hash(stripes[0]);
		Extract(stripes,"plain");
		Require(Directory.GetFiles("plain").Length==2,"Plain images");
		Check("_Annotations",true);
		Extract(stripes,"annotations");
		var annotated=Directory.GetFiles("annotations");
		Require(annotated.Length==3 && annotated.Any(f=>{
			using(var img=System.Drawing.Image.FromFile(f)) return img.Width==12 && img.Height==6;
		}),"Stamp");
		Check("_Annotations",false);
		Check("_Merge",true);
		Extract(stripes,"merged");
		using(var img=System.Drawing.Image.FromFile(Directory.GetFiles("merged").Single()))
			Require(img.Width==16 && img.Height==16,"Merge "+img.Size);
		Check("_Merge",false);
		Check("_Flip",true);
		Extract(stripes,"flip");
		foreach(var f in Directory.GetFiles("plain")) {
			using(var img=new System.Drawing.Bitmap(f))
			using(var flipped=new System.Drawing.Bitmap(Path.Combine("flip",Path.GetFileName(f)))) {
				Require(img.GetPixel(0,0)!=img.GetPixel(0,7) && img.GetPixel(0,0)==flipped.GetPixel(0,7),"Flip");
			}
		}
		Check("_Flip",false);
		var width=Page.FindName("_Width");
		width.GetType().GetProperty("Value").SetValue(width,17d,null);
		Extract(stripes,"filtered",state:"全部跳过");
		Require(Directory.GetFiles("filtered").Length==0,"Filter");
		width.GetType().GetProperty("Value").SetValue(width,0d,null);
		Extract(one,b,state:"失败");
		Extract(one,"unsafe",mask:"../000",state:"失败");
		Extract(one,"duplicate",mask:"'fixed'",state:"失败");
		Directory.CreateDirectory("other");
		File.Copy(b,"other/B.pdf");
		Extract(new[]{b,Path.GetFullPath("other/B.pdf")},"same",state:"失败");
		Require(!Directory.Exists("same") && !Directory.Exists("unsafe"),"Preflight");
		var old=Hash(files[0]);
		File.WriteAllText(files[0],"old");
		Extract(one,"single","1",state:"全部跳过",reply:7);
		Extract(one,"single","1",state:"已取消",reply:2);
		Require(File.ReadAllText(files[0])=="old","Overwrite declined");
		using(File.Open(files[0],FileMode.Open,FileAccess.ReadWrite,FileShare.None))
			Extract(one,"single","1",state:"失败",reply:6);
		Require(File.ReadAllText(files[0])=="old","Locked");
		Extract(one,"single","1",reply:6);
		Require(Hash(files[0])==old && Hash(b)==original && Hash(stripes[0])==hash,"Replace/source");
		Directory.CreateDirectory("partial");
		var locked=Path.Combine("partial",Path.GetFileName(files[1]));
		File.WriteAllText(locked,"original");
		using(File.Open(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
			Extract(one,"partial",state:"部分失败",reply:6);
		var total=(ProgressBar)Application.Current.MainWindow.FindName("_TotalProgress");
		Require(total.Value==1 && total.Maximum==2 && File.ReadAllText(locked)=="original"
			&& Hash(Path.Combine("partial",Path.GetFileName(files[0])))==old,"Partial failure");
		Extract(one,"macro","-1","\"<源文件名>\"00");
		Require(Path.GetFileNameWithoutExtension(Directory.GetFiles("macro").Single())=="B02","Macro/last page");
		((TabControl)Page.FindName("_Tabs")).SelectedIndex=1;
		Page.UpdateLayout();
		Combo("_Mask").Text="图片00";
		Require(((TextBlock)Page.FindName("_Preview")).Text.Contains("图片01.jpg"),"Preview");
		Console.WriteLine("PASS extract images");
	}
	[STAThread]
	static int Main() {
		Console.OutputEncoding=System.Text.Encoding.UTF8;
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new ExtractImageTests();
				var window=app.MainWindow;
				_Runner=window.GetType().GetField("_Runner",Instance).GetValue(window);
				((ListBox)window.FindName("_Navigation")).SelectedIndex=5;
				Page=(ExtractImagePage)((ContentControl)window.FindName("_ContentHost")).Content;
				app.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
				Test();
				window.Close();
			}
			catch(Exception ex) {
				Console.Error.WriteLine(ex);
				app.Shutdown(1);
			}
		}));
		return app.Run();
	}
}
