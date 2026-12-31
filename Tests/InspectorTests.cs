using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Diagnostics;
using iTextSharp.text.pdf;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Views.Inspector;

class InspectorTests : SaveDocumentTests {
	[STAThread]
	static int Main() { return RunInspector(); }
}

partial class SaveDocumentTests {
	static bool Waiting;
	static bool? CloseAnswer;
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		if(message.Contains("结构探查器")) return CloseAnswer;
		Require(message.Contains("任务尚未结束"),message);
		Waiting=true;
		return true;
	}
	static T FindChild<T>(DependencyObject parent) where T:DependencyObject {
		if(parent is T)return (T)parent;
		if(parent==null)return null;
		for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
			var child=FindChild<T>(VisualTreeHelper.GetChild(parent,i));
			if(child!=null)return child;
		}
		return null;
	}
	static TreeViewItem TreeItem(ItemsControl parent,int i) {
		parent.UpdateLayout();
		var item=(TreeViewItem)parent.ItemContainerGenerator.ContainerFromIndex(i);
		Require(item!=null,"Tree item "+i);
		return item;
	}
	static void EditCell(DataGrid grid,string name,string text) {
		var row=grid.Items.Cast<object>().Single(n=>(string)Prop(n,"Name")==name);
		grid.ScrollIntoView(row);
		grid.UpdateLayout();
		grid.SelectedItem=row;
		grid.CurrentCell=new DataGridCellInfo(row,grid.Columns[1]);
		Require(grid.BeginEdit(),"Edit "+name);
		grid.UpdateLayout();
		var box=FindChild<TextBox>(grid.Columns[1].GetCellContent(row));
		Until(()=>box.IsLoaded);
		if(text==null) {
			EditLines(box);
			Require((string)Prop(Prop(Prop(row,"Item"),"Value"),"Value")=="第一行\r\n第二行","multiline author");
			return;
		}
		box.Text=text;
		Require(grid.CommitEdit(DataGridEditingUnit.Cell,true) && grid.CommitEdit(DataGridEditingUnit.Row,true),"Commit "+name);
	}
	static void InspectorUi(InspectorPage page) {
		var a=Sample("ui.pdf","Before",12);
		var hash=Hash(a);
		page.ExecuteCommand("OpenFile",a);
		Require(page.IsBusy && (string)Prop(page,"PendingPath")==a,"pending");
		Until(()=>!page.IsBusy);
		var tree=(TreeView)page.FindName("_Tree");
		var grid=(DataGrid)page.FindName("_Grid");
		var pages=TreeItem(tree,1);
		pages.IsExpanded=true;
		Until(()=>pages.Items.Count==12);
		var first=TreeItem(pages,0);
		first.IsSelected=true;
		Until(()=>grid.Items.Count>0);
		Require(((TextBlock)page.FindName("_Location")).Text.Contains("第1页"),"page path");
		page.ExecuteCommand("_SelectAll");
		Require((int)Prop(Field(page,"_Marked"),"Count")==15,"select visible");
		page.ExecuteCommand("_InvertSelection");
		Require((int)Prop(Field(page,"_Marked"),"Count")==0,"invert visible");
		page.ExecuteCommand("Xml");
		Require(_Error!=null && _Error.Contains("请只选择"),"empty selection must not export focus");
		_Error=null;
		var required=grid.Items.Cast<object>().Single(n=>(string)Prop(n,"Name")=="MediaBox");
		grid.SelectedItem=required;
		Require(!((Button)page.FindName("_Delete")).IsEnabled,"required MediaBox");
		page.ExecuteCommand("_ExpandSelection");
		Require(first.IsExpanded && !(bool)Prop(required,"Expanded"),"ordinary expand is lazy");
		WithModifier(true,()=>page.ExecuteCommand("_ExpandSelection"));
		Require((bool)Prop(required,"Expanded") && ((Array)Field(required,"Loaded")).Length==4,"recursive MediaBox");
		page.ExecuteCommand("_SelectNone");
		Until(()=>tree.SelectedItem==null);
		var trailer=TreeItem(tree,0);
		trailer.IsExpanded=true;
		trailer.IsSelected=true;
		Until(()=>grid.Items.Count>0);
		var info=TreeItem(trailer,grid.Items.Cast<object>().ToList().FindIndex(n=>(string)Prop(n,"Name")=="Info"));
		info.IsSelected=true;
		Until(()=>grid.Items.Cast<object>().Any(n=>(string)Prop(n,"Name")=="Author"));
		FindChild<CheckBox>(trailer).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		Require((int)Prop(Field(page,"_Marked"),"Count")==1,"mark trailer");
		EditCell(grid,"Author",null);
		EditCell(grid,"Author","Changed & Checked");
		Require(page.IsDirty,"grid dirty");
		var pdf=Path.GetFullPath("saved.pdf");
		var xml=Path.GetFullPath("saved.xml");
		Confirm=m=>true;
		try {
			Action export=()=>page.ExecuteCommand("Xml");
			Choose(null,export);
			Require(page.IsDirty && !File.Exists(xml) && Hash(a)==hash,"cancel before XML");
			using(File.OpenRead(a)) Choose(a,export);
			Require(page.IsDirty && _Error!=null && !File.Exists(xml) && Hash(a)==hash,"failed save before XML");
			var recovery=(string)Prop(page,"RecoveryPath");
			Require(File.Exists(recovery),"missing recovery");
			Verify(recovery,12,"Changed & Checked");
			var version=Hash(recovery);
			Require(!(bool)page.GetType().GetMethod("SaveTo",Instance).Invoke(page,new object[]{recovery})
				&& Hash(recovery)==version && page.IsDirty,"recovery overwrite");
			_Error=null;
			ChooseFiles(new[]{pdf,xml},export);
			Require(!page.IsDirty && page.DocumentPath==pdf && Hash(a)==hash && _Error==null && !File.Exists(recovery),"save before XML");
			Verify(pdf,12,"Changed & Checked");
			var result=new XmlDocument();
			result.Load(xml);
			CheckProduct(result);
			Require(result.SelectSingleNode("/PDF信息/Trailer/Info/Author").OuterXml.Contains("Changed &amp; Checked")
				&& result.SelectNodes("/PDF信息/页面").Count==0,"reloaded trailer");
		} finally { Confirm=null; }
		Console.WriteLine("PASS tree, grid, cancel, locked original, reload, saved XML");
	}
	static void InspectLifecycle(InspectorPage page) {
		string a=Sample("loading.pdf","Loading",302), b=Sample("forward.pdf","Forward",12);
		var nav=(ListBox)Window.FindName("_Navigation");
		var previous=page.DocumentPath;
		var broken=Path.GetFullPath("invalid.pdf");
		File.WriteAllText(broken,"not PDF");
		page.ExecuteCommand("OpenFile",broken);
		var message=(TextBlock)page.FindName("_Message");
		Require(message.Text.Contains("正在打开"),"opening hint");
		Until(()=>!page.IsBusy);
		Require(_Error!=null && page.DocumentPath==previous && message.Text.Contains("打开失败") && message.Text.Contains("重新拖入"),"open failure");
		_Error=null;
		page.ExecuteCommand("OpenFile",a);
		Require(page.IsBusy && (bool)Prop(Window,"IsTaskBusy"),"pending task");
		var shell=Window.GetType().GetInterfaces().Single(t=>t.Name=="IShellBridge");
		var paths=(string[])shell.GetMethod("OtherDocumentPaths").Invoke(Window,new object[]{null});
		Require(paths.Contains(a) && paths.Contains(previous),"pending protection");
		Window.GetType().GetMethod("OpenStartupFiles",Instance).Invoke(Window,new object[]{new[]{b}});
		Until(()=>!page.IsBusy && nav.SelectedIndex==8 && !(bool)Prop(Page(),"IsBusy"));
		Require(page.DocumentPath==a && (string)Prop(Page(),"DocumentPath")==b && ((TextBlock)Window.FindName("_StatusText")).Text==b,"forwarded paths");
		var plan=Selection(Field(page,"_pdf"),Prop(Field(page,"_pdf"),"Trailer"));
		var hash=Hash(b);
		Reject(()=>XmlExport.GetMethod("Save",Instance).Invoke(plan,new object[]{page,Hash(a),b,new Func<bool>(()=>true)}),"hidden document");
		Require(Hash(b)==hash,"forwarded hash");
		nav.SelectedIndex=10;
		Require(page.DocumentPath==a,"preserve existing inspector");
		Console.WriteLine("PASS open failure, pending paths, forwarding, hidden XML conflict and re-entry");
	}
	static void InspectInsert(InspectorPage page) {
		var file=Sample("insert.pdf","Insert",12);
		var hash=Hash(file);
		page.ExecuteCommand("OpenFile",file);
		Until(()=>!page.IsBusy);
		var pdf=Field(page,"_pdf");
		var first=Child(((Array)Field(pdf,"_rootObjects")).GetValue(1),"第1页");
		Require(Child(first,"MediaBox")!=null,"load first page dictionary");
		var values=new[]{"Before","Name1","12.5","","",""};
		for(int i=0;i<values.Length;i++) {
			var key="Custom"+i;
			Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
				var dialog=Window.OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
				((TextBox)dialog.FindName("_Name")).Text=key;
				((ComboBox)dialog.FindName("_Kind")).SelectedIndex=i;
				((TextBox)dialog.FindName("_Value")).Text=values[i];
				((CheckBox)dialog.FindName("_Indirect")).IsChecked=i>=4;
				((Button)dialog.FindName("_Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				if(dialog.IsVisible) {
					Console.WriteLine("insert "+key+" "+((TextBlock)dialog.FindName("_Error")).Text);
					dialog.Close();
				}
			}));
			page.GetType().GetMethod("AddChildNode",Instance).Invoke(page,new[]{first});
			Require(Child(first,key)!=null,"insert "+i);
		}
		Put(page,Child(first,"Custom0"),"After");
		Put(page,Child(first,"Custom1"),"Name2");
		Put(page,Child(first,"Custom2"),"13.5");
		Put(page,Child(first,"Custom3"),"true");
		page.GetType().GetMethod("DeleteNode",Instance).Invoke(page,new[]{Child(first,"MediaBox")});
		InspectSave(page,Path.GetFullPath("inserted.pdf"),true,false);
		using(var reader=new PdfReader("inserted.pdf")) {
			var dict=reader.GetPageN(1);
			Require(dict.GetAsArray(PdfName.MEDIABOX)!=null && dict.GetAsString(new PdfName("Custom0")).ToUnicodeString()=="After"
				&& dict.GetAsName(new PdfName("Custom1")).ToString()=="/Name2" && dict.GetAsNumber(new PdfName("Custom2")).DoubleValue==13.5
				&& dict.GetAsBoolean(new PdfName("Custom3")).BooleanValue,"stored scalar types");
			Require(dict.Get(new PdfName("Custom4")) is PdfIndirectReference && dict.GetAsDict(new PdfName("Custom4"))!=null
				&& dict.Get(new PdfName("Custom5")) is PdfIndirectReference && dict.GetAsArray(new PdfName("Custom5"))!=null,"indirect containers");
		}
		Require(Hash(file)==hash,"insert source");
		Console.WriteLine("PASS six insert types, four edits, indirect containers and protected MediaBox");
	}
	static void CheckViewer(InspectorPage page,object node,Action<Window> inspect) {
		Exception failure=null;
		bool seen=false;
		Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var viewer=Window.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
			if(viewer==null)return;
			seen=true;
			try { inspect(viewer); }
			catch(Exception ex) { failure=ex; }
			finally { viewer.Close(); }
		}));
		page.GetType().GetMethod("ViewStream",Instance).Invoke(page,new[]{node});
		if(failure!=null)throw failure;
		Require(seen,"viewer");
	}
	static void InspectStreams(InspectorPage page,int lines) {
		var path=Path.GetFullPath("streams"+lines+".pdf");
		using(var doc=new iTextSharp.text.Document()) {
			var writer=PdfWriter.GetInstance(doc,File.Open(path,FileMode.CreateNew));
			doc.Open();
			var c=writer.DirectContent;
			var form=c.CreateTemplate(50,50);
			form.Rectangle(2,3,14,15);
			form.Stroke();
			c.AddTemplate(form,10,10);
			c.AddImage(iTextSharp.text.Image.GetInstance(1,1,3,8,new byte[]{11,80,200}),10,0,0,10,60,60);
			c.SetLiteral(String.Concat(Enumerable.Repeat("100.125 200.25 300.5 400.75 re\n",lines)));
		}
		var hash=Hash(path);
		page.ExecuteCommand("OpenFile",path);
		Until(()=>!page.IsBusy);
		var pdf=Field(page,"_pdf");
		var first=Child(((Array)Field(pdf,"_rootObjects")).GetValue(1),"第1页");
		var content=Child(first,"Contents");
		var resources=Child(Child(first,"Resources"),"XObject");
		var children=((System.Collections.IEnumerable)Prop(resources,"Children")).Cast<object>().ToArray();
		var image=children.Single(n=>Prop(n,"Type").ToString()=="Image");
		var formNode=children.Single(n=>Prop(n,"Type").ToString()=="Form");
		using(var reader=new PdfReader(path)) {
			var dict=reader.GetPageN(1);
			var xobjects=dict.GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
			foreach(var node in new[]{content,formNode,image}) {
				var stream=(PRStream)(node==content?dict.GetDirectObject(PdfName.CONTENTS):
					xobjects.GetDirectObject(new PdfName((string)Prop(node,"Name"))));
				var raw=PdfReader.GetStreamBytesRaw(stream);
				var decoded=PdfReader.GetStreamBytes(stream);
				if(node==content)Require(!raw.SequenceEqual(decoded),"compressed stream required");
				if(node==image) {
					using(var img=((MuPDF.Document)Prop(pdf,"Document")).LoadImage((MuPDF.PdfReference)Prop(node,"Value")))
					using(var buffer=img.GetCompressedBuffer())
					using(var data=buffer.Open())
						decoded=data.ReadAll();
				}
				foreach(bool decode in new[]{false,true}) foreach(bool hex in new[]{false,true}) {
					var file=Path.GetFullPath("stream"+lines+Prop(node,"Name")+decode+(hex?".txt":".bin"));
					page.GetType().GetMethod("SaveStream",Instance).Invoke(page,new object[]{node,file,decode,hex});
					var expected=decode?decoded:raw;
					if(hex)Require(String.Concat(File.ReadAllText(file).Where(ch=>!Char.IsWhiteSpace(ch)))==BitConverter.ToString(expected).Replace("-",""),file);
					else Require(File.ReadAllBytes(file).SequenceEqual(expected),file);
				}
			}
		}
		if(lines<100)CheckViewer(page,image,delegate(Window w) {
			var tools=(WrapPanel)((DockPanel)w.Content).Children[0];
			foreach(Button button in tools.Children) {
				if(button.Content.ToString().StartsWith("保存"))Choose(Path.GetFullPath("test.png"),()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
				else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			}
			using(var bitmap=new System.Drawing.Bitmap("test.png")) {
				var pixel=bitmap.GetPixel(0,0);
				Require(bitmap.Width==1 && bitmap.Height==1 && pixel.R==11 && pixel.G==80 && pixel.B==200,"image content "+pixel);
			}
		});
		foreach(var node in new[]{formNode,content}) {
			var timer=Stopwatch.StartNew();
			using(var process=Process.GetCurrentProcess()) {
				var handles=process.HandleCount;
				var bytes=process.PrivateMemorySize64;
				CheckViewer(page,node,delegate(Window w) {
					var tools=(WrapPanel)((DockPanel)w.Content).Children[0];
					var combo=(ComboBox)tools.Children[0];
					for(int i=0;i<4;i++) {
						combo.SelectedIndex=i;
						var plain=(TextBox)Field(w,"_Plain");
						Require(plain.IsReadOnly && plain.Text.Length>0,"text encoding "+i);
					}
					((Button)tools.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
					w.UpdateLayout();
					var list=FindChild<ListBox>(w);
					Require(list!=null && list.Items.Count>=2,"formatted stream");
					var last=list.Items.Count-1;
					list.ScrollIntoView(list.Items[last]);
					Until(()=>list.ItemContainerGenerator.ContainerFromIndex(last)!=null);
					var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(last);
					Require(((TextBlock)row.Content).Inlines.Count>0,"color spans");
					if(lines>10000 && node==content)Require(last>10000 && list.ItemContainerGenerator.ContainerFromIndex(0)==null,"virtualization");
					Console.WriteLine("formatted rows="+list.Items.Count);
				});
				process.Refresh();
				Console.WriteLine("viewer ms="+timer.ElapsedMilliseconds+" private delta="+(process.PrivateMemorySize64-bytes)+" handles delta="+(process.HandleCount-handles));
			}
		}
		Require(Hash(path)==hash && !page.IsDirty,"stream source changed");
		Console.WriteLine("PASS raw/decoded hex/binary page, Form and image "+lines);
	}
	static readonly Type XmlExport=typeof(App).Assembly.GetType("PDFPatcher.Services.InspectorXmlExport",true);
	static object Selection(object pdf,params object[] nodes) {
		return Activator.CreateInstance(XmlExport,Instance,null,new object[]{pdf,nodes.Cast<DocumentObject>().ToArray()},null);
	}
	static void Reject(Action action,string test) {
		try { action(); }
		catch(TargetInvocationException ex) {
			if(ex.InnerException is IOException || ex.InnerException is InvalidOperationException || ex.InnerException is InvalidDataException)return;
			throw;
		}
		throw new Exception("Accepted "+test);
	}
	static void InspectXml(InspectorPage page,int count) {
		var file=Sample("结构 & "+count+".pdf","测试<&>",count);
		var hash=Hash(file);
		page.ExecuteCommand("OpenFile",file);
		Until(()=>!page.IsBusy);
		var pdf=Field(page,"_pdf");
		var roots=(DocumentObject[])Field(pdf,"_rootObjects");
		var last=roots[roots.Length-2];
		var end=Child(last,"第"+count+"页");
		Require(roots.Length==(count==302?6:3),"root count");
		Func<object,string,string,Func<bool>,bool> save=(plan,path,version,current)=>
			(bool)XmlExport.GetMethod("Save",Instance).Invoke(plan,new object[]{page,version,path,current});
		Action<string,bool,string,object[]> check=(name,trailer,pages,nodes)=>{
			string target=Path.GetFullPath(name+count+".xml");
			var plan=Selection(pdf,nodes);
			var resolved=(DocumentObject[])XmlExport.GetMethod("Resolve",Instance).Invoke(plan,new[]{pdf});
			Require(resolved.Cast<object>().SequenceEqual(nodes),"resolve "+name);
			Require(save(plan,target,hash,()=>true),"save "+name);
			var doc=new XmlDocument();
			doc.Load(target);
			var root=doc.DocumentElement;
			Require(root.Name=="PDF信息" && root.GetAttribute("页数")==count.ToString()
				&& root.GetNamespaceOfPrefix("pdf")=="pdf:ContentXml" && (root.SelectSingleNode("Trailer/文档编录")!=null)==trailer
				&& doc.OuterXml.Contains("结构 &amp; ") && File.ReadAllText(target).Contains("encoding=\"utf-8\""),name+" root");
			var items=root.SelectNodes("页面").Cast<XmlElement>().ToArray();
			Require(String.Join(",",items.Select(x=>x.GetAttribute("页码")))==pages,name+" pages");
			foreach(var item in items) {
				Require(item.HasAttribute("资源编号") && item["MediaBox"]!=null && item.SelectSingleNode("命令//*[@文本='PAGE "+item.GetAttribute("页码")+"']")!=null,name+" content");
			}
			Console.WriteLine("PASS "+name+" "+items.Length+" page(s)");
		};
		if(count==302) {
			check("overlap",false,"301,302",new[]{end,last});
			var range=last.GetType().GetProperty("ExtensiveObject",Instance);
			var original=range.GetValue(last,null);
			try {
				range.SetValue(last,"301-303",null);
				Reject(()=>Selection(pdf,last),"invalid range");
			} finally { range.SetValue(last,original,null); }
		}
		else if(count==301) check("all",false,String.Join(",",Enumerable.Range(1,count)),new[]{last});
		else {
			var first=Child(last,"第1页");
			check("first",false,"1",new[]{first});
			check("last",false,"12",new[]{end});
			check("many",false,"1,5,12",new[]{end,Child(last,"第5页"),first});
			check("trailer",true,"",new[]{roots[0]});
			check("mixed",true,"1",new[]{first,roots[0]});
			Reject(()=>Selection(pdf),"empty");
			Reject(()=>Selection(pdf,first,roots.Last()),"mixed unsupported");
			var plan=Selection(pdf,first);
			var target=Path.GetFullPath("old.xml");
			File.WriteAllText(target,"OLD");
			using(var reader=new PdfReader(file)) {
				var saveType=typeof(App).Assembly.GetType("PDFPatcher.Services.DocumentSave");
				Reply=true;
				Prompt=null;
				using(var staged=(IDisposable)saveType.GetMethod("Confirm",BindingFlags.Static|BindingFlags.NonPublic)
					.Invoke(null,new object[]{page,file,target,false})) {
					Action<string> write=p=>File.WriteAllText(p,"<PDF信息/>");
					Action<string> verify=p=>XmlExport.GetMethod("Verify",Instance).Invoke(plan,new object[]{reader,file,p});
					try {
						saveType.GetMethod("SaveVerified",Instance).Invoke(staged,new object[]{write,verify});
						throw new Exception("invalid XML committed");
					}
					catch(TargetInvocationException ex){ Require(ex.GetBaseException() is InvalidDataException,"verification exception"); }
				}
				Require(File.ReadAllText(target)=="OLD","readback failure");
			}
			Prompt=null;
			Reject(()=>save(plan,file,hash,()=>true),"overwrite source");
			Reply=false;
			Prompt=null;
			Require(!save(plan,target,hash,()=>true) && Prompt!=null,"decline");
			Reply=true;
			Prompt=null;
			Reject(()=>save(plan,target,"outdated",()=>true),"version");
			Prompt=null;
			int visits=0;
			Reject(()=>save(plan,target,hash,()=>++visits<3),"selection changed");
			Prompt=null;
			using(File.OpenRead(target))Reject(()=>save(plan,target,hash,()=>true),"locked");
			Require(File.ReadAllText(target)=="OLD" && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"protected");
			Prompt=null;
			Require(save(plan,target,hash,()=>true) && Prompt!=null,"replace");
			Prompt=null;
		}
		Require(!page.IsDirty && Hash(file)==hash,"source unchanged");
	}
	static InspectorPage CloseInspector(InspectorPage page) {
		var nav=(ListBox)Window.FindName("_Navigation");
		var path=page.DocumentPath;
		var hash=Hash(path);
		EditInspector(page);
		Action close=delegate {
			Require((bool)Window.GetType().GetMethod("HandlePageKey",Instance).Invoke(Window,new object[]{
				System.Windows.Input.Key.F4,System.Windows.Input.ModifierKeys.Control}),"Ctrl+F4");
			Until(()=>!(bool)Field(Window,"_Closing"));
		};
		close();
		Require(Page()==page && page.IsDirty,"cancel close");
		CloseAnswer=true;
		Choose(null,close);
		Require(Page()==page && page.IsDirty,"cancel save on close");
		var other=Path.GetFullPath("forward.pdf");
		var otherHash=Hash(other);
		_Error=null;
		Choose(other,close);
		Require(_Error!=null && Page()==page && page.IsDirty && Hash(other)==otherHash,"protect hidden editor on close");
		_Error=null;
		CloseAnswer=false;
		close();
		Require(Page()!=page && Hash(path)==hash,"discard close");
		using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)) {}
		nav.SelectedIndex=7;
		var rename=Page();
		Confirm=message=>false;
		close();
		Require(Page()==rename,"cancel ordinary close");
		Confirm=message=>true;
		close();
		Confirm=null;
		nav.SelectedIndex=7;
		Require(Page()!=rename,"recreate ordinary page");
		nav.SelectedIndex=10;
		var reopened=(InspectorPage)Page();
		Require(reopened!=page,"recreate inspector");
		Until(()=>!reopened.IsBusy);
		reopened.ExecuteCommand("OpenFile",path);
		Require(reopened.IsBusy,"close during load");
		Waiting=false;
		close();
		Require(Waiting && Page()!=reopened,"wait for inspector load before close");
		using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)) {}
		Waiting=false;
		nav.SelectedIndex=10;
		reopened=(InspectorPage)Page();
		Until(()=>!reopened.IsBusy);
		return reopened;
	}
	protected static int RunInspector() {
		var app=new App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				((ListBox)Window.FindName("_Navigation")).SelectedIndex=10;
				Until(()=>true);
				var page=(InspectorPage)Page();
				var settings=(ExporterOptions)typeof(App).Assembly.GetType("PDFPatcher.AppContext").GetProperty("Exporter").GetValue(null,null);
				settings.Encoding="GB18030";
				settings.ExtractImages=settings.ExportBinaryStream=true;
				var dirs=Directory.GetDirectories(".");
				foreach(var count in new[]{12,301,302}) InspectXml(page,count);
				InspectorUi(page);
				InspectInsert(page);
				InspectStreams(page,4);
				InspectStreams(page,21000);
				InspectLifecycle(page);
				page=CloseInspector(page);
				Require(settings.Encoding=="GB18030" && settings.ExtractImages && settings.ExportBinaryStream
					&& !Directory.GetDirectories(".").Except(dirs).Any(),"global settings and sidecars");
				Console.WriteLine("PASS XML protection and options");
				page.ExecuteCommand("OpenFile",Sample("close-load.pdf","Close",500));
				Require(page.IsBusy,"closing load");
				Window.Close();
			}
			catch(Exception ex){
				Console.Error.WriteLine(ex);
				var page=Page() as InspectorPage;
				if(page!=null && !page.IsBusy)page.Dispose();
				app.Shutdown(1);
			}
		}));
		int code=app.Run();
		if(code==0) {
			Require(Waiting,"wait for loading");
			using(File.Open("close-load.pdf",FileMode.Open,FileAccess.Read,FileShare.None)) {}
			Console.WriteLine("PASS wait and release on exit during inspector load");
		}
		return code;
	}
}
