using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using EditorControl = PDFPatcher.Views.Editor.EditorPage;
using WF = System.Windows.Forms;
using PDFPatcher.Views.Inspector;
using iTextSharp.text.pdf;

partial class SaveDocumentTests : ExtractPageTests, IDialogService
{
	static Window Window;
	static bool Reply;
	static string Prompt;
	static Func<string,bool> Confirm { get; set; }
	bool IDialogService.ConfirmYesNo(string message) {
		if(Confirm!=null)return Confirm(message);
		Require(Prompt == null,"Repeated prompt");
		Prompt=message;
		return Reply;
	}
	static object Field(object o, string name) { return o.GetType().GetField(name, Instance).GetValue(o); }
	static object Prop(object o, string name) { return o.GetType().GetProperty(name, Instance).GetValue(o, null); }
	static object Page() {
		var page=((ContentControl)Window.FindName("_ContentHost")).Content;
		return page;
	}
	static void Until(Func<bool> done) {
		var timer = Stopwatch.StartNew();
		do {
			Window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
			Require(timer.ElapsedMilliseconds < 15000, "Timeout");
		} while (!done());
	}
	delegate bool Callback(IntPtr h, IntPtr p);
	[DllImport("user32.dll")] static extern bool EnumThreadWindows(int id, Callback cb, IntPtr p);
	[DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
	[DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, Callback cb, IntPtr p);
	[DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h, int id);
	[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
	[DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder b, int size);
	[DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,string l);
	[DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
	static string Class(IntPtr h) {
		var b = new StringBuilder(100);
		GetClassName(h,b,100);
		return b.ToString();
	}
	static void Choose(string path, Action open) { ChooseFiles(new[]{path},open); }
	static void ChooseFiles(string[] paths,Action open) {
		int ticks=0;
		int filled=0;
		IntPtr last=IntPtr.Zero;
		using(var t = new WF.Timer { Interval=200 }) {
			t.Tick += delegate {
				if (++ticks>60) Environment.Exit(2);
				EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr h,IntPtr p) {
					if(Class(h)!="#32770" || !IsWindowVisible(h)) return true;
					if (filled<paths.Length && h!=last && GetDlgItem(h,1)!=IntPtr.Zero) EnumChildWindows(h,delegate(IntPtr c,IntPtr data) {
						if(Class(c)!="Edit" || !IsWindowVisible(c)) return true;
						var path=paths[filled++];
						last=h;
						if(path!=null)SendMessage(c,12,IntPtr.Zero,path);
						Console.WriteLine("Filled "+path);
						PostMessage(GetDlgItem(h,path==null?2:1),0xf5,p,p);
						return false;
					},p);
					return true;
				},IntPtr.Zero);
			};
			t.Start();
			open();
		}
		Require(filled==paths.Length,"File dialog");
	}
	static object Child(object node,string key) {
		return ((System.Collections.IEnumerable)Prop(node,"Children")).Cast<object>().First(o=>(string)Prop(o,"Name")==key);
	}
	static void Put(InspectorPage page,object node,string value) {
		page.GetType().GetMethod("UpdateValue",Instance).Invoke(page,new[]{node,value});
	}
	static void EditInspector(InspectorPage page) {
		var author=Child(Child(Prop(Field(page,"_pdf"),"Trailer"),"Info"),"Author");
		Put(page,author,"Edited");
	}
	static void InspectSave(InspectorPage page,string path,bool yes,bool error) {
		Reply=yes;
		Prompt=_Error=null;
		Choose(path,()=>page.GetType().GetMethod("SaveDocument",Instance).Invoke(page,null));
		Until(()=>!page.IsBusy);
		Require((_Error!=null)==error,"Inspector error");
	}
	static void Verify(string path,int pages,string author) {
		using(var pdf=new PdfReader(path)) {
			Require(pdf.NumberOfPages==pages && !pdf.IsRebuilt() && pdf.Info["Author"]==author,"Verify "+path);
		}
	}
	static string Last(EditorControl e) {
		return (string)Prop(Prop(Field(e,"_controller"),"Model"),"LastSavedPdfPath");
	}
	static void Edit(EditorControl e,string text) {
		EditTitle(e,text);
		Require(e.IsDirty,"Dirty");
	}
	static void Save(EditorControl e,string target,bool yes=false,bool error=false,bool browse=false,bool inPlace=false,bool cancel=false,string command="_SavePDF") {
		Reply=yes;
		_Error=Prompt=null;
		string before=Last(e), initial=null;
		bool pending=false,started=false;
		using(var t=new WF.Timer { Interval=70 }) {
			t.Tick+=delegate {
				foreach(Window form in Window.OwnedWindows) {
					if(form.GetType().Name!="SavePdfDialog") continue;
					t.Stop();
					var box=(PDFPatcher.Views.Controls.FilePickerBox)form.FindName("_TargetFileBox");
					initial=box.Text;
					((CheckBox)form.FindName("_OverwriteBox")).IsChecked=inPlace;
					if(browse) Choose(target,()=>box.BrowseFile());
					else box.Text=target;
					((Button)form.FindName("_OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
					started=!form.IsVisible;
					if(form.IsVisible) form.Close();
					pending=Last(e)==before && e.IsDirty;
					return;
				}
			};
			t.Start();
			e.ExecuteCommand(command);
		}
		Require(pending && initial==(before??""),"Default or premature update: "+initial);
		if(cancel) ((Button)Window.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!(bool)Prop(Field(Window,"_LegacyMainForm"),"IsWorkerBusy"));
		Require((_Error!=null)==error,"Error: "+target);
		if(started) {
			var lines=((ListBox)Field(Window.FindName("_Log"),"_List")).Items.Cast<TextBlock>().Select(x=>x.Text).ToArray();
			Require(!lines.Any(x=>x.Contains(".pdfpatcher-")),string.Join("\n",lines));
			Require(lines.Any(x=>x.Contains("已保存 PDF 文件"))==(!error && !cancel),"Commit log");
			if(cancel) Require(lines.Any(x=>x.Contains("已取消保存")),"Cancel log");
		}
		if(error || cancel || !yes && Prompt!=null) Require(e.IsDirty && Last(e)==before,"Lost changes");
		else Require(!e.IsDirty && Last(e)==(inPlace?e.DocumentPath:target),"Save "+target);
		Console.WriteLine("Checked "+target);
	}
	static void Editor(string inspectorPath) {
		string a=Sample("Book.pdf","existing",12), b=Sample("D.pdf","D",5);
		string hash=Hash(a), other=Hash(inspectorPath);
		var target=Path.GetFullPath("existing.pdf");
		File.Copy(b,target);
		var old=Hash(target);
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
		var e=(EditorControl)Page();
		e.ExecuteCommand("OpenFile",a);
		Until(()=>!e.IsBusy);
		Edit(e,"New title");
		Save(e,target);
		Require(Prompt.Contains(target),"Typed");
		Save(e,"<作者>");
		Require(Prompt.Contains(target),"Macro");
		Save(e,target,browse:true);
		Require(Prompt.Contains(target) && Hash(target)==old,"Browse");
		Save(e,inspectorPath,error:true);
		Require(Prompt==null && Hash(inspectorPath)==other,"Inspector conflict");
		Save(e,a,error:true);
		Require(Prompt==null,"Unchecked");
		Save(e,a,inPlace:true);
		Require(Prompt.Contains("原始") && Hash(a)==hash,"Decline original");
		using(File.Open(target,FileMode.Open,FileAccess.Read,FileShare.None)) Save(e,target,true,true);
		Require(Hash(target)==old,"Lock");
		Save(e,target,true,cancel:true);
		Require(Hash(target)==old,"Cancel");
		Save(e,target,true);
		Verify(target,12,"existing");
		Require(Hash(a)==hash,"Original");
		using(var p=Process.Start(Path.GetFullPath("PDFPatcher.exe"),"\""+b+"\"")) {
			Until(()=>p.HasExited && Page()!=e && !((EditorControl)Page()).IsBusy);
		}
		var d=(EditorControl)Page();
		Require(Last(d)==null,"D inherited");
		d.ExecuteCommand("_InsertBookmark");
		Until(()=>d.IsDirty);
		Save(d,a,error:true);
		Require(Prompt==null && Hash(a)==hash,"Editor conflict");
		Save(d,Path.GetFullPath("D-output.pdf"),command:"_Action");
		Verify(target,12,"existing");
		Verify("D-output.pdf",5,"D");
		d.ExecuteCommand("OpenFile",a);
		Edit(e,"In place");
		using(File.Open(a,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) Save(e,a,true,true,inPlace:true);
		Require(Hash(a)==hash,"Locked original");
		Save(e,a,true,inPlace:true);
		Verify(a,12,"existing");
		Require(Hash(a)!=hash && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"Commit");
		var saved=Hash(a);
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=10;
		Until(()=>true);
		InspectSave((InspectorPage)Page(),a,true,true);
		Require(Prompt==null && Hash(a)==saved,"Inspector overwrote open editor");
		Console.WriteLine("PASS editor saves");
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
		Require(Page()==e,"Return to saved PDF");
		BookmarkFiles(e,d);
		Require(Hash(a)==saved && Hash(inspectorPath)==other,"PDFs after bookmark saves");
	}
	static void BookmarkFiles(EditorControl e,EditorControl other) {
		var original=e.DocumentPath;
		var xml=Path.GetFullPath("bookmarks.xml");
		var txt=Path.GetFullPath("bookmarks.txt");
		Edit(e,"书签测试");
		_Error=Prompt=null;
		Choose(txt,()=>e.ExecuteCommand("_SaveAsInfoFile"));
		Require(_Error==null && e.IsDirty && e.DocumentPath==original && File.ReadAllText(txt).Contains("书签测试"),"TXT export preserves pending changes");
		var hash=Hash(txt);
		Edit(e,"改名");
		Reply=false;
		Choose(txt,()=>e.ExecuteCommand("_SaveAsInfoFile"));
		Require(Prompt.Contains(txt) && Hash(txt)==hash && e.IsDirty,"TXT decline");
		Prompt=null;
		Choose(xml,()=>e.ExecuteCommand("_SaveBookmark"));
		Require(e.DocumentPath==xml && !e.IsDirty && _Error==null,"Save XML");
		hash=Hash(xml);
		Edit(e,"另一个标题");
		Reply=true;
		using(File.Open(xml,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) e.ExecuteCommand("_SaveBookmark");
		Require(Prompt.Contains(xml) && _Error!=null && Hash(xml)==hash && e.IsDirty,"Locked XML");
		_Error=Prompt=null;
		e.ExecuteCommand("_SaveBookmark");
		var doc=new PDFPatcher.Model.PdfInfoXmlDocument();
		doc.Load(xml);
		Require(Prompt.Contains(xml) && _Error==null && !e.IsDirty && doc.Bookmarks.Count==3
			&& ((PDFPatcher.Model.BookmarkElement)doc.Bookmarks[0]).Title=="另一个标题","XML retry");
		hash=Hash(xml);
		var docs=(ComboBox)Window.FindName("_Documents");
		docs.SelectedIndex=1;
		Require(Page()==other,"second document");
		Edit(other,"隐藏目标");
		Prompt=null;
		Choose(xml,()=>other.ExecuteCommand("_SaveAsInfoFile"));
		Require(Prompt==null && _Error!=null && other.IsDirty && Hash(xml)==hash,"Hidden XML protected");
		_Error=null;
		var controller=Field(other,"_controller");
		controller.GetType().GetMethod("Undo",Instance).Invoke(controller,new object[]{1});
		Require(!other.IsDirty,"Undo failed save");
		var invalid=Path.GetFullPath("bad-book.txt");
		File.WriteAllText(invalid,"#版本=1.0\n#缩进标记=\nBroken 1\n",Encoding.UTF8);
		Choose(invalid,()=>other.ExecuteCommand("_ImportBookmark"));
		Require(_Error!=null && _Error.Contains("缩进标记") && !other.IsDirty,"Reject empty indent");
		_Error=null;
		Choose(txt,()=>other.ExecuteCommand("_ImportBookmark"));
		Require(_Error==null && other.IsDirty && Hash(xml)==hash,"Import TXT into second editor");
		controller.GetType().GetMethod("Undo",Instance).Invoke(controller,new object[]{1});
		Require(!other.IsDirty && !e.IsDirty,"Undo TXT import");
		Require(!Directory.GetFiles(".",".pdfpatcher-*").Any(),"bookmark temporary files");
		Console.WriteLine("PASS TXT export, decline, import and invalid indent; XML save, lock, retry and hidden document protection");
	}
	static void Test() {
		string a=Sample("A.pdf","A",12), hash=Hash(a);
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=10;
		Until(()=>true);
		var page=(InspectorPage)Page();
		page.ExecuteCommand("OpenFile",a);
		Until(()=>!page.IsBusy);
		EditInspector(page);
		InspectSave(page,a,false,false);
		Require(Prompt.Contains("原始") && Hash(a)==hash
			&& (string)Prop(Child(Child(Prop(Field(page,"_pdf"),"Trailer"),"Info"),"Author"),"LiteralValue")=="Edited","Decline");
		using(File.Open(a,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) {
			InspectSave(page,a,true,true);
		}
		Require(Hash(a)==hash,"Locked");
		var dest=Path.GetFullPath("retry.pdf");
		InspectSave(page,dest,true,false);
		Require(Prompt==null && Hash(a)==hash,"Retry");
		Verify(dest,12,"Edited");
		page.ExecuteCommand("OpenFile",a);
		Until(()=>!page.IsBusy);
		EditInspector(page);
		InspectSave(page,a,true,false);
		Require(Prompt.Contains("原始"),"In place");
		Verify(a,12,"Edited");
		Require(!Directory.GetFiles(".",".pdfpatcher-*").Any(),"Cleanup");
		Console.WriteLine("PASS inspector");
		Editor(a);
	}
	[STAThread]
	static int Main() {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				Test();
				Window.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
