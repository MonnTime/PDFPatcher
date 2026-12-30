using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Views.Pages;
using PDFPatcher.Views.Controls;

class OcrPageTests : ExtractPageTests, IDialogService {
	static bool Asked;
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		Require(message.Contains("任务"),message);
		Asked=true;
		return null;
	}
	static OcrPage Page;
	static Window Shell;
	static T Control<T>(string name) { return (T)Page.FindName(name); }
	static void Command(string name) { Shell.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Shell,new object[]{name}); }
	static void Pump(Func<bool> condition) {
		var until=DateTime.UtcNow.AddSeconds(15);
		while(!condition()) {
			Shell.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
			Require(DateTime.UtcNow<until,"Timeout");
		}
	}
	static void Create() {
		using(var bmp=new System.Drawing.Bitmap(1400,360))
		using(var g=System.Drawing.Graphics.FromImage(bmp))
		using(var font=new System.Drawing.Font("Microsoft YaHei",48,System.Drawing.GraphicsUnit.Pixel)) {
			g.Clear(System.Drawing.Color.White);
			g.DrawString("简体中文测试 2026",font,System.Drawing.Brushes.Black,60,60);
			bmp.Save("image.png",System.Drawing.Imaging.ImageFormat.Png);
		}
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(700,180));
		var writer=PdfWriter.GetInstance(doc,File.Create("sample.pdf"));
		doc.Open();
		writer.DirectContent.AddImage(iTextSharp.text.Image.GetInstance(Path.GetFullPath("image.png")),700,0,0,180,0,0);
		doc.Close();
		File.WriteAllText("existing.xml","<PDF信息><识别结果 页码=\"1\"><图片 宽=\"1400\" 高=\"360\" 矩阵=\"700 0 0 180 0 0\"><内容 文本=\"简体中文测试\" 左=\"60\" 上=\"62\" 右=\"361\" 下=\"125\" /></图片></识别结果></PDF信息>");
	}
	static void Preview(bool accept,int expected) {
		int count=0;
		var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
		timer.Tick+=delegate {
			var win=Application.Current.Windows.Cast<Window>().FirstOrDefault(w=>w.Title=="核对识别结果");
			if(win==null)return;
			var dock=(DockPanel)win.Content;
			var button=(Button)((StackPanel)dock.Children[0]).Children[0];
			if(!button.IsEnabled)return;
			count++;
			if(accept) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			else win.Close();
		};
		timer.Start();
		try {
			var log=Execute("preview",false,0,delegate{Command("_SaveBookmark");});
			Require(count==expected && log.Contains(accept?"成功：共 "+expected+" 项":"已取消"),log);
		}
		finally {timer.Stop();}
	}
	static void Test() {
		Create();
		var nav=(ListBox)Shell.FindName("_Navigation");
		nav.SelectedIndex=2;
		Page=(OcrPage)((ContentControl)Shell.FindName("_ContentHost")).Content;
		var source=Control<FilePickerBox>("_Source");
		var result=Control<ComboBox>("_Result");
		var engine=Control<ComboBox>("_Engine");
		var lang=Control<ComboBox>("_Language");
		var recognize=Control<Button>("_Recognize");
		var target=Control<FilePickerBox>("_Target");
		var hint=Control<TextBlock>("_Availability");
		var original=Hash("sample.pdf");
		source.Text=Path.GetFullPath("sample.pdf");
		result.Text="existing.xml";
		target.Text="out.pdf";
		Pump(delegate{return !hint.Text.Contains("正在检查");});
		Require(recognize.IsDefault && (int)lang.SelectedValue==2052 && engine.SelectedIndex==0,"default engine");
		Command("_Action");
		Require(_Error!=null && !File.Exists("out.pdf"),"default does not write PDF");
		Preview(false,1);
		Require(!File.Exists("out.pdf"),"cancelled preview");
		Preview(true,1);
		Require(File.Exists("out.pdf") && Hash("sample.pdf")==original,"independent writeback");
		engine.SelectedIndex=2;
		lang.SelectedValue=1041;
		Require(!recognize.IsEnabled,"unsupported language");
		lang.SelectedValue=1033;
		nav.SelectedIndex=4;
		nav.SelectedIndex=2;
		Require(engine.SelectedIndex==2 && source.Text==Path.GetFullPath("sample.pdf"),"navigation");
		if(Directory.Exists("OCR")) {
			Require(recognize.IsEnabled,hint.Text);
			File.Copy("sample.pdf","second.pdf");
			string[] files={source.Text,Path.GetFullPath("second.pdf")};
			source.GetType().GetMethod("SelectFiles",Instance).Invoke(source,new object[]{files});
			Control<CheckBox>("_Raw").SetCurrentValue(CheckBox.IsCheckedProperty,true);
			Control<CheckBox>("_Mono").IsChecked=false;
			result.Text=Path.GetFullPath("results.xml");
			var cancelled=Execute("cancel OCR",false,0,delegate {
				Command("_Action");
				Require((bool)_Runner.GetType().GetProperty("IsBusy").GetValue(_Runner,null),"start");
				Command("_SaveBookmark");
				Shell.Close();
				((Button)Shell.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			});
			Require(Asked && Shell.IsVisible && cancelled.Contains("已取消") && !File.Exists("sample.xml") && !File.Exists("second.xml"),cancelled);
			var log=Execute("rapid batch",false,0,delegate{Command("_Action");});
			Require(log.Contains("成功：共 2 项") && File.Exists("second.xml") && XElement.Load("sample.xml").Descendants("内容").Any(),log);
			target.Text=Directory.GetCurrentDirectory()+"\\<源文件名>-out.pdf";
			Preview(true,2);
			Require(File.Exists("sample-out.pdf") && File.Exists("second-out.pdf"),"batch output");
			Page.Reload();
			Require((int)lang.SelectedValue==1033 && engine.SelectedIndex==0,"session and language");
		}
		else Require(!recognize.IsEnabled && hint.Text.Contains("未找到"),hint.Text);
		typeof(OcrPage).GetMethod("PDFPatcher.Functions.IResettableControl.Reset",Instance).Invoke(Page,null);
		Require((int)lang.SelectedValue==2052 && engine.SelectedIndex==0,"reset");
		Console.WriteLine("PASS WPF OCR, component="+Directory.Exists("OCR"));
	}
	[STAThread]
	static int Main() {
		Console.OutputEncoding=System.Text.Encoding.UTF8;
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new OcrPageTests();
				Shell=app.MainWindow;
				_Runner=Shell.GetType().GetField("_Runner",Instance).GetValue(Shell);
				Test();
				Shell.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
