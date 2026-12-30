using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using WF=System.Windows.Forms;

class TaskExclusionTests : SaveDocumentTests {
	[STAThread]
	static int Main() { return RunExclusionTests(); }
}

partial class SaveDocumentTests {
	static bool RequestedCancel;
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		Require(message.Contains("任务尚未结束"),message);
		RequestedCancel=true;
		return false;
	}
	static void Drop(WF.ListView list,string file) {
		var data=new WF.DataObject(WF.DataFormats.FileDrop,new[]{file});
		var drag=new WF.DragEventArgs(data,0,0,0,WF.DragDropEffects.Copy,WF.DragDropEffects.Copy);
		var sink=Prop(list,"DropSink");
		var method=sink.GetType().GetMethod("OnDropped",Instance);
		var type=method.GetParameters()[0].ParameterType;
		var args=Activator.CreateInstance(type);
		type.GetProperty("ListView").SetValue(args,list,null);
		type.GetProperty("DragEventArgs").SetValue(args,drag,null);
		type.GetProperty("DataObject").SetValue(args,data,null);
		type.GetProperty("DropSink").SetValue(args,sink,null);
		method.Invoke(sink,new[]{args});
		Require((bool)Prop(args,"Handled") && (WF.DragDropEffects)Prop(args,"Effect")==WF.DragDropEffects.None,"Busy drop");
	}
	static bool Locked() {
		return (bool)Prop(Field(Window,"_LegacyMainForm"),"IsTaskBusy");
	}
	static void Result(string state,int count,int goal) {
		var status=((TextBlock)Window.FindName("_StatusText")).Text;
		var total=(ProgressBar)Window.FindName("_TotalProgress");
		var lines=((ListBox)Field(Window.FindName("_Log"),"_List")).Items.Cast<TextBlock>().Select(x=>x.Text);
		Require(status.StartsWith(state+"：") && lines.Any(x=>x.Contains(status)),state+" "+status);
		Require(total.Value==count && total.Maximum==goal,status+" "+total.Value+"/"+total.Maximum);
		if(state=="已取消") Require(lines.Any(x=>x.Contains("已经取消操作")),"Cancel message");
	}
	static void Export(FrameworkElement page,string path,bool cancel) {
		((ComboBox)page.FindName("_Info")).Text=Path.GetFullPath(path);
		((Button)page.FindName("_Export")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Require(Locked(),"Export not started");
		if(cancel) ((Button)Window.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!Locked());
		Require(page.IsEnabled,"export restored");
	}
	static void CheckExport(FrameworkElement page,bool single) {
		string dir=single?"single":"batch";
		Directory.CreateDirectory(dir);
		string target=dir+"/other.xml";
		File.WriteAllText(target,"old");
		using(File.Open(target,FileMode.Open,FileAccess.Read,FileShare.None)) Export(page,target,false);
		Require(File.ReadAllText(target)=="old","Locked output");
		Result("失败",0,single?1:13);
		File.Delete(target);
		if(!single) {
			Export(page,"cancel/other.xml",true);
			var files=Directory.Exists("cancel")?Directory.GetFiles("cancel","*.xml"):new string[0];
			var panel=(FrameworkElement)Window.FindName("_TotalPanel");
			Result("已取消",files.Length,panel.IsVisible?13:1);
			Require(files.Length<13,"Late cancel");
			foreach(var file in files) new System.Xml.XmlDocument().Load(file);
			Console.WriteLine("PASS info cancel: "+files.Length+" XML");
		}
		Export(page,target,false);
		Result("成功",single?1:13,single?1:13);
		var outputs=Directory.GetFiles(dir,"*.xml");
		Require(outputs.Length==(single?1:13) && _Error==null,"Export count");
		foreach(var file in outputs) new System.Xml.XmlDocument().Load(file);
		Console.WriteLine("PASS info export "+dir+" error and retry: "+outputs.Length+" XML");
	}
	static void CheckEnabled(FunctionControl p) {
		Until(()=>!Locked());
		Require(p.Enabled && ((ListBox)Window.FindName("_Navigation")).IsEnabled
			&& ((FrameworkElement)Window.FindName("_PageActions")).IsEnabled,"Not restored");
	}
	static void CheckOtherWorkers(FunctionControl p,WF.ListView list,string file) {
		var main=Field(Window,"_LegacyMainForm");
		var runner=Field(Window,"_Runner");
		var count=list.Items.Count;
		var load=(BackgroundWorker)Field(p,"_AddDocumentWorker");
		foreach(var legacy in new[]{false,true}) {
			if(legacy) {
				main.GetType().GetMethod("ResetWorker",Instance).Invoke(main,null);
				var w=(BackgroundWorker)main.GetType().GetMethod("GetWorker",Instance).Invoke(main,null);
				w.DoWork+=delegate { throw new IOException("expected"); };
				w.RunWorkerAsync();
			}
			else runner.GetType().GetMethod("Run",Instance).Invoke(runner,new object[]{new Action(delegate {}),null});
			Require(Locked(),"No worker");
			p.ExecuteCommand("OpenFile",file);
			Drop(list,file);
			Require(!load.IsBusy && list.Items.Count==count,"Global overlap");
			CheckEnabled(p);
		}
	}
	static FunctionControl Previous;
	static void CheckForward(string other) {
		var runner=Field(Window,"_Runner");
		var navigation=(ListBox)Window.FindName("_Navigation");
		var selected=navigation.SelectedIndex;
		using(var release=new System.Threading.ManualResetEvent(false)) {
			runner.GetType().GetMethod("Run",Instance).Invoke(runner,new object[]{
				new Action(delegate { release.WaitOne(10000); }),null});
			try {
				using(var process=System.Diagnostics.Process.Start(Path.GetFullPath("PDFPatcher.exe"),"\""+other+"\"")) {
					Until(()=>process.HasExited);
					Require(process.ExitCode==0 && Locked() && navigation.SelectedIndex==selected,"Forward during work");
				}
			}
			finally { release.Set(); }
			Until(()=>navigation.SelectedIndex==8 && !Locked());
			Require(((EditorControl)Page()).DocumentPath==other,"Deferred open");
		}
		Console.WriteLine("PASS deferred forward");
	}
	static void CheckList(int index,string[] files,string other) {
		var navigation=(ListBox)Window.FindName("_Navigation");
		navigation.SelectedIndex=index;
		var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
		var add=page.GetType().GetMethod("AddFiles",Instance);
		add.Invoke(page,new object[]{files,null});
		Require(Locked() && !navigation.IsEnabled,"List busy");
		Previous.ExecuteCommand("OpenFile",other);
		Require(!((BackgroundWorker)Field(Previous,"_AddDocumentWorker")).IsBusy,"Overlap rename");
		((Button)Window.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!Locked());
		var list=(DataGrid)page.FindName("_Files");
		Require(list.Items.Count==0 && page.IsEnabled,"Rename cancellation");
		Result("已取消",0,files.Length);
		add.Invoke(page,new object[]{new[]{other},null});
		Until(()=>!Locked());
		Require(list.Items.Count==1 && page.IsEnabled,"Rename retry");
		Result("成功",1,1);
		if(index==0 || index==9) {
			if(index==9) CheckExport(page,true);
			var model=page.DataContext;
			var clear=model.GetType().GetProperty("AutoClear");
			clear.SetValue(model,false,null);
			var button=(Button)page.FindName("_Recent");
			button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			var item=button.ContextMenu.Items.Cast<MenuItem>().First(i=>(string)i.ToolTip==other);
			button.ContextMenu.IsOpen=false;
			add.Invoke(page,new object[]{files,null});
			clear.SetValue(model,true,null);
			item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
			add.Invoke(page,new object[]{new[]{other},null});
			page.GetType().GetMethod("RunDefaultAction",Instance).Invoke(page,null);
			if(index==9) page.GetType().GetMethod("Export",Instance).Invoke(page,null);
			Require(Locked() && list.Items.Count==1 && !(bool)Prop(Field(Window,"_Runner"),"IsBusy"),"Reentry during load");
			Until(()=>!Locked());
			Require(list.Items.Count==13,"List cleared during load");
			Result("成功",12,12);
			if(index==9) CheckExport(page,false);
			clear.SetValue(model,false,null);
			add.Invoke(page,new object[]{new[]{"missing.pdf"},null});
			Until(()=>!Locked());
			Require(_Error!=null && list.Items.Count==13 && page.IsEnabled,"Missing source");
			_Error=null;
			add.Invoke(page,new object[]{new[]{other},null});
			Until(()=>!Locked());
			Require(list.Items.Count==14 && _Error==null,"Retry after load error");
		}
		Console.WriteLine("PASS WPF list "+index+" lock and retry");
		if(index==9) {
			add.Invoke(page,new object[]{files,null});
			Window.Close();
		}
	}
	static void CheckPage(int index,string[] files,string other) {
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=index;
		Until(()=>true);
		var p=(FunctionControl)Page();
		var list=(WF.ListView)Field(p,"_ItemList");
		var worker=(BackgroundWorker)Field(p,"_AddDocumentWorker");
		var add=(WF.ToolStripSplitButton)Field(p,"_AddFilesButton");
		var clear=index==1?null:(WF.CheckBox)Field(p,"_AutoClearListBox");
		if(clear!=null) clear.Checked=false;
		p.ExecuteCommand("OpenFile",other);
		Until(()=>!worker.IsBusy);
		Require(list.Items.Count==1,"Seed");
		add.ShowDropDown();
		var recent=add.DropDownItems.Cast<WF.ToolStripItem>().First(x=>x.ToolTipText==other);
		p.ExecuteCommand("OpenFile",files);
		if(clear!=null) clear.Checked=true;
		Require(worker.IsBusy,"First load");
		Require(Locked() && !((ListBox)Window.FindName("_Navigation")).IsEnabled,"Navigation");
		recent.PerformClick();
		add.PerformButtonClick();
		p.ExecuteCommand("_Open");
		p.ExecuteCommand("OpenFile",other);
		p.GetType().GetMethod("_ImportButton_Click",Instance).Invoke(p,new object[]{null,EventArgs.Empty});
		Drop(list,other);
		if(Previous!=null) {
			Previous.ExecuteCommand("OpenFile",other);
			Require(!((BackgroundWorker)Field(Previous,"_AddDocumentWorker")).IsBusy,"Hidden page started");
		}
		Require(list.Items.Count==1 && worker.IsBusy,"Cleared during load");
		CheckEnabled(p);
		Require(list.Items.Count==13 && _Error==null,"First batch "+list.Items.Count);
		var model=list.GetType().GetMethod("GetModelObject",Instance);
		var actual=Enumerable.Range(0,13).Select(i=>Prop(model.Invoke(list,new object[]{i}),"FilePath").ToString()).OrderBy(x=>x);
		Require(actual.SequenceEqual(files.Concat(new[]{other}).OrderBy(x=>x)),"Batch contents");
		CheckOtherWorkers(p,list,other);
		if(clear!=null) clear.Checked=false;
		p.ExecuteCommand("OpenFile",files);
		((Button)Window.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		CheckEnabled(p);
		Require(list.Items.Count==13,"Cancellation");
		Result("已取消",0,files.Length);
		DoWorkEventHandler fail=delegate { throw new IOException("Injected load error"); };
		worker.DoWork+=fail;
		p.ExecuteCommand("OpenFile",other);
		CheckEnabled(p);
		worker.DoWork-=fail;
		Require(_Error!=null && _Error.Contains("Injected load error") && list.Items.Count==13,"Error recovery");
		Result("失败",0,1);
		_Error=null;
		p.ExecuteCommand("OpenFile",other);
		CheckEnabled(p);
		Require(list.Items.Count==14 && _Error==null,"Retry");
		Result("成功",1,1);
		Previous=p;
		Console.WriteLine("PASS "+p.Name+" busy, drop, cancel, failure, retry");
	}
	protected static int RunExclusionTests() {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				var files=Enumerable.Range(1,12).Select(i=>Sample("input"+i+".pdf","A",12)).ToArray();
				var other=Sample("other.pdf","Other",2);
				var ctx=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext");
				var history=ctx.GetProperty("Recent",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).GetValue(null,null);
				((System.Collections.IList)Prop(history,"SourcePdfFiles")).Add(other);
				CheckPage(1,files,other);
				CheckList(0,files,other);
				CheckList(7,files,other);
				CheckForward(other);
				CheckList(9,files,other);
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		int code=app.Run();
		if(code==0) Require(RequestedCancel && _Error==null,"Close while loading");
		return code;
	}
}
