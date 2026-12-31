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
	static string CloseMode;
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		if(message.StartsWith("是否覆盖目标文件？"))return base.ConfirmYesNoCancel(message);
		Require(message.Contains("任务"),message);
		Asked=true;
		if(CloseMode!=null)return CloseMode=="wait";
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
	static void Preview(bool accept,int expected,int reply=0,bool partial=false) {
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
			var log=Execute("preview",false,reply,delegate{Command("_SaveBookmark");});
			Require(count==expected,log);
			if(partial) CheckProgress(log,1);
			else Require(log.Contains(accept?"成功：共 "+expected+" 项":"已取消"),log);
		}
		finally {timer.Stop();}
	}
	static void CheckProgress(string log,int committed) {
		var count=(TextBlock)Shell.FindName("_TotalCount");
		var bar=(ProgressBar)Shell.FindName("_TotalProgress");
		var status=committed==1?"部分失败：成功 1，跳过 0":"成功：共 2 项";
		Require(count.IsVisible && count.Text==committed+"/2" && bar.Maximum==2 && bar.Value==committed
			&& ((TextBlock)Shell.FindName("_StatusText")).Text==status && log.Contains(status),count.Text+" "+log);
		Require(!Directory.GetDirectories(".",".ocr-*").Any(),"staging after "+status);
		Console.WriteLine("PASS "+status+" "+count.Text);
	}
	static void LockedSecond(string first,string second,Action run) {
		var old=Hash(second);
		Require(!File.Exists(first),"unexpected first output");
		using(File.Open(second,FileMode.Open,FileAccess.Read,FileShare.Read)) run();
		Require(File.Exists(first) && Hash(second)==old,"partial commit: "+second);
	}
	// 仅在本测试进程临时模拟已检测到的 MODI 语言，不创建或注册 COM 对象。
	static void SimulateEngines() {
		const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
		var modi=typeof(PDFPatcher.Processor.ModiOcr);
		var installed=modi.GetField("__ModiInstalled",flags);
		var languages=(System.Collections.Generic.List<int>)modi.GetField("__InstalledLanguage",flags).GetValue(null);
		// 独立宿主，在首次构造视图模型前设置；避免 JIT 已内联静态只读值。
		languages.Clear();
		languages.Add(2052);
		installed.SetValue(null,true);
		((ListBox)Shell.FindName("_Navigation")).SelectedIndex=2;
		Page=(OcrPage)((ContentControl)Shell.FindName("_ContentHost")).Content;
		var engine=Control<ComboBox>("_Engine");
		var lang=Control<ComboBox>("_Language");
		var action=Control<Button>("_Recognize");
		var hint=Control<TextBlock>("_Availability");
		Require(engine.SelectedIndex==1 && action.IsEnabled && hint.Text.Contains("已安装的 MODI"),hint.Text);
		lang.SelectedValue=1033;
		Require(!action.IsEnabled && engine.SelectedIndex==1 && hint.Text.Contains("未安装"),hint.Text);
		engine.SelectedIndex=2;
		Pump(delegate{return !hint.Text.Contains("正在检查");});
		Require(action.IsEnabled==Directory.Exists("OCR") && engine.SelectedIndex==2,hint.Text);
		engine.SelectedIndex=1;
		Require(!action.IsEnabled,"missing MODI language");
		lang.SelectedValue=2052;
		Require(action.IsEnabled,"MODI reselection");
		engine.SelectedIndex=0;
		Require(!action.IsEnabled,"explicit none");
		Console.WriteLine("PASS simulated MODI language and explicit engine selection");
	}
	// 调用真实 OcrBatch 和外壳，将生成回调换成可中断的样本复制，卷本身不受影响。
	static void SimulateDiskFull(string ext,bool overwrite) {
		var folder=Directory.CreateDirectory("容错 "+ext+overwrite).FullName;
		var dest=Directory.CreateDirectory(Path.Combine(folder,"输出")).FullName;
		var files=new[]{"a","b"}.Select(n=>Path.Combine(folder,n+".pdf")).ToArray();
		foreach(var f in files) {
			File.Copy("sample.pdf",f);
			if(ext==".pdf")File.Copy("existing.xml",Path.ChangeExtension(f,".xml"));
		}
		var inputs=Directory.GetFiles(folder).ToDictionary(f=>f,Hash);
		var first=Path.Combine(dest,"a"+ext);
		var second=Path.Combine(dest,"b"+ext);
		if(overwrite)File.WriteAllText(second,"keep");
		var old=overwrite?Hash(second):null;
		var bytes=ext==".txt"?System.Text.Encoding.UTF8.GetBytes("简体中文测试 2026"):
			File.ReadAllBytes(ext==".pdf"?"out.pdf":"existing.xml");
		var batchType=typeof(OcrPage).Assembly.GetType("PDFPatcher.Services.Ocr.OcrBatch",true);
		foreach(bool fail in new[]{true,false}) {
			var xml=ext==".pdf"?Path.Combine(folder,"a.xml"):first;
			var batch=Activator.CreateInstance(batchType,Instance,null,new object[]{files,xml,dest,ext==".pdf"},null);
			int generated=0;
			Action<object,string> generate=delegate(object job,string path) {
				using(var stream=File.Open(path,FileMode.CreateNew)) {
					bool interrupt=++generated==2 && fail;
					stream.Write(bytes,0,interrupt?bytes.Length/2:bytes.Length);
					stream.Flush(true);
					if(interrupt)throw new IOException("模拟磁盘空间不足",unchecked((int)0x80070070));
				}
			};
			Action run=delegate {
				try {
					batchType.GetMethod("Run",Instance).Invoke(batch,new object[]{new Action<object>(delegate{}),generate,true,null,null});
				}
				catch(System.Reflection.TargetInvocationException ex) { throw ex.InnerException; }
			};
			var log=Execute("disk full simulation "+ext+" overwrite="+overwrite+" fail="+fail,false,overwrite||!fail?6:0,
				delegate{_Runner.GetType().GetMethod("Run").Invoke(_Runner,new object[]{run,null});});
			CheckProgress(log,fail?1:2);
			Require(generated==2 && log.Contains("模拟磁盘空间不足")==fail && !log.Contains(".ocr-"),log);
			Require(inputs.All(k=>Hash(k.Key)==k.Value) && !Directory.GetDirectories(dest).Any(),"inputs and stage");
			Require(File.ReadAllBytes(first).SequenceEqual(bytes),"first result");
			if(fail) Require(overwrite?Hash(second)==old:!File.Exists(second),"second result changed");
			else Require(File.ReadAllBytes(second).SequenceEqual(bytes),"retry");
		}
	}
	static void CheckPrivacyNotice() {
		var notice=Control<TextBlock>("_PrivacyNotice");
		var scroll=Control<ScrollViewer>("_OptionsScroll");
		var width=Shell.Width;
		var height=Shell.Height;
		Shell.Width=Shell.MinWidth;
		Shell.Height=Shell.MinHeight;
		Shell.UpdateLayout();
		var text=new System.Windows.Documents.TextRange(notice.ContentStart,notice.ContentEnd).Text;
		Require(text.Contains("XML") && text.Contains("TXT") && text.Contains("日志")
			&& text.Contains("遮挡") && text.Contains("裁切") && text.Contains("隐藏"),"privacy wording: "+text);
		Require(scroll.ViewportHeight>0 && scroll.ScrollableHeight>0,"scrollable options");
		var top=notice.TranslatePoint(new Point(),Page);
		scroll.ScrollToEnd();
		Shell.UpdateLayout();
		Require(scroll.VerticalOffset>0 && notice.TranslatePoint(new Point(),Page)==top,"notice scrolled away");
		Require(notice.IsVisible && notice.ActualHeight>notice.FontSize*2 && top.X>=0 && top.Y>=0
			&& top.X+notice.ActualWidth<=Page.ActualWidth+1,"notice visibility");
		foreach(var name in new[]{"_Import","_Recognize"}) {
			var button=Control<Button>(name);
			var pos=button.TranslatePoint(new Point(),Page);
			Require(button.IsVisible && pos.Y>=top.Y+notice.ActualHeight && pos.Y+button.ActualHeight<=Page.ActualHeight+1
				&& pos.X>=0 && pos.X+button.ActualWidth<=Page.ActualWidth+1,name+" clipped");
		}
		Console.WriteLine("PASS privacy notice and buttons at {0}x{1}",Shell.ActualWidth,Shell.ActualHeight);
		scroll.ScrollToHome();
		Shell.Width=width;
		Shell.Height=height;
		Shell.UpdateLayout();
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
		CheckPrivacyNotice();
		Require(recognize.IsDefault && (int)lang.SelectedValue==2052 && engine.SelectedIndex==0,"default engine");
		Command("_Action");
		Require(_Error!=null && !File.Exists("out.pdf"),"default does not write PDF");
		Preview(false,1);
		Require(!File.Exists("out.pdf"),"cancelled preview");
		Preview(true,1);
		Require(File.Exists("out.pdf") && Hash("sample.pdf")==original,"independent writeback");
		if(!Directory.Exists("OCR"))foreach(var ext in new[]{".xml",".txt",".pdf"}) {
			SimulateDiskFull(ext,false);
			SimulateDiskFull(ext,true);
		}
		engine.SelectedIndex=2;
		lang.SelectedValue=1041;
		Require(!recognize.IsEnabled,"unsupported language");
		lang.SelectedValue=1033;
		nav.SelectedIndex=4;
		nav.SelectedIndex=2;
		Require(engine.SelectedIndex==2 && source.Text==Path.GetFullPath("sample.pdf"),"navigation");
		if(Directory.Exists("OCR")) {
			Require(recognize.IsEnabled,hint.Text);
			var component=Path.GetFullPath(@"OCR\RapidOCR\1");
			result.Text="removed.xml";
			Directory.Move(component,"disabled");
			try {
				var failed=Execute("removed package",false,0,delegate{Command("_Action");});
				Require(failed.Contains("失败") && failed.Contains("未找到 RapidOCR") && !File.Exists("removed.xml") && engine.SelectedIndex==2,"unexpected engine switch");
				Page.GetType().GetMethod("Detect_Click",Instance).Invoke(Page,new object[]{null,null});
				Pump(delegate{return !hint.Text.Contains("正在检查");});
				Require(!recognize.IsEnabled && hint.Text.Contains("未找到"),hint.Text);
				result.Text="existing.xml";
				target.Text="disabled-out.pdf";
				Preview(true,1);
				Require(File.Exists("disabled-out.pdf"),"XML after removal");
			}
			finally { Directory.Move("disabled",component); }
			Page.GetType().GetMethod("Detect_Click",Instance).Invoke(Page,new object[]{null,null});
			Pump(delegate{return !hint.Text.Contains("正在检查");});
			Require(recognize.IsEnabled && engine.SelectedIndex==2,"restore");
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
			File.Copy("existing.xml","second.xml");
			LockedSecond("sample.xml","second.xml",delegate {
				CheckProgress(Execute("locked XML",false,6,delegate{Command("_Action");}),1);
			});
			Require(XElement.Load("sample.xml").Descendants("内容").Any(),"first XML");
			var log=Execute("rapid batch retry",false,6,delegate{Command("_Action");});
			CheckProgress(log,2);
			var xml=new[]{"sample.xml","second.xml"};
			foreach(var path in xml) Require(XElement.Load(path).Descendants("内容").Any() && Hash(path)!=Hash("existing.xml"),path);
			var hashes=xml.Select(Hash).ToArray();
			target.Text=Directory.GetCurrentDirectory()+"\\<源文件名>-out.pdf";
			File.Copy("second.pdf","second-out.pdf");
			LockedSecond("sample-out.pdf","second-out.pdf",delegate{Preview(true,2,6,true);});
			using(var pdf=new PdfReader("sample-out.pdf")) Require(pdf.NumberOfPages==1 && !pdf.IsRebuilt(),"first PDF");
			Preview(true,2,6);
			Require(((TextBlock)Shell.FindName("_TotalCount")).Text=="2/2","retry count");
			foreach(var path in new[]{"sample-out.pdf","second-out.pdf"})
				using(var pdf=new PdfReader(path)) Require(pdf.NumberOfPages==1 && !pdf.IsRebuilt() && Hash(path)!=original,path);
			Require(files.All(path=>Hash(path)==original) && hashes.SequenceEqual(xml.Select(Hash))
				&& !Directory.GetDirectories(".",".ocr-*").Any(),"inputs or staging");
			Page.Reload();
			Require((int)lang.SelectedValue==1033 && engine.SelectedIndex==0,"session and language");
		}
		else Require(!recognize.IsEnabled && hint.Text.Contains("未找到"),hint.Text);
		typeof(OcrPage).GetMethod("PDFPatcher.Functions.IResettableControl.Reset",Instance).Invoke(Page,null);
		Require((int)lang.SelectedValue==2052 && engine.SelectedIndex==0,"reset");
		Console.WriteLine("PASS WPF OCR, component="+Directory.Exists("OCR"));
	}
	static void CloseDuringOcr() {
		((ListBox)Shell.FindName("_Navigation")).SelectedIndex=2;
		Page=(OcrPage)((ContentControl)Shell.FindName("_ContentHost")).Content;
		Control<FilePickerBox>("_Source").Text=Path.GetFullPath("sample.pdf");
		Control<ComboBox>("_Result").Text=Path.GetFullPath(CloseMode+".xml");
		Control<ComboBox>("_Engine").SelectedIndex=2;
		Control<ComboBox>("_Language").SelectedValue=2052;
		Pump(delegate{return Control<Button>("_Recognize").IsEnabled;});
		Command("_Action");
		var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
		timer.Tick+=delegate {
			timer.Stop();
			Shell.Close();
		};
		timer.Start();
	}
	[STAThread]
	static int Main(string[] args) {
		if(args.Length>0)CloseMode=args[0];
		Console.OutputEncoding=System.Text.Encoding.UTF8;
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new OcrPageTests();
				Shell=app.MainWindow;
				_Runner=Shell.GetType().GetField("_Runner",Instance).GetValue(Shell);
				if(CloseMode=="engines") SimulateEngines();
				else if(CloseMode!=null) {CloseDuringOcr();return;}
				else Test();
				Shell.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		int code=app.Run();
		if(code==0 && CloseMode!=null && CloseMode!="engines") {
			Require(Asked && File.Exists(CloseMode+".xml")== (CloseMode=="wait")
				&& !Directory.GetDirectories(".",".ocr-*").Any(),"close during OCR: "+CloseMode);
			Console.WriteLine("PASS close during OCR "+CloseMode);
		}
		return code;
	}
}
