using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using EditorControl = PDFPatcher.Views.Editor.EditorPage;
using PDFPatcher.Views.Controls;

class StartupTests : SaveDocumentTests {
	[STAThread]
	static int Main() {
		try { return TestStartup(); }
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}

partial class SaveDocumentTests {
	[DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
	static string A,B,C;
	static Process Launch(string folder,params string[] paths) {
		return Process.Start(new ProcessStartInfo(Path.GetFullPath("PDFPatcher.exe"),
			string.Join(" ",paths.Select(s=>"\""+s+"\""))) {WorkingDirectory=folder,UseShellExecute=false});
	}
	static string CurrentPath(AutomationElement root) {
		if(ById(root,"_HomeOpen").Any(x=>!x.Current.IsOffscreen))return "主页";
		var docs=ById(root,"_Documents").Single();
		var selected=((SelectionPattern)docs.GetCurrentPattern(SelectionPattern.Pattern)).Current.GetSelection();
		return selected.Length==1?selected[0].Current.Name:"";
	}
	static void ForwardAndCheck(Process p,AutomationElement root,WindowPattern window,WindowVisualState state,
		string expected,params string[] paths) {
		using(var child=Launch(Path.GetDirectoryName(A),paths)) {
			Require(child.WaitForExit(10000) && child.ExitCode==0,"Second instance");
		}
		Thread.Sleep(400);
		string path=CurrentPath(root);
		Console.WriteLine("Restored "+window.Current.WindowVisualState+" "+path+" active="+(GetForegroundWindow()==p.MainWindowHandle));
		Require(!p.HasExited && window.Current.WindowVisualState==state && path==expected
			&& GetForegroundWindow()==p.MainWindowHandle,"Restore "+state+" "+expected);
	}
	static void Independent(string expected,params string[] args) {
		using(var p=Launch(Environment.CurrentDirectory,args)) {
			try {
				WaitRelease(p,()=>p.MainWindowHandle!=IntPtr.Zero && p.MainWindowTitle.Contains("PDF 补丁丁"),"Window");
				Require(p.WaitForInputIdle(10000),"Startup idle");
				Thread.Sleep(850);
				var root=AutomationElement.FromHandle(p.MainWindowHandle);
				var window=(WindowPattern)root.GetCurrentPattern(WindowPattern.Pattern);
				var actual=CurrentPath(root);
				Require(actual==expected,"Expected "+expected+" got "+actual);
				Console.WriteLine("PASS startup "+actual);
				if(args.Length>1 && expected==B) {
					var docs=ById(root,"_Documents").Single();
					var expand=(ExpandCollapsePattern)docs.GetCurrentPattern(ExpandCollapsePattern.Pattern);
					expand.Expand();
					Thread.Sleep(300);
					var opened=docs.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem))
						.Cast<AutomationElement>().Select(x=>x.Current.Name).ToArray();
					expand.Collapse();
					Require(opened.SequenceEqual(new[]{A,C,B}),"Order: "+string.Join(",",opened));
				}
				if(args.Length==0) {
					Require(ById(root,"_OpenFileButton").Single().Current.IsEnabled,"Open button");
					var normal=WindowVisualState.Normal;
					var max=WindowVisualState.Maximized;
					ForwardAndCheck(p,root,window,normal,expected);
					ForwardAndCheck(p,root,window,normal,A,Path.GetFileName(A));
					ForwardAndCheck(p,root,window,normal,B,A,B);
					window.SetWindowVisualState(max);
					Thread.Sleep(350);
					ForwardAndCheck(p,root,window,max,B);
					ForwardAndCheck(p,root,window,max,C,C);
					ForwardAndCheck(p,root,window,max,A,B,A);
					foreach(var previous in new[]{max,normal}) {
						window.SetWindowVisualState(previous);
						Thread.Sleep(350);
						foreach(var paths in new[]{new string[0],new[]{B},new[]{C,A}}) {
							window.SetWindowVisualState(WindowVisualState.Minimized);
							Thread.Sleep(300);
							Require(window.Current.WindowVisualState==WindowVisualState.Minimized,"Minimize");
							ForwardAndCheck(p,root,window,previous,paths.LastOrDefault()??A,paths);
						}
					}
					ForwardAndCheck(p,root,window,normal,A,"missing.pdf","..","invalid|path","bad.png");
					Require(PostMessage(p.MainWindowHandle,0x100,(IntPtr)0x7a,IntPtr.Zero)
						&& PostMessage(p.MainWindowHandle,0x101,(IntPtr)0x7a,IntPtr.Zero),"F11");
					WaitRelease(p,()=>ById(root,"_ExitFullScreen").Any(x=>!x.Current.IsOffscreen),"fullscreen");
					ForwardAndCheck(p,root,window,max,B,B);
					Require(ById(root,"_ExitFullScreen").Any(x=>!x.Current.IsOffscreen),"forward left fullscreen");
					Console.WriteLine("PASS fullscreen forward");
				}
				Require(p.CloseMainWindow() && p.WaitForExit(10000) && p.ExitCode==0,"Close");
			}
			finally { if(!p.HasExited) { p.Kill(); p.WaitForExit(); } }
		}
	}
	static void ConcurrentLaunch() {
		using(var first=Launch(Environment.CurrentDirectory,A))
		using(var second=Launch(Environment.CurrentDirectory,B)) {
			try {
				var timer=Stopwatch.StartNew();
				while(!first.HasExited && !second.HasExited && timer.ElapsedMilliseconds<10000) Thread.Sleep(100);
				var primary=first.HasExited?second:first;
				var child=first.HasExited?first:second;
				Require(child.HasExited && child.ExitCode==0 && !primary.HasExited,"Concurrent startup");
				Thread.Sleep(900);
				primary.Refresh();
				var docs=ById(AutomationElement.FromHandle(primary.MainWindowHandle),"_Documents").Single();
				var expand=(ExpandCollapsePattern)docs.GetCurrentPattern(ExpandCollapsePattern.Pattern);
				expand.Expand();
				Thread.Sleep(300);
				var paths=docs.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem))
					.Cast<AutomationElement>().Select(x=>x.Current.Name).ToArray();
				expand.Collapse();
				Require(paths.Length==2 && paths.Contains(A) && paths.Contains(B),"Lost concurrent file");
				Require(primary.CloseMainWindow() && primary.WaitForExit(10000) && primary.ExitCode==0,"Concurrent exit");
				Console.WriteLine("PASS concurrent startup");
			}
			finally {
				foreach(var p in new[]{first,second}) if(!p.HasExited) { p.Kill(); p.WaitForExit(); }
			}
		}
	}
	static DragEventArgs Drag(UIElement target,DataObject data,RoutedEvent routed) {
		var args=(DragEventArgs)typeof(DragEventArgs).GetConstructors(Instance).Single()
			.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton,DragDropEffects.Copy,target,new Point(1,1)});
		args.RoutedEvent=routed;
		target.RaiseEvent(args);
		return args;
	}
	static void TestDrops() {
		var nav=(ListBox)Window.FindName("_Navigation");
		var docs=(ComboBox)Window.FindName("_Documents");
		var content=(ContentControl)Window.FindName("_ContentHost");
		Require(nav.SelectedIndex==12 && Page().GetType().Name=="HomePage" && docs.Items.Count==0,"Default home");
		Choose(A,()=>((Button)Window.FindName("_OpenFileButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
		Until(()=>!((EditorControl)Page()).IsBusy);
		Require(((EditorControl)Page()).DocumentPath==A,"Default open");
		Console.WriteLine("PASS S01 open dialog");
		nav.SelectedIndex=4;
		Until(()=>true);
		var source=(FilePickerBox)((FrameworkElement)content.Content).FindName("_Source");
		var data=new DataObject(DataFormats.FileDrop,new[]{B,C});
		Require(Drag(source,data,DragDrop.PreviewDropEvent).Handled && source.Files.SequenceEqual(new[]{B,C})
			&& nav.SelectedIndex==4 && docs.Items.Count==1,"Page picker");
		foreach(int index in new[]{5,6}) {
			nav.SelectedIndex=index;
			var images=(FrameworkElement)content.Content;
			source=(FilePickerBox)images.FindName("_Source");
			((ComboBox)images.FindName("_Target")).Text="preserved";
			Require(Drag(source,data,DragDrop.PreviewDropEvent).Handled && source.Files.SequenceEqual(new[]{B,C})
				&& ((ComboBox)images.FindName("_Target")).Text=="preserved" && nav.SelectedIndex==index && docs.Items.Count==1,"Image drop "+index);
		}
		foreach(var index in new[]{0,1,7,9}) {
			nav.SelectedIndex=index;
			Until(()=>true);
			var grid=(DataGrid)((FrameworkElement)content.Content).FindName("_Files");
			Require(grid.Items.Count==0 && Drag(grid,data,DragDrop.PreviewDropEvent).Handled,"Grid drop "+index);
			Require(Drag(grid,new DataObject(DataFormats.FileDrop,new[]{A}),DragDrop.PreviewDropEvent).Effects==DragDropEffects.None,"Busy grid drop");
			var title=(UIElement)Window.FindName("_HeaderTitle");
			Require(Drag(title,data,DragDrop.DragOverEvent).Effects==DragDropEffects.None
				&& Drag(title,data,DragDrop.DropEvent).Effects==DragDropEffects.None,"Busy window drop");
			Until(()=>grid.Items.Count==2 && grid.IsEnabled);
			Require(nav.SelectedIndex==index && docs.Items.Count==1,"Grid opened editor");
			if(index==1) {
				var merge=(FrameworkElement)content.Content;
				var original=Hash(A);
				((FilePickerBox)merge.FindName("_Target")).Text=A;
				Execute("merge protects hidden editor",true,0,delegate {
					((Button)merge.FindName("_Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				});
				Require(_Error.Contains("已打开") && Hash(A)==original,"Merge target protection");
				_Error=null;
			}
			if(index==0) {
				var patch=(FrameworkElement)content.Content;
				_Runner=Field(Window,"_Runner");
				Require(Drag(grid,new DataObject(DataFormats.FileDrop,new[]{B}),DragDrop.PreviewDropEvent).Handled,"patch source");
				Until(()=>grid.IsEnabled && grid.Items.Count==1);
				var original=Hash(A);
				((FilePickerBox)patch.FindName("_Target")).SetCurrentValue(FilePickerBox.TextProperty,A);
				var log=Execute("hidden editor protected",false,0,delegate {
					((Button)patch.FindName("_Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				});
				Require(log.Contains("不能覆盖编辑器") && Hash(A)==original,log);
			}
		}
		var header=(UIElement)Window.FindName("_HeaderTitle");
		Require(!Drag(header,new DataObject("PDFPatcher.PdfRows",true),DragDrop.DropEvent).Handled,"Row drop");
		var bad=new DataObject(DataFormats.FileDrop,new[]{"missing.pdf",Path.GetDirectoryName(A),Path.Combine(Path.GetDirectoryName(A),"bad.png")});
		var selected=nav.SelectedIndex;
		Require(Drag(header,bad,DragDrop.DropEvent).Effects==DragDropEffects.None && nav.SelectedIndex==selected,"Invalid drop");
		Require(Drag(header,data,DragDrop.DragOverEvent).Effects==DragDropEffects.Copy,"Drag feedback");
		Require(Drag(header,data,DragDrop.DropEvent).Handled,"Window drop");
		Until(()=>!((EditorControl)Page()).IsBusy);
		Require(nav.SelectedIndex==8 && docs.Items.Count==3 && ((EditorControl)Page()).DocumentPath==C,"Multiple drop");
		Drag(header,new DataObject(DataFormats.FileDrop,new[]{B}),DragDrop.DropEvent);
		Until(()=>!((EditorControl)Page()).IsBusy);
		Require(docs.Items.Count==3 && ((EditorControl)Page()).DocumentPath==B,"Duplicate");
		var broken=Path.GetFullPath("broken.pdf");
		File.WriteAllText(broken,"Not a PDF");
		Drag(header,new DataObject(DataFormats.FileDrop,new[]{broken}),DragDrop.DropEvent);
		Until(()=>!((EditorControl)Page()).IsBusy);
		Require(_Error!=null && ((EditorControl)Page()).DocumentPath==null,"Corrupted document");
		_Error=null;
		File.Copy(A,broken,true);
		Drag(header,new DataObject(DataFormats.FileDrop,new[]{broken}),DragDrop.DropEvent);
		Until(()=>!((EditorControl)Page()).IsBusy);
		Require(_Error==null && docs.Items.Count==4 && ((EditorControl)Page()).DocumentPath==broken,"Retry");
		Console.WriteLine("PASS window and page drops");
	}
	static void HomeClick(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
	static void TestHome() {
		var nav=(ListBox)Window.FindName("_Navigation");
		var context=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext");
		var recent=context.GetProperty("Recent").GetValue(null,null);
		var pdf=(System.Collections.Generic.List<string>)Prop(recent,"SourcePdfFiles");
		var info=(System.Collections.Generic.List<string>)Prop(recent,"InfoDocuments");
		var folders=(System.Collections.Generic.List<string>)Prop(recent,"Folders");
		pdf.Add("missing.pdf");
		info.Add("missing.xml");
		folders.Add("missing-folder");
		folders.Add(Path.GetDirectoryName(A));
		nav.SelectedIndex=12;
		Until(()=>true);
		var home=(FrameworkElement)Page();
		var shortcuts=((WrapPanel)home.FindName("_Shortcuts")).Children.Cast<Button>().ToArray();
		Require(shortcuts.Length==13 && shortcuts.Select(x=>x.Tag).Distinct().Count()==13,"home shortcuts");
		var list=(StackPanel)home.FindName("_Recent");
		HomeClick(list.Children.Cast<Button>().Single(x=>x.ToolTip.Equals("missing.pdf")));
		Require(Page()==home && ((TextBlock)home.FindName("_Message")).Text.Contains("missing.pdf"),"missing feedback");
		foreach(bool yes in new[]{false,true}) {
			Reply=yes; Prompt=null;
			HomeClick((Button)home.FindName("_Clean"));
			Require(Prompt!=null && pdf.Contains("missing.pdf")!=yes && info.Contains("missing.xml")!=yes
				&& folders.Contains("missing-folder")!=yes && folders.Contains(Path.GetDirectoryName(A)) && pdf.Contains(A),"cleanup");
		}
		Prompt=null;
		var docs=(ComboBox)Window.FindName("_Documents");
		int count=docs.Items.Count;
		HomeClick(list.Children.Cast<Button>().Single(x=>x.ToolTip.Equals(A)));
		Require(((EditorControl)Page()).DocumentPath==A && docs.Items.Count==count,"recent reuse");
		nav.SelectedIndex=12;
		Until(()=>true);
		HomeClick(shortcuts.Single(x=>x.Tag.ToString()=="About"));
		Until(()=>true);
		var about=(FrameworkElement)Page();
		Require(((TextBlock)about.FindName("_Product")).Text.Contains(FileVersionInfo.GetVersionInfo(typeof(PDFPatcher.App).Assembly.Location).ProductVersion)
			&& ((TextBlock)about.FindName("_Author")).Text.Contains("WMJordan")
			&& ((TextBlock)about.FindName("_License")).Text.Contains("千分之一")
			&& ((TextBlock)about.FindName("_Links")).Inlines.OfType<System.Windows.Documents.Hyperlink>().Count()==3
			&& ((TextBlock)about.FindName("_Credits")).Inlines.OfType<System.Windows.Documents.Hyperlink>().Count()>=11
			&& ((Image)about.FindName("_Donation")).Source.Width>0,"about");
		Console.WriteLine("PASS home, recent reuse, cleanup cancel/confirm and about resources");
		TestUpdates(context,(Button)about.FindName("_CheckUpdate"));
	}
	static void TestUpdates(Type context,Button check) {
		var date=context.GetProperty("CheckUpdateDate");
		var days=context.GetProperty("CheckUpdateInterval");
		var checker=Field(Window,"_checker");
		int calls=0;
		string response=null;
		bool cancelled=false;
		Func<CancellationToken,byte[]> fetch=delegate(CancellationToken token) {
			Interlocked.Increment(ref calls);
			if(response==null)throw new System.Net.WebException("offline");
			if(response=="wait") {
				cancelled=token.WaitHandle.WaitOne(4000);
				token.ThrowIfCancellationRequested();
			}
			return System.Text.Encoding.UTF8.GetBytes(response);
		};
		checker.GetType().GetProperty("Fetch",Instance).SetValue(checker,fetch,null);
		Action auto=()=>Window.GetType().GetMethod("CheckAutomatically",Instance).Invoke(Window,null);
		var past=DateTime.Today.AddDays(-2);
		date.SetValue(null,past,null);
		days.SetValue(null,int.MaxValue,null);
		auto();
		Require(Field(Window,"_checking")==null && calls==0 && (DateTime)date.GetValue(null,null)==past,"disabled overdue");
		string newer="<PDFPatcher version='99.0' date='2030' url='https://example.invalid/'><content>notes</content></PDFPatcher>";
		Action<string,string,bool> manual=(xml,expected,download)=>{
			response=xml;
			int before=calls;
			string actual=null;
			bool enabled=false;
			Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
				var w=Window.OwnedWindows.Cast<Window>().Single(x=>x.IsVisible && x.GetType().Name=="UpdateDialog");
				try {
					Until(()=>calls>before && (xml=="wait" || Field(Window,"_checking")==null));
					actual=((TextBox)w.FindName("_InfoBox")).Text;
					enabled=((Button)w.FindName("_DownloadButton")).IsEnabled;
				} finally { w.Close(); }
			}));
			HomeClick(check);
			Until(()=>Field(Window,"_checking")==null);
			Require(calls==before+1 && actual.Contains(expected) && enabled==download,"manual "+actual);
		};
		manual(null,"offline",false);
		manual("<invalid","格式错误",false);
		manual("<PDFPatcher version='bad'/>","格式错误",false);
		manual("<PDFPatcher version='1.0'/>","未发现新版本",false);
		manual(newer,"notes",true);
		manual("wait","正在检查",false);
		Require(cancelled && (int)days.GetValue(null,null)==int.MaxValue,"manual cancel");
		response=null;
		foreach(int interval in new[]{7,14,30}) {
			int before=calls;
			days.SetValue(null,interval,null);
			date.SetValue(null,past,null);
			auto();
			Until(()=>Field(Window,"_checking")==null);
			auto();
			Require(calls==before+1 && (DateTime)date.GetValue(null,null)==DateTime.Today.AddDays(interval),"automatic "+interval);
		}
		response=newer;
		date.SetValue(null,past,null);
		bool notified=false;
		var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(50)};
		timer.Tick+=delegate {
			var notice=Window.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.GetType().Name=="UpdateDialog");
			if(notice==null)return;
			notified=((TextBox)notice.FindName("_InfoBox")).Text.Contains("99.0");
			notice.Close();
		};
		timer.Start();
		try { auto(); Until(()=>Field(Window,"_checking")==null); }
		finally { timer.Stop(); }
		Require(notified,"automatic newer notice");
		response="wait";
		int previous=calls;
		date.SetValue(null,past,null);
		auto();
		Until(()=>calls>previous);
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=12;
		Until(()=>true);
		var target=(UIElement)((FrameworkElement)Page()).FindName("_HomeOpen");
		Drag(target,new DataObject(DataFormats.FileDrop,new[]{B}),DragDrop.DropEvent);
		Require(((EditorControl)Page()).DocumentPath==B,"home drop during update");
		var pending=(CancellationTokenSource)Field(Window,"_checking");
		Window.Closed+=delegate { Require(pending.IsCancellationRequested,"shutdown cancellation"); };
		Console.WriteLine("PASS controlled automatic schedule, disabled overdue, manual offline, malformed, current, newer and cancel");
	}
	protected static int TestStartup() {
		Directory.CreateDirectory("临时 测试");
		A=Sample("临时 测试/样本 A.pdf","A",12);
		B=Sample("临时 测试/B.PDF","B",2);
		C=Sample("临时 测试/C.pdf","C",5);
		File.WriteAllText("临时 测试/bad.png","invalid");
		Independent("主页");
		Independent(A,"临时 测试\\样本 A.pdf");
		Independent(B,A,"missing.pdf",C,B);
		Independent("主页","临时 测试","临时 测试\\bad.png","bad|path","missing.pdf");
		ConcurrentLaunch();
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				TestDrops();
				TestHome();
				Window.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
