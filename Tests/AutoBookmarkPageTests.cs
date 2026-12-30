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
using PDFPatcher.Views.Pages;
using PDFPatcher.Views.Controls;
using C=PDFPatcher.Model.AutoBookmarkCondition;
using Rule=PDFPatcher.AutoBookmarkOptions.LevelAdjustmentOption;

class AutoBookmarkPageTests : ExtractPageTests, IDialogService {
	static Window Shell;
	static AutoBookmarkPage Page;
	static string Mode;
	static bool Asked;
	static bool? Wait;
	static AutoBookmarkOptions Options {
		get { return (AutoBookmarkOptions)Page.DataContext.GetType().GetProperty("Options").GetValue(Page.DataContext,null); }
	}
	static System.Collections.IList Rows(string name) {
		return (System.Collections.IList)((DataGrid)Page.FindName(name)).ItemsSource;
	}
	static void Click(object b) { ((Button)b).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
	static void Call(string method) { Page.GetType().GetMethod(method,Instance).Invoke(Page,new object[]{null,null}); }
	static void Select(params string[] files) {
		var box=(FilePickerBox)Page.FindName("_Source");
		box.GetType().GetMethod("SelectFiles",Instance).Invoke(box,new object[]{files});
	}
	static void Target(string path) { ((ComboBox)Page.FindName("_Target")).Text=path; }
	static void Size(double size) {
		var box=Page.FindName("_Size");
		box.GetType().GetProperty("Value").SetValue(box,size,null);
	}
	bool IDialogService.ConfirmYesNo(string message) { return true; }
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		Require(message.Contains("任务尚未结束"),message);
		Asked=true;
		return Wait;
	}
	static PdfInfoXmlDocument Read(string file) {
		var doc=new PdfInfoXmlDocument();
		if(file.EndsWith(".txt")) {
			var type=typeof(App).Assembly.GetType("PDFPatcher.Processor.OutlineManager");
			type.GetMethod("ImportSimpleBookmarks",BindingFlags.NonPublic|BindingFlags.Static,null,
				new[]{typeof(string),typeof(PdfInfoXmlDocument)},null).Invoke(null,new object[]{file,doc});
		}
		else doc.Load(file);
		return doc;
	}
	static void Run(string name,string file,string status="成功",int count=1,int answer=0) {
		Target(file);
		var log=Execute(name,false,answer,delegate {
			Click(Page.FindName("_Generate"));
			Require((bool)_Runner.GetType().GetProperty("IsBusy").GetValue(_Runner,null),"not started");
			Click(Page.FindName("_Generate"));
		});
		var state=((TextBlock)Shell.FindName("_StatusText")).Text;
		var total=(ProgressBar)Shell.FindName("_TotalProgress");
		var progress=(ProgressBar)Shell.FindName("_Progress");
		Require(state.StartsWith(status+"：") && total.Value==count && total.Maximum==((FilePickerBox)Page.FindName("_Source")).Files.Length
			&& !log.Contains(".ocr-"),name+" "+state+" "+log);
		if(status=="成功")Require(progress.Value==progress.Maximum,"page progress "+name);
		Require(!Directory.GetDirectories(".",".ocr-*",SearchOption.AllDirectories).Any(),"staging");
		if(status.EndsWith("失败") && count==0) Require(!log.Contains("成功导出") && !log.Contains("已完成导出"),"false success");
	}
	static void Compare(string file) {
		var before=Read("baseline/"+file);
		var after=Read(file);
		Require(before.DocumentElement.InnerXml==after.DocumentElement.InnerXml,"baseline "+file+" "+after.OuterXml);
	}
	static void Modal(string method,Action<Window> action) {
		Exception failure=null;
		bool shown=false;
		Shell.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Shell.OwnedWindows.Cast<Window>().FirstOrDefault(x=>x.IsVisible);
			if(w==null)return;
			shown=true;
			try { action(w); }
			catch(Exception ex) {failure=ex;}
			finally {if(w.IsVisible)w.Close();}
		}));
		_Error=null;
		Call(method);
		if(failure!=null)throw failure;
		Require(shown && _Error==null,"modal "+method);
	}
	static void Test() {
		var a=Path.GetFullPath("标题 A.pdf");
		var b=Sample("B.pdf","B",2);
		var ha=Hash(a);
		var hb=Hash(b);
		Shell.Width=820;
		Shell.Height=480;
		var tabs=(TabControl)Page.FindName("_Tabs");
		for(int i=0;i<4;i++){
			tabs.SelectedIndex=i;
			Shell.UpdateLayout();
			var tab=(TabItem)tabs.Items[i];
			Require(tab.IsVisible && tab.TranslatePoint(new Point(),Shell).X+tab.ActualWidth<=Shell.ActualWidth,"tab "+i);
		}
		Select(a);
		Options.CreateBookmarkForFirstPage=false;
		Options.ExportTextCoordinates=true;
		Run("baseline 13","default");
		Compare("default.xml");
		Size(20);
		Run("baseline 20","high.xml");
		Compare("high.xml");
		Call("History_Opened");
		Require(((ComboBox)Page.FindName("_Target")).Items.Contains("high.xml"),"history");
		Require(Read("baseline/high.xml").BookmarkRoot.OuterXml==Read("baseline/first-line.xml").BookmarkRoot.OuterXml,"legacy first line");
		Size(13);
		Options.IgnoreNumericTitle=true;
		tabs.SelectedIndex=1;
		Page.UpdateLayout();
		Call("AddPattern_Click");
		var pattern=(MatchPattern)Rows("_Patterns")[0];
		pattern.Text="^Hidd";
		pattern.UseRegularExpression=true;
		Rows("_Rules").Add(new Rule{Condition=new C.TextSizeCondition{MinSize=16,MaxSize=16}});
		Run("baseline regex number size","filter.xml");
		Compare("filter.xml");
		Run("simple text","book.txt");
		var txt=Read("book.txt");
		Require(txt.Bookmarks.Count==2 && ((BookmarkElement)txt.Bookmarks[1]).Page==5 &&
			((BookmarkElement)txt.Bookmarks[0]).Title=="Chapter" && ((BookmarkElement)txt.Bookmarks[0].FirstChild).Title=="Section"
			&& ((BookmarkElement)txt.Bookmarks[0].FirstChild).Page==2 && txt.PdfDocumentPath==a,"simple text");
		string old=Hash("book.txt");
		Run("skip","book.txt","全部跳过",1,7);
		Run("cancel","book.txt","已取消",0,2);
		using(File.Open("book.txt",FileMode.Open,FileAccess.Read,FileShare.Read)) Run("locked","book.txt","失败",0,6);
		Require(Hash("book.txt")==old,"overwrite protection");
		Run("retry","book.txt","成功",1,6);
		Run("source protection",a,"失败",0);
		Size(999);
		Run("no matches","book.txt","失败",0,6);
		Require(Hash("book.txt")==old,"empty replaced output");
		Size(13);
		((MatchPattern)Rows("_Patterns")[0]).Text="[";
		Run("invalid regex","bad.xml","失败",0);
		Rows("_Patterns").Clear();
		Rows("_Rules").Clear();
		Options.IgnoreNumericTitle=false;
		Options.AutoHierarchicalArrangement=false;
		var range=(TextBox)Page.FindName("_Range");
		range.Text="2,5";
		Run("range flat","flat.xml");
		Require(Read("flat.xml").Bookmarks.Count==2,"flat");
		range.Text="3-1";
		Run("descending","bad.xml","失败",0);
		Select(a,b);
		range.Text="1-3";
		Run("invalid second","bad/test.xml","失败",0);
		Require(!Directory.Exists("bad"),"wrote before validation");
		range.Text="";
		Options.CreateBookmarkForFirstPage=true;
		Select(a,a);
		Run("duplicate","bad/test.xml","失败",0);
		Select(a,b);
		Directory.CreateDirectory("out");
		File.WriteAllText("out/B.xml","old");
		using(File.Open("out/B.xml",FileMode.Open,FileAccess.Read,FileShare.Read)) Run("partial","out/test.xml","部分失败",1,6);
		Require(File.ReadAllText("out/B.xml")=="old" && Read("out/标题 A.xml").Bookmarks.Count>0,"partial outputs");
		Run("batch retry","out/test.xml","成功",2,6);
		Run("batch text","out/test.txt","成功",2);
		Require(((BookmarkElement)Read("out/B.txt").Bookmarks[0]).Title=="B","first page");
		Select(a);
		File.WriteAllText("forbidden.xml","<!DOCTYPE PDF信息 [<!ENTITY x 'unsafe'>]><PDF信息>&x;</PDF信息>");
		Target("forbidden.xml");
		Call("Import_Click");
		Require(_Error!=null && Rows("_Rules").Count==0,"DTD");
		foreach(var stem in new[]{"#缩进标记=","Trailing-"}) {
			File.Copy(b,stem+".pdf");
			Select(Path.GetFullPath(stem+".pdf"));
			Run("unsafe text "+stem,"book.txt","失败",0,6);
			Require(Hash("book.txt")==old,"lossy text replaced target");
			Run("XML fallback "+stem,stem+".xml");
			Require(((BookmarkElement)Read(stem+".xml").Bookmarks[0]).Title==stem,"XML title");
		}
		Click(Shell.FindName("_ResetPageButton"));
		Require(Options.AutoHierarchicalArrangement && Rows("_Rules").Count==0,"reset");
		Select(a);
		Target("default.xml");
		tabs.SelectedIndex=2;
		Modal("Import_Click",delegate(Window w) {
			var fonts=(DataGrid)w.FindName("_Fonts");
			Require(fonts.Items.Count>=3,"font rows");
			fonts.SelectedIndex=0;
			w.GetType().GetMethod("Ok_Click",Instance).Invoke(w,new object[]{null,null});
		});
		Require(((Rule)Rows("_Rules")[0]).Condition is C.MultiCondition,"font group");
		((DataGrid)Page.FindName("_Rules")).SelectedIndex=0;
		Modal("Edit_Click",delegate(Window w) {((Rule)w.DataContext).AdjustmentLevel=99;});
		Require(((Rule)Rows("_Rules")[0]).AdjustmentLevel==0,"cancel rule");
		Rows("_Rules").Clear();
		Options.CreateBookmarkForFirstPage=false;
		var condition=new C.MultiCondition();
		condition.Conditions.Add(new C.FontNameCondition{FontName="Helvetica",MatchFullName=true});
		condition.Conditions.Add(new C.TextSizeCondition{MinSize=18,MaxSize=18});
		condition.Conditions.Add(new C.TextPositionCondition{Position=1,MinValue=0,MaxValue=842});
		condition.Conditions.Add(new C.PageRangeCondition{PageRange="2-4"});
		condition.Conditions.Add(new C.TextCondition{Pattern=new MatchPattern("Section",true,true,false)});
		Rows("_Rules").Add(new Rule{Condition=condition,FilterBeforeMergeTitle=true});
		Run("five matching conditions","combined.xml");
		var combined=Read("combined.xml");
		Require(combined.GetElementsByTagName("书签").Count==5 && combined.SelectSingleNode("//书签[@文本='Section']")==null,"five conditions");
		Rows("_Rules").Clear();
		Rows("_Rules").Add(new Rule{Condition=new C.TextPositionCondition{Position=1,MinValue=100,MaxValue=100}});
		Run("empty coordinate interval","bad.xml","失败",0);
		Rows("_Rules").Clear();
		Modal("Add_Click",delegate(Window w) {
			for(int i=0;i<5;i++){
				((ComboBox)w.FindName("_Kind")).SelectedIndex=i;
				w.GetType().GetMethod("Add_Click",Instance).Invoke(w,new object[]{null,null});
			}
			w.UpdateLayout();
			var rows=((StackPanel)w.FindName("_Conditions")).Children;
			((C.PageRangeCondition)((DockPanel)rows[3]).DataContext).PageRange="1-6";
			((Rule)w.DataContext).FilterBeforeMergeTitle=true;
			w.GetType().GetMethod("Ok_Click",Instance).Invoke(w,new object[]{null,null});
		});
		Call("Copy_Click");
		Call("Paste_Click");
		Require(Rows("_Rules").Count==2 && ((Rule)Rows("_Rules")[1]).FilterBeforeMergeTitle,"paste");
		Rows("_Rules").RemoveAt(1);
		Rows("_Patterns").Add(new MatchPattern("Hidden",true,true,false));
		Run("group and config","group.xml");
		var nav=(ListBox)Shell.FindName("_Navigation");
		nav.SelectedIndex=8;
		var host=((ContentControl)Shell.FindName("_ContentHost")).Content;
		var editor=host.GetType().GetProperty("Page",Instance).GetValue(host,null);
		var controller=editor.GetType().GetField("_controller",Instance).GetValue(editor);
		var load=controller.GetType().GetMethod("LoadDocument",Instance);
		foreach(var file in new[]{"filter.xml","book.txt"}) {
			var hash=Hash(file);
			nav.SelectedIndex=8;
			load.Invoke(controller,new object[]{Path.GetFullPath(file),false});
			Require((string)editor.GetType().GetProperty("DocumentPath").GetValue(editor,null)==Path.GetFullPath(file),"editor "+file);
			nav.SelectedIndex=3;
			Run("open editor "+file,file,"失败",0);
			Require(Hash(file)==hash,"open file changed");
		}
		Require(Hash(a)==ha && Hash(b)==hb,"sources changed");
	}
	[STAThread]
	static int Main(string[] args) {
		Mode=args.FirstOrDefault();
		var app=new App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new AutoBookmarkPageTests();
				Shell=app.MainWindow;
				_Runner=Shell.GetType().GetField("_Runner",Instance).GetValue(Shell);
				((ListBox)Shell.FindName("_Navigation")).SelectedIndex=3;
				Page=(AutoBookmarkPage)((ContentControl)Shell.FindName("_ContentHost")).Content;
				if(Mode==null)Test();
				else {
					Require(Rows("_Rules").Count==1 && ((Rule)Rows("_Rules")[0]).FilterBeforeMergeTitle &&
						((C.MultiCondition)((Rule)Rows("_Rules")[0]).Condition).Conditions.Count==5 && Rows("_Patterns").Count==1,"restart");
					Select(Path.GetFullPath("标题 A.pdf"));
					Target(Mode+".xml");
					Wait=Mode=="wait";
					Click(Page.FindName("_Generate"));
				}
				Shell.Close();
			}
			catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
		}));
		var code=app.Run();
		if(code==0 && Mode!=null) {
			Require(Asked && File.Exists(Mode+".xml")==Wait && !Directory.GetDirectories(".",".ocr-*").Any(),"close "+Mode);
			if(Wait==true)Require(Read("wait.xml").Bookmarks.Count>0,"close output");
		}
		if(code==0)Console.WriteLine("PASS bookmarks "+(Mode??"baseline, XML/TXT, UI, batch and protection"));
		return code;
	}
}
