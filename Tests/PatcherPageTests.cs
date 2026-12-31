using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Views.Controls;
using PDFPatcher.Views.Pages;
using iTextSharp.text.pdf;

class PatcherPageTests : ExtractPageTests, IDialogService {
	static Window Shell;
	static PatcherPage Page;
	static DataGrid Grid;
	static bool? InPlace;
	static Action OnConfirm;
	static int Questions;
	static string CloseMode;
	static readonly System.Threading.ManualResetEvent CloseAsked=new System.Threading.ManualResetEvent(false);
	static PatcherOptions Settings {
		get { return (PatcherOptions)typeof(App).Assembly.GetType("PDFPatcher.AppContext").GetProperty("Patcher").GetValue(null,null); }
	}
	bool IDialogService.ConfirmYesNo(string message) {
		Require(message.Contains("默认") || message.Contains("还原修改设置"),message);
		return true;
	}
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		if(message.StartsWith("是否覆盖目标文件？"))return base.ConfirmYesNoCancel(message);
		if(CloseMode!=null && message.Contains("任务尚未结束")) {
			CloseAsked.Set();
			return CloseMode=="wait";
		}
		Require(message.Contains("原始 PDF"),message);
		Questions++;
		if(OnConfirm!=null)OnConfirm();
		return InPlace;
	}
	static void Click(object button) {
		((Button)button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
	}
	static void Add(params string[] paths) {
		Page.GetType().GetMethod("AddFiles",Instance).Invoke(Page,new object[]{paths,null});
		var deadline=DateTime.UtcNow.AddSeconds(10);
		do {
			Shell.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
			Require(DateTime.UtcNow<deadline,"timeout");
		} while(!Page.IsEnabled);
		Require(Grid.Items.Count==paths.Length,"row count");
	}
	static void Edit(Action<Window> edit,bool accept) {
		bool shown=false;
		Exception error=null;
		Shell.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Application.Current.Windows.Cast<Window>().SingleOrDefault(x=>x.Title=="修改 PDF 文档设置");
			if(w==null)return;
			try {
				shown=true;
				edit(w);
				if(accept) Click(w.FindName("_Accept"));
			}
			catch(Exception ex) { error=ex; }
			finally { if(w.IsVisible) w.Close(); }
		}));
		_Error=null;
		Click(Page.FindName("_Options"));
		if(error!=null) throw error;
		Require(shown && _Error==null,"settings");
	}
	static string Run(string name,string target,string state,int value,int reply=0) {
		((FilePickerBox)Page.FindName("_Target")).SetCurrentValue(FilePickerBox.TextProperty,target);
		string log=Execute(name,false,reply,delegate{
			Shell.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Shell,new object[]{"_Action"});
			Require((bool)_Runner.GetType().GetProperty("IsBusy").GetValue(_Runner,null),"start");
			Click(Page.FindName("_Apply"));
		});
		Require(log.Contains(state+"：") && !log.Contains(".pdfpatcher-"),name+" "+log);
		var total=(ProgressBar)Shell.FindName("_TotalProgress");
		Require(total.Maximum==Grid.Items.Count && total.Value==value,"progress "+log);
		return log;
	}
	static void Verify(string file,int pages,string author,bool bookmarks=false) {
		using(var pdf=new PdfReader(file)) {
			Require(!pdf.IsRebuilt() && pdf.NumberOfPages==pages && pdf.Info["Author"]==author,"verify "+file);
			Require((pdf.Catalog.Get(PdfName.OUTLINES)!=null)==bookmarks,"bookmarks "+file);
			for(int i=1;i<=pages;i++)pdf.GetPageContent(i);
		}
	}
	static void CheckFonts(Window settings) {
		Exception error=null;
		settings.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var fonts=Application.Current.Windows.Cast<Window>().Single(w=>w.Title=="列出文档字体");
			try {
				Require(fonts.Owner==settings,"font owner");
				bool nested=false;
				fonts.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
					var app=fonts.OwnedWindows.Cast<Window>().Single();
					nested=app.GetType().Name=="AppOptionsDialog";
					app.Close();
				}));
				Click(fonts.FindName("_Config"));
				Require(nested && fonts.IsVisible,"font config owner and cancel");
				((TextBox)fonts.FindName("_Range")).Text="1-3";
				var scan=(Button)fonts.FindName("_Scan");
				Click(scan);
				var until=DateTime.UtcNow.AddSeconds(8);
				while(!scan.IsEnabled) {
					fonts.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
					Require(DateTime.UtcNow<until,"font scan");
				}
				var list=(DataGrid)fonts.FindName("_List");
				Require(list.Items.Count>0,"missing font");
				list.SelectAll();
				Click(fonts.FindName("_Add"));
			}
			catch(Exception ex) { error=ex; }
			finally { if(fonts.IsVisible)fonts.Close(); }
		}));
		Click(settings.FindName("_ListFonts"));
		if(error!=null)throw error;
		Require(((PatcherOptions)settings.DataContext).FontSubstitutions.Count>0,"font import");
		((CheckBox)settings.FindName("_Substitute")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		var grid=(DataGrid)settings.FindName("_Fonts");
		grid.SelectedIndex=0;
		var font=(FontSubstitution)grid.SelectedItem;
		foreach(bool apply in new[]{true,false}) {
			settings.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
				var w=settings.OwnedWindows.Cast<Window>().Single();
				try {
					var original=(TextBox)w.FindName("_Original");
					var replacement=(TextBox)w.FindName("_Substitute");
					if(apply) {
						original.Text="甲乙丙";
						replacement.Text="ABC";
						original.Select(1,2);
						Require(replacement.SelectedText=="BC","aligned selection");
						Click(w.FindName("_Accept"));
					}
					else {
						Require(original.Text=="甲乙丙" && replacement.Text=="ABC","reopen characters");
						replacement.Clear();
						original.Select(2,1);
						Require(replacement.SelectionLength==0,"short replacement");
					}
				}
				catch(Exception ex) { error=ex; }
				finally { if(w.IsVisible)w.Close(); }
			}));
			Click(settings.FindName("_Characters"));
			if(error!=null)throw error;
			Require(font.OriginalCharacters=="甲乙丙" && font.SubstituteCharacters=="ABC","character edit/cancel");
		}
	}
	static void CloseDuringPatch() {
		((ListBox)Shell.FindName("_Navigation")).SelectedIndex=0;
		Page=(PatcherPage)((ContentControl)Shell.FindName("_ContentHost")).Content;
		Grid=(DataGrid)Page.FindName("_Files");
		Require(Settings.RemoveBookmarks && Settings.MetaData.Author=="Saved" && Settings.PageSettings.Single().Rotation==90
			&& Settings.FontSubstitutions.Single().Substitution=="Arial","options restart");
		Click(Shell.FindName("_ResetPageButton"));
		Settings.RemoveBookmarks=true;
		var file=Sample(CloseMode+".pdf","Before",12);
		Add(file);
		InPlace=true;
		OnConfirm=delegate {
			Shell.Dispatcher.BeginInvoke(new Action(Shell.Close));
			Require(CloseAsked.WaitOne(6000),"close prompt");
		};
		((FilePickerBox)Page.FindName("_Target")).SetCurrentValue(FilePickerBox.TextProperty,file);
		Click(Page.FindName("_Apply"));
	}
	static void Test() {
		var a=Sample("A.pdf","B",12);
		var b=Sample("B.pdf","C",2);
		var ha=Hash(a);
		var hb=Hash(b);
		File.Copy(a,"original.pdf");
		((ListBox)Shell.FindName("_Navigation")).SelectedIndex=0;
		Page=(PatcherPage)((ContentControl)Shell.FindName("_ContentHost")).Content;
		Grid=(DataGrid)Page.FindName("_Files");
		Require(Grid.Items.Count==0 && ((Button)Page.FindName("_Apply")).IsDefault,"initial");
		Add(a);
		var width=Shell.Width;
		var height=Shell.Height;
		Shell.Width=Shell.MinWidth;
		Shell.Height=Shell.MinHeight;
		Shell.UpdateLayout();
		foreach(var name in new[]{"_Options","_Choice","_Apply","_Target"}) {
			var element=(FrameworkElement)Page.FindName(name);
			var point=element.TranslatePoint(new Point(),Page);
			Require(element.IsVisible && element.ActualWidth>0 && point.X>=0 && point.Y>=0
				&& point.X+element.ActualWidth<=Page.ActualWidth+1 && point.Y+element.ActualHeight<=Page.ActualHeight+1,name+" clipped");
		}
		Shell.Width=width;
		Shell.Height=height;
		Edit(delegate(Window w) {
			var tabs=(TabControl)w.FindName("_Tabs");
			Require(tabs.Items.Count==8,"tabs");
			for(int i=0;i<8;i++){
				tabs.SelectedIndex=i;
				w.UpdateLayout();
				var tab=(TabItem)tabs.Items[i];
				var origin=tab.TranslatePoint(new Point(),w);
				Require(tab.IsVisible && origin.X>=0 && origin.X+tab.ActualWidth<w.ActualWidth,"tab "+i);
			}
			tabs.SelectedIndex=2;
			w.UpdateLayout();
			((CheckBox)w.FindName("_RemoveBookmarks")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		},true);
		Require(Settings.RemoveBookmarks,"settings applied");
		Edit(delegate(Window w){
			Require(((CheckBox)w.FindName("_RemoveBookmarks")).IsChecked==true,"reopen");
			Click(w.FindName("_Reset"));
			Require(!((PatcherOptions)w.DataContext).RemoveBookmarks,"reset copy");
			((TabControl)w.FindName("_Tabs")).SelectedIndex=7;
			w.UpdateLayout();
			CheckFonts(w);
		},false);
		Require(Settings.RemoveBookmarks && Settings.FontSubstitutions.Count==0,"cancel must not apply");
		Run("S05","out/single","成功",1);
		Verify("out/single.pdf",12,"B");
		using(var pdf=new PdfReader("out/single.pdf"))
		using(var source=new PdfReader(a))for(int i=1;i<=12;i++)Require(pdf.GetPageContent(i).SequenceEqual(source.GetPageContent(i)),"S05 content");
		Verify(a,12,"B",true);
		File.WriteAllText("old.pdf","keep");
		Run("skip","old.pdf","全部跳过",1,7);
		Run("cancel","old.pdf","已取消",0,2);
		using(File.Open("old.pdf",FileMode.Open,FileAccess.Read,FileShare.Read))
			Run("locked","old.pdf","失败",0,6);
		Require(File.ReadAllText("old.pdf")=="keep","old target");
		Run("retry","old.pdf","成功",1,6);
		Verify("old.pdf",12,"B");
		Add(a,b);
		var root=Directory.GetCurrentDirectory()+"\\";
		Run("cross",root+"<作者>.pdf","失败",0);
		Require(!File.Exists("C.pdf") && Hash(a)==ha && Hash(b)==hb && Questions==0,"cross");
		Settings.MetaData.SpecifyMetaData=true;
		Settings.MetaData.Author="duplicate";
		Run("duplicate","dup/<作者>.pdf","失败",0);
		Require(!Directory.Exists("dup"),"directory created");
		Settings.MetaData.SpecifyMetaData=false;
		Run("batch","batch/<源文件名>-<页数>.pdf","成功",2);
		Verify("batch/A-12.pdf",12,"B");
		Verify("batch/B-2.pdf",2,"C");
		Directory.CreateDirectory("locked");
		File.WriteAllText("locked/B.pdf","keep");
		using(File.Open("locked/B.pdf",FileMode.Open,FileAccess.Read,FileShare.Read))
			Run("partial batch","locked/other.pdf","部分失败",1,6);
		Verify("locked/A.pdf",12,"B");
		Require(File.ReadAllText("locked/B.pdf")=="keep","partial");
		File.WriteAllText("B.xml","<bad");
		Run("bad second XML","bad/<源文件名>.pdf","失败",0);
		Require(!Directory.Exists("bad"),"partial bad input");
		var doc=new PdfInfoXmlDocument();
		doc.InfoNode.Author="FromXML";
		doc.Save("B.xml");
		File.WriteAllText("B.txt","unrelated");
		var x=Hash("B.xml");
		Run("sidecar macro","meta/<作者>.pdf","成功",2);
		Verify("meta/FromXML.pdf",2,"FromXML");
		Require(Hash("B.xml")==x && File.ReadAllText("B.txt")=="unrelated","sidecar changed");
		File.WriteAllText("B.xml","<PDF信息><识别结果 页码=\"1\"/></PDF信息>");
		Require(Run("OCR XML","unsafe/<源文件名>.pdf","失败",0).Contains("识别结果"),"wrong XML type");
		File.Delete("B.xml");
		File.WriteAllText("B.txt","#版本=0.3.3\r\n#识别页码=1\r\ntext",System.Text.Encoding.Default);
		Require(Run("OCR TXT","unsafe/<源文件名>.pdf","失败",0).Contains("识别结果"),"wrong TXT type");
		File.WriteAllText("B.txt","#版本=0.3.3\r\n#缩进标记=\r\ntext",System.Text.Encoding.Default);
		Run("empty indent","unsafe/<源文件名>.pdf","失败",0);
		Require(!Directory.Exists("unsafe"),"invalid sidecar wrote result");
		File.WriteAllText("B.txt","#版本=0.3.3\r\n#作者=FromText\r\nHeading 1",System.Text.Encoding.Default);
		Run("simple bookmarks","text/<作者>.pdf","成功",2);
		Verify("text/FromText.pdf",2,"FromText");
		((CheckBox)Page.FindName("_Choice")).SetCurrentValue(CheckBox.IsCheckedProperty,false);
		Run("ignore sidecar","ignore/<作者>.pdf","成功",2);
		Verify("ignore/C.pdf",2,"C");
		Require(Hash(a)==ha && Hash(b)==hb,"batch sources");
		Page.GetType().GetMethod("SortNames",Instance).Invoke(Page,new object[]{true,true});
		var item=Grid.Items[0];
		Require((string)item.GetType().GetProperty("FileName").GetValue(item,null)=="B.pdf","descending sort");
		((GeneralInfo)item.GetType().GetProperty("DocInfo").GetValue(item,null)).Author="Edited";
		var sorted=Run("display order and edited metadata","edited/<作者>.pdf","成功",2);
		Require(sorted.Contains("Edited.pdf") && sorted.IndexOf("Edited.pdf",StringComparison.Ordinal)<sorted.IndexOf("edited\\B.pdf",StringComparison.Ordinal),"sorted output "+sorted);
		Verify("edited/Edited.pdf",2,"Edited");
		Add(a,b);
		Page.GetType().GetMethod("SortNames",Instance).Invoke(Page,new object[]{true,false});
		Click(Shell.FindName("_ResetPageButton"));
		Require(!Settings.RemoveBookmarks && Grid.Items.Count==2,"reset page");
		File.WriteAllText("A.xml","<PDF信息 程序版本=\"0.3.3\"><文档信息 作者=\"X\"/></PDF信息>");
		File.WriteAllText("guard.pdf","keep");
		Require(Run("block accidental bookmark deletion","guard/<源文件名>.pdf","失败",0).Contains("书签意外丢失"),"bookmark loss");
		Require(!File.Exists("guard/A.pdf"),"lost bookmarks");
		File.Delete("A.xml");
		Add(a);
		Settings.UnifiedPageSettings.Margins.Left=-1000;
		Run("reversed page bounds","guard.pdf","失败",0,6);
		Require(File.ReadAllText("guard.pdf")=="keep","invalid page replaced target");
		Click(Shell.FindName("_ResetPageButton"));
		Add(Sample("form.pdf","Form",3));
		Run("form","out/form.pdf","成功",1);
		using(var pdf=new PdfReader("out/form.pdf"))for(int i=1;i<=3;i++) Require(pdf.AcroFields.GetField("Entry"+i)=="Value"+i,"form");
		Add(b);
		Run("image","out/image.pdf","成功",1);
		Add(a);
		Run("preserved bookmarks","out/bookmarks.pdf","成功",1);
		Verify("out/bookmarks.pdf",12,"B",true);
		Edit(delegate(Window w) {
			var paper=(ComboBox)w.FindName("_Paper");
			paper.SelectedItem=paper.Items.Cast<PaperSize>().First(p=>p.PaperName.StartsWith("A5 "));
			((ComboBox)w.FindName("_View")).SelectedIndex=1;
			((CheckBox)w.FindName("_Sync")).IsChecked=true;
			var margin=w.FindName("_Top");
			margin.GetType().GetProperty("Value").SetValue(margin,0.5d,null);
		},true);
		Run("paper and margins","out/paper.pdf","成功",1);
		using(var pdf=new PdfReader("out/paper.pdf")) {
			var box=pdf.GetCropBox(1);
			Require(Math.Abs(box.Width-15.8*72/2.54)<0.1 && Math.Abs(box.Height-22*72/2.54)<0.1
				&& pdf.Catalog.Contains(PdfName.PAGELAYOUT),"paper, margins or layout "+box);
		}
		Click(Shell.FindName("_ResetPageButton"));
		Edit(delegate(Window w){
			var settings=(PatcherOptions)w.DataContext;
			settings.PageSettings.Add(new PageBoxSettings{PageRanges="2",Rotation=90});
			((System.Collections.IList)((DataGrid)w.FindName("_Labels")).ItemsSource).Add(new PageLabel{PageNumber=1,StartPage=1,Prefix="S",Style="数字"});
			settings.MetaData.SpecifyMetaData=true;
			settings.MetaData.Author="New <源文件名>";
		},true);
		Run("rotate and metadata","options/<作者>.pdf","成功",1);
		Verify("options/New A.pdf",12,"New A",true);
		using(var pdf=new PdfReader("options/New A.pdf"))Require(pdf.GetPageRotation(1)==0 && pdf.GetPageRotation(2)==90 && pdf.Catalog.Contains(PdfName.PAGELABELS),"rotation and labels");
		Settings.PageSettings[0].PageRanges="invalid";
		Run("invalid range","range.pdf","失败",0);
		Require(!File.Exists("range.pdf"),"range fallback");
		Click(Shell.FindName("_ResetPageButton"));
		Add(a,a);
		Run("repeated in-place source",root+"<源文件名>.pdf","失败",0);
		Require(Questions==0 && Hash(a)==ha,"repeated in-place confirmation");
		Add(a);
		Settings.RemoveBookmarks=true;
		File.WriteAllText("A.tmp","unrelated");
		InPlace=false;
		Run("in-place skip",a,"全部跳过",1);
		InPlace=null;
		Run("in-place cancel",a,"已取消",0);
		InPlace=true;
		using(File.Open(a,FileMode.Open,FileAccess.Read,FileShare.Read))
			Run("in-place locked",a,"失败",0);
		Require(Hash(a)==ha && Questions==3,"in-place protection");
		OnConfirm=delegate{File.AppendAllText(a,"\n");};
		Run("changed after confirmation",a,"失败",0);
		OnConfirm=null;
		Verify(a,12,"B",true);
		Run("in-place accepted",a,"成功",1);
		Verify(a,12,"B");
		Require(Hash(b)==hb && Questions==5 && File.ReadAllText("A.tmp")=="unrelated","in-place sentinel");
		Edit(delegate(Window w) {
			var s=(PatcherOptions)w.DataContext;
			s.MetaData.Author="Saved";
			s.PageSettings.Add(new PageBoxSettings{PageRanges="2",Rotation=90});
			s.FontSubstitutions.Add(new FontSubstitution{OriginalFont="Original",Substitution="Arial"});
		},true);
		Console.WriteLine("PASS patch page, options, S05, batch protection, progress and in-place save");
	}
	[STAThread]
	static int Main(string[] args) {
		if(args.Length>0)CloseMode=args[0];
		Console.OutputEncoding=System.Text.Encoding.UTF8;
		var app=new App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new PatcherPageTests();
				Shell=app.MainWindow;
				_Runner=Shell.GetType().GetField("_Runner",Instance).GetValue(Shell);
				if(CloseMode!=null) { CloseDuringPatch();return; }
				Test();
				Shell.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex);app.Shutdown(1); }
		}));
		int code=app.Run();
		if(code==0 && CloseMode!=null) {
			Require(CloseAsked.WaitOne(0) && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"close");
			Verify(CloseMode+".pdf",12,"Before",CloseMode=="cancel");
			Console.WriteLine("PASS config restart, close during patch "+CloseMode);
		}
		return code;
	}
}
