using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using EditorControl = PDFPatcher.Views.Editor.EditorPage;
using WF = System.Windows.Forms;
using PDFPatcher.Views.Inspector;
using iTextSharp.text.pdf;

class CloseTests : SaveDocumentTests {
	[STAThread]
	static int Main() {
		try {
			ReleaseClose();
			return RunCloseTests();
		}
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}

partial class SaveDocumentTests {
	static Queue<bool?> Answers=new Queue<bool?>();
	static List<string> Questions=new List<string>();
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		Questions.Add(message);
		if(Answers.Count==0) throw new Exception("Unexpected: "+message);
		return Answers.Dequeue();
	}
	static void Plan(params bool?[] replies) {
		Require(Answers.Count==0,"Unused answer");
		Questions.Clear();
		_Error=Prompt=null;
		Answers=new Queue<bool?>(replies);
	}
	static void Stay(bool single=false) {
		if(single) ((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		else {
			Window.Close();
			Window.Close();
		}
		Until(()=>!(bool)Field(Window,"_Closing"));
		Require(Window.IsVisible && ((UIElement)Window.Content).IsEnabled && Answers.Count==0,"Stay");
	}
	static void FormInput(string type,Action<WF.Form> fill,Action show) {
		bool hit=false;
		using(var t=new WF.Timer {Interval=80}) {
			t.Tick+=delegate {
				foreach(WF.Form f in WF.Application.OpenForms) {
					if(f.GetType().Name!=type) continue;
					t.Stop();
					hit=true;
					fill(f);
					if(f.Visible) f.Close();
					return;
				}
			};
			t.Start();
			show();
		}
		Require(hit,type);
	}
	static void Add(InspectorPage page,object info) {
		Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var f=Window.OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
			((TextBox)f.FindName("_Name")).Text="Subject";
			((TextBox)f.FindName("_Value")).Text="Added";
			((Button)f.FindName("_Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			if(f.IsVisible)f.Close();
		}));
		page.GetType().GetMethod("AddChildNode",Instance).Invoke(page,new[]{info});
	}
	static ListBox Navigation { get { return (ListBox)Window.FindName("_Navigation"); } }
	static void OpenInspector(InspectorPage p,string path) {
		p.ExecuteCommand("OpenFile",path);
		Until(()=>!p.IsBusy);
	}
	static void InspectPageObjects() {
		var source=Path.GetFullPath("objects.pdf");
		var dest=Path.GetFullPath("objects-out.pdf");
		var direct=new PdfName("ProbeArray");
		var indirect=new PdfName("OtherArray");
		var alias=new PdfName("Alias");
		using(var pdf=new PdfReader(Sample("object-source.pdf","A",12)))
		using(var stamp=new PdfStamper(pdf,File.Create(source))) {
			var first=pdf.GetPageN(1);
			first.Put(PdfName.ROTATE,new PdfNumber(90));
			first.Put(direct,new PdfArray(new int[]{10,20,30}));
			var r=stamp.Writer.AddToBody(new PdfArray(new int[]{1,2,3,4})).IndirectReference;
			first.Put(indirect,r);
			first.Put(alias,r);
			first.Put(new PdfName("RemoveRef"),r);
		}
		var hash=Hash(source);
		Navigation.SelectedIndex=10;
		Until(()=>true);
		var p=(InspectorPage)Page();
		OpenInspector(p,source);
		var roots=(Array)Field(Field(p,"_pdf"),"_rootObjects");
		var firstPage=Child(roots.GetValue(1),"第1页");
		Action<object,string> put=(n,v)=>Put(p,n,v);
		Action<object> remove=n=>p.GetType().GetMethod("DeleteNode",Instance).Invoke(p,new[]{n});
		var rotate=Child(firstPage,"Rotate");
		put(rotate,"90");
		try { put(rotate,"bad"); throw new Exception("Accepted invalid value"); }
		catch(System.Reflection.TargetInvocationException ex) { Require(ex.InnerException is FormatException,"Invalid number"); }
		Require(!p.IsDirty && (string)Prop(rotate,"LiteralValue")=="90","Unchanged rotate");
		put(rotate,"180");
		Require(p.IsDirty && (string)Prop(rotate,"LiteralValue")=="180","Page rotate did not persist");
		Plan((bool?)null);
		Stay();
		Require(Questions.Single().Contains(source) && p.IsDirty,"Rotate close cancel");
		var array=Child(firstPage,"ProbeArray");
		var removed=Child(array,"1");
		remove(removed);
		put(removed,"99");
		Require((string)Prop(removed,"LiteralValue")=="10","Detached item changed");
		put(Child(array,"1"),"25");
		var shared=Child(firstPage,"OtherArray");
		var stale=Child(Child(firstPage,"Alias"),"2");
		remove(Child(shared,"2"));
		put(stale,"77");
		Require((string)Prop(stale,"LiteralValue")=="2","Stale alias changed");
		remove(Child(shared,"3"));
		put(Child(shared,"2"),"33");
		remove(Child(firstPage,"RemoveRef"));
		EditInspector(p);
		InspectSave(p,dest,true,false);
		Require(!p.IsDirty && Hash(source)==hash,"Objects save");
		Verify(dest,12,"Edited");
		using(var pdf=new PdfReader(dest)) {
			var first=pdf.GetPageN(1);
			Require(first.GetAsNumber(PdfName.ROTATE).IntValue==180,"Saved rotate");
			Require(first.Get(new PdfName("RemoveRef"))==null,"Remove indirect reference");
			Require(first.GetAsArray(direct).ToString()=="[25, 30]","Direct array");
			Require(first.GetAsArray(indirect).ToString()=="[1, 33]" && first.Get(indirect) is PdfIndirectReference
				&& first.Get(indirect).ToString()==first.Get(alias).ToString(),"Shared array");
		}
		Console.WriteLine("PASS page rotate, close cancel, first/middle/last deletion, stale nodes, direct/shared arrays and independent reread");
	}
	static void InspectChanges() {
		var a=Sample("A.pdf","A",12);
		var b=Sample("B.pdf","B",2);
		Navigation.SelectedIndex=10;
		Until(()=>true);
		var p=(InspectorPage)Page();
		OpenInspector(p,a);
		var hash=Hash(a);
		var info=Child(Prop(Field(p,"_pdf"),"Trailer"),"Info");
		Put(p,Child(info,"Author"),"A");
		Require(!p.IsDirty,"Unchanged");
		EditInspector(p);
		Require(p.IsDirty,"Edit");
		Plan((bool?)null);
		OpenInspector(p,b);
		Require(p.IsDirty && p.DocumentPath==a,"Cancel switch");
		Plan(true);
		Reply=true;
		using(File.Open(a,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) {
			Choose(a,()=>OpenInspector(p,b));
		}
		Require(p.IsDirty && p.DocumentPath==a && Hash(a)==hash && _Error!=null,"Failed save");
		Plan(true);
		Choose(Path.GetFullPath("edited.pdf"),()=>OpenInspector(p,b));
		Verify("edited.pdf",12,"Edited");
		Require(!p.IsDirty && p.DocumentPath==b,"Saved switch");
		OpenInspector(p,a);
		info=Child(Prop(Field(p,"_pdf"),"Trailer"),"Info");
		Add(p,info);
		Require(p.IsDirty && Child(info,"Subject")!=null,"Add");
		Navigation.SelectedIndex=4;
		Plan((bool?)null);
		Stay();
		Require(Questions.Single().Contains(a) && p.IsDirty,"Hidden inspector");
		Navigation.SelectedIndex=10;
		Plan(false);
		OpenInspector(p,b);
		Require(!p.IsDirty && Hash(a)==hash,"Discard");
		OpenInspector(p,a);
		info=Child(Prop(Field(p,"_pdf"),"Trailer"),"Info");
		p.GetType().GetMethod("DeleteNode",Instance).Invoke(p,new[]{Child(info,"Author")});
		Require(p.IsDirty,"Delete");
		Plan((bool?)null);
		OpenInspector(p,b);
		Require(p.IsDirty && p.DocumentPath==a,"Delete cancel");
		Console.WriteLine("PASS inspector edit/add/delete");
	}
	static EditorControl Book(string file) {
		Navigation.SelectedIndex=8;
		((EditorControl)Page()).ExecuteCommand("OpenFile",Sample(file,file,12));
		var e=(EditorControl)Page();
		Until(()=>!e.IsBusy);
		Edit(e,"Modified");
		return e;
	}
	static void SaveOnClose(string target, bool single) {
		Plan(true);
		Reply=true;
		FormInput("SavePdfForm",delegate(WF.Form f) {
			if(target==null) return;
			((WF.CheckBox)Field(f,"_OverwriteBox")).Checked=false;
			((WF.Control)Field(f,"_TargetFileBox")).Text=target;
			((WF.Button)Field(f,"_OkButton")).PerformClick();
		},()=>Stay(single));
	}
	static void CloseWhileSaving(EditorControl e) {
		Plan(false);
		var target=Path.GetFullPath("cancel-save.pdf");
		FormInput("SavePdfForm",delegate(WF.Form f) {
			((WF.CheckBox)Field(f,"_OverwriteBox")).Checked=false;
			((WF.Control)Field(f,"_TargetFileBox")).Text=target;
			((WF.Button)Field(f,"_OkButton")).PerformClick();
		},()=>e.ExecuteCommand("_SavePDF"));
		Require(e.IsBusy,"Save not running");
		Stay();
		Require(Questions.Single().Contains("任务") && e.IsDirty && !e.IsBusy && !File.Exists(target)
			&& !Directory.GetFiles(".",".pdfpatcher-*").Any(),"Cancel active save");
		Console.WriteLine("PASS close during editor save");
	}
	static void Split(string directory,bool cancel) {
		var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
		var picker=page.FindName("_Source");
		var input=Path.GetFullPath("one.pdf");
		picker.GetType().GetMethod("SelectFiles",Instance).Invoke(picker,new object[]{new[]{input}});
		Directory.CreateDirectory(directory);
		((PDFPatcher.Views.Controls.FilePickerBox)page.FindName("_Target")).Text=Path.GetFullPath(directory+"/out.pdf");
		((TextBox)page.FindName("_Range")).Text=string.Join(";",Enumerable.Repeat("1-12",180));
		((ComboBox)page.FindName("_Mode")).SetCurrentValue(ComboBox.SelectedIndexProperty,0);
		((Button)page.FindName("_Extract")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		var runner=Field(Window,"_Runner");
		if(!cancel) {
			Plan((bool?)null);
			Window.Close();
			Window.Dispatcher.Invoke(DispatcherPriority.Normal,new Action(delegate {}));
			Require(Questions.Single().Contains("任务"),"Abandon exit");
		}
		Plan(!cancel,null);
		var timer=new DispatcherTimer(DispatcherPriority.Send) {Interval=TimeSpan.FromMilliseconds(5)};
		bool closed=false;
		timer.Tick+=delegate {
			if(!Directory.EnumerateFiles(directory,"out*.pdf").Any()) return;
			timer.Stop();
			closed=(bool)Prop(runner,"IsBusy");
			Window.Close();
			Window.Close();
		};
		timer.Start();
		var until=DateTime.UtcNow.AddSeconds(90);
		do {
			Window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
			Require(DateTime.UtcNow<until,"Timeout during split");
		} while((bool)Prop(runner,"IsBusy") || (bool)Field(Window,"_Closing"));
		Require(closed && Answers.Count==0 && Window.IsVisible,"Close during split");
		Require(!(bool)Prop(runner,"IsBusy") && Questions[0].Contains("任务") && Questions[1].Contains(input),"Order");
		var files=Directory.GetFiles(directory);
		var current=(ProgressBar)Window.FindName("_Progress");
		var total=(ProgressBar)Window.FindName("_TotalProgress");
		var status=((TextBlock)Window.FindName("_StatusText")).Text;
		Console.WriteLine("Current {0}/{1}, total {2}/{3}, files={4}, status={5}",current.Value,current.Maximum,total.Value,total.Maximum,files.Length,status);
		Require(current.Value==files.Length && total.Value==files.Length && current.Maximum==180 && total.Maximum==180,"Split progress");
		Require(status==(cancel?"已取消：成功 "+files.Length+"，跳过 0":"成功：共 180 项"),status);
		Require(files.Length>0 && (cancel ? files.Length<180 : files.Length==180),"Count "+files.Length);
		foreach(var file in files) {
			using(var pdf=new PdfReader(file)) {
				Require(!pdf.IsRebuilt() && pdf.NumberOfPages==12,"Incomplete "+file);
				for(int i=1;i<=12;i++) Require(pdf.GetPageContent(i).Length>0,"Content");
			}
		}
		Console.WriteLine("PASS "+directory+": "+files.Length+" readable files");
	}
	static void CloseDuringExtractImages() {
		Navigation.SelectedIndex=5;
		var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
		((PDFPatcher.Views.Controls.FilePickerBox)page.FindName("_Source")).Text=Sample("pictures.pdf","Images",2);
		((ComboBox)page.FindName("_Target")).Text=Path.GetFullPath("waitingImages");
		Plan(true,null);
		var button=(Button)page.FindName("_Extract");
		button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		var runner=Field(Window,"_Runner");
		Require((bool)Prop(runner,"IsBusy"),"Extract images started");
		button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Window.Close();
		Until(()=>!(bool)Prop(runner,"IsBusy") && !(bool)Field(Window,"_Closing"));
		Require(Window.IsVisible && Questions.Count==2 && Questions[0].Contains("任务")
			&& Questions[1].Contains("one.pdf") && Directory.GetFiles("waitingImages").Length==2
			&& !Directory.GetDirectories("waitingImages").Any(),"Extract images shutdown");
		Console.WriteLine("PASS close during image extraction");
	}
	static void CloseDuringRender() {
		Navigation.SelectedIndex=6;
		var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
		((PDFPatcher.Views.Controls.FilePickerBox)page.FindName("_Source")).Text=Path.GetFullPath("one.pdf");
		((ComboBox)page.FindName("_Target")).Text=Path.GetFullPath("waiting.pdf");
		((CheckBox)page.FindName("_Merge")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		Plan(true,null);
		var button=(Button)page.FindName("_Render");
		button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		var runner=Field(Window,"_Runner");
		Require((bool)Prop(runner,"IsBusy"),"Render started");
		button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Window.Close();
		Until(()=>!(bool)Prop(runner,"IsBusy") && !(bool)Field(Window,"_Closing"));
		Require(Window.IsVisible && Questions.Count==2 && Questions[0].Contains("任务")
			&& Questions[1].Contains("one.pdf") && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"Render shutdown");
		using(var pdf=new PdfReader("waiting.pdf")) Require(pdf.NumberOfPages==12 && !pdf.IsRebuilt(),"Render completion");
		Console.WriteLine("PASS close during render");
	}
	static void CloseScenarios() {
		var first=Book("one.pdf");
		var second=Book("two.pdf");
		Plan((bool?)null);
		Stay(true);
		Require(Questions.Single().Contains("two.pdf") && second.IsDirty,"Single cancel");
		SaveOnClose(null,true);
		Require(second.IsDirty && !second.IsDisposed,"Save cancel");
		CloseWhileSaving(second);
		string target=Path.GetFullPath("saved.pdf");
		File.Copy("B.pdf",target);
		string hash=Hash(target);
		using(File.Open(target,FileMode.Open,FileAccess.Read,FileShare.None)) SaveOnClose(target,false);
		Require(first.IsDirty && second.IsDirty && Hash(target)==hash && _Error!=null,"Failed save");
		SaveOnClose(target,true);
		Require(second.IsDisposed && first.IsDirty,"Single save");
		Verify(target,12,"two.pdf");
		Navigation.SelectedIndex=4;
		Plan(false,null);
		Stay();
		Require(first.IsDirty && Questions[0].Contains("one.pdf") && Questions[1].Contains("A.pdf"),"Hidden edits");
		Console.WriteLine("PASS single and hidden documents");
		Split("wait",false);
		Split("cancel",true);
		CloseDuringRender();
		CloseDuringExtractImages();
		Plan(false,true);
		Reply=true;
		Choose(Path.GetFullPath("deleted.pdf"),delegate {
			Window.Close();
			Until(()=>File.Exists("deleted.pdf") || !(bool)Field(Window,"_Closing"));
		});
	}
	protected static int RunCloseTests() {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				InspectPageObjects();
				InspectChanges();
				CloseScenarios();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		var code=app.Run();
		if(code==0) {
			Require(Answers.Count==0 && _Error==null && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"Final exit");
			using(var pdf=new PdfReader("deleted.pdf")) Require(pdf.NumberOfPages==12 && !pdf.Info.ContainsKey("Author"),"Final save");
			Console.WriteLine("PASS exit after inspector save");
		}
		return code;
	}
}
