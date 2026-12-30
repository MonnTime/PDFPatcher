using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Views.Controls;
using WF=System.Windows.Forms;

class NavigationTests : SaveDocumentTests {
	[STAThread]
	static int Main() {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try { TestNavigation(app.MainWindow); }
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}

partial class SaveDocumentTests {
	static void Options(EditorControl editor,string value) {
		using(var t=new WF.Timer {Interval=150}) {
			t.Tick+=delegate {
				foreach(WF.Form f in WF.Application.OpenForms) {
					if(f.GetType().Name!="ReaderOptionForm") continue;
					t.Stop();
					((WF.Control)Field(f,"_BookmarkFontSizeBox")).Text=value;
					f.Close();
					return;
				}
			};
			t.Start();
			editor.ExecuteCommand("_Option");
		}
	}
	static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
	static WF.Form Search(EditorControl editor) {
		editor.ExecuteCommand("_SearchReplace");
		return WF.Application.OpenForms.Cast<WF.Form>().Single(f=>f.GetType().Name=="SearchBookmarkForm" && f.Visible);
	}
	protected static void TestNavigation(Window window) {
		Window=window;
		Dialogs.Current=new SaveDocumentTests();
		var a=Sample("A.pdf","A",12);
		var b=Sample("B.pdf","B",2);
		var nav=(ListBox)Window.FindName("_Navigation");
		var body=(ContentControl)Window.FindName("_ContentHost");
		var status=(TextBlock)Window.FindName("_StatusText");
		var open=(Button)Window.FindName("_OpenFileButton");
		var reset=(Button)Window.FindName("_ResetPageButton");
		var main=(WF.Form)Field(Window,"_LegacyMainForm");
		var dialog=(WF.OpenFileDialog)Field(main,"_OpenPdfDialog");
		var editor=(EditorControl)Page();
		Choose(a,()=>Click(open));
		Until(()=>!editor.IsBusy);
		Require(status.Text==a,"Editor status");
		var list=(WF.Control)Field(editor,"_BookmarkBox");
		var size=list.Font.Size;
		Options(editor,"19");
		int left=0;
		editor.Deselected+=delegate { left++; };
		var search=Search(editor);
		nav.SelectedIndex=4;
		Until(()=>true);
		var extract=(FrameworkElement)body.Content;
		var source=(FilePickerBox)extract.FindName("_Source");
		Console.WriteLine("font {0}->{1}, left={2}, search={3}, source={4}, status={5}, filter={6}",
			size,list.Font.Size,left,search.Visible,source.Text,status.Text,dialog.Filter);
		Require(left==1 && !search.Visible && source.Files.SequenceEqual(new[]{a}) && status.Text!=a,"Leave");
		Require(list.Font.Size==19 && dialog.Filter.Contains("*.pdf") && dialog.DefaultExt=="pdf","Options/filter");
		Require(reset.IsEnabled && main.AcceptButton==null,"Reset/default");
		Choose(b,()=>Click(open));
		var target=(FilePickerBox)extract.FindName("_Target");
		target.Text="keep.pdf";
		var model=extract.DataContext;
		Reply=false;
		Click(reset);
		Require(Prompt!=null && model==extract.DataContext,"Decline reset");
		Prompt=null;
		Reply=true;
		main.GetType().GetMethod("ExecuteCommand",Instance).Invoke(main,new object[]{"_ResetOptions"});
		Require(Prompt!=null && model!=extract.DataContext,"Accept reset");
		for(int i=0;i<3;i++) {
			nav.SelectedIndex=8;
			Require(status.Text==a && !reset.IsEnabled,"Restore editor");
			search=Search(editor);
			nav.SelectedIndex=4;
			Require(left==i+2 && !search.Visible && source.Text==b && target.Text=="keep.pdf","Repeated switch");
			editor.DocumentPath=a;
			Require(status.Text!=a,"Hidden editor");
			var handlers=(Delegate)typeof(FunctionControl).GetField("Deselected",Instance).GetValue(editor);
			Require(handlers.GetInvocationList().Length==1,"Search subscription");
		}
		Console.WriteLine("PASS search, options, source, reset and hidden editor");
		nav.SelectedIndex=3;
		var generator=(FrameworkElement)body.Content;
		var box=(FilePickerBox)generator.FindName("_Source");
		Require(box.Text==b && ((Button)generator.FindName("_Generate")).IsDefault && main.AcceptButton==null,"Bookmark source/default");
		Choose(a,()=>Click(open));
		Require(box.Text==a,"Auto bookmark open");
		nav.SelectedIndex=2;
		Choose(b,()=>Click(open));
		nav.SelectedIndex=3;
		Require(box.Text==a,"Preserve bookmark input");
		nav.SelectedIndex=11;
		Require(!open.IsEnabled && !reset.IsEnabled && main.AcceptButton==null,"Placeholder");
		nav.SelectedIndex=10;
		var inspector=(DocumentInspectorControl)Page();
		Choose(a,()=>Click(open));
		Until(()=>!inspector.IsBusy);
		Require(status.Text==a && ((WF.ListView)Field(inspector,"_ObjectDetailBox")).Items.Count==3,"Inspector roots");
		nav.SelectedIndex=4;
		Require(source.Text==b,"Preserve extraction");
		Console.WriteLine("PASS default button, legacy open and S10");
		nav.SelectedIndex=8;
		Choose(b,()=>Click(open));
		var second=(EditorControl)Page();
		Until(()=>!second.IsBusy);
		Options(second,"15");
		Require(second!=editor && list.Font.Size==15 && ((WF.Control)Field(second,"_BookmarkBox")).Font.Size==15,"All editors");
		var docs=(ComboBox)Window.FindName("_Documents");
		var changes=new System.Collections.Generic.List<string>();
		EventHandler<PDFPatcher.Common.EventArgs<FunctionControl>> onChanged=delegate(object sender,PDFPatcher.Common.EventArgs<FunctionControl> e) {
			Require(e.Data==main.GetType().GetMethod("GetActiveFunctionControl",Instance).Invoke(main,null),"Active page");
			Require(main.AcceptButton==(e.Data==null?null:e.Data.DefaultButton),"Active button");
			changes.Add("selected");
		};
		main.GetType().GetEvent("FunctionControlChanged",Instance).GetAddMethod(true).Invoke(main,new object[]{onChanged});
		EventHandler leave=delegate { changes.Add("left"); };
		second.Deselected+=leave;
		search=Search(second);
		docs.SelectedIndex=0;
		docs.SelectedIndex=0;
		Require(!search.Visible && status.Text==a && changes.SequenceEqual(new[]{"left","selected"}),"Document notifications");
		second.Deselected-=leave;
		for(int round=0;round<2;round++) {
			for(int i=0;i<12;i++) {
				changes.Clear();
				var previous=body.Content;
				var old=previous.GetType().Name=="LegacyPageHost"?(FunctionControl)Page():null;
				if(old!=null) old.Deselected+=leave;
				nav.SelectedIndex=i;
				Until(()=>true);
				Require(body.Content!=previous && changes.SequenceEqual(old==null?new[]{"selected"}:new[]{"left","selected"}),"S02 "+i);
				if(old!=null) old.Deselected-=leave;
				Require(open.IsEnabled==(i!=11) && reset.IsEnabled==(i==0 || i>=2 && i<=6),"Actions "+i);
			}
		}
		Console.WriteLine("PASS S02 two rounds, document selection and hidden options");
		nav.SelectedIndex=0;
		var patch=(FrameworkElement)body.Content;
		var patchFiles=(DataGrid)patch.FindName("_Files");
		Require(patchFiles.Items.Count==0 && ((Button)patch.FindName("_Apply")).IsDefault,"Empty patch list");
		Choose(b,()=>Click(open));
		Until(()=>patch.IsEnabled && patchFiles.Items.Count==1);
		Require((string)Prop(patchFiles.Items[0],"FileName")=="B.pdf","Patch open");
		nav.SelectedIndex=7;
		Require(((DataGrid)((FrameworkElement)body.Content).FindName("_Files")).Items.Count==0,"Rename shared patch list");
		nav.SelectedIndex=0;
		Require(body.Content==patch && patchFiles.Items.Count==1,"Patch list lost");
		nav.SelectedIndex=6;
		var render=(FrameworkElement)body.Content;
		var input=(FilePickerBox)render.FindName("_Source");
		var output=(ComboBox)render.FindName("_Target");
		Require(input.Text==b,"Render preserved source "+input.Text);
		input.Text="";
		nav.SelectedIndex=3;
		nav.SelectedIndex=6;
		Require(input.Text==a && ((Button)render.FindName("_Render")).IsDefault,"Render source/default");
		Choose(b,()=>Click(open));
		Require(input.Text==b && output.Text==System.IO.Path.ChangeExtension(b,null),"Render auto folder");
		((CheckBox)render.FindName("_Merge")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		Prompt=null;
		Reply=true;
		Click(reset);
		Require(input.Text==b && output.Text=="" && ((CheckBox)render.FindName("_Merge")).IsChecked==false
			&& ((ComboBox)render.FindName("_Mask")).Text=="0000","Reset render");
		input.Text="";
		_Error=null;
		main.GetType().GetMethod("ExecuteCommand",Instance).Invoke(main,new object[]{"_Action"});
		Require(_Error!=null,"Render default command");
		nav.SelectedIndex=5;
		var images=(FrameworkElement)body.Content;
		input=(FilePickerBox)images.FindName("_Source");
		output=(ComboBox)images.FindName("_Target");
		Require(input.Text==b,"Extract preserved source");
		input.Text="";
		nav.SelectedIndex=3;
		nav.SelectedIndex=5;
		Require(input.Text==a && ((Button)images.FindName("_Extract")).IsDefault,"Extract source/default");
		Choose(b,()=>Click(open));
		Require(input.Text==b && output.Text==System.IO.Path.ChangeExtension(b,null),"Extract auto folder");
		((CheckBox)images.FindName("_Merge")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		Prompt=null;
		Reply=true;
		Click(reset);
		Require(input.Text==b && output.Text=="" && ((CheckBox)images.FindName("_Merge")).IsChecked==false
			&& ((ComboBox)images.FindName("_Mask")).Text=="0000","Reset extract");
		input.Text="";
		_Error=null;
		main.GetType().GetMethod("ExecuteCommand",Instance).Invoke(main,new object[]{"_Action"});
		Require(_Error!=null,"Extract default command");
		nav.SelectedIndex=3;
		_Error=null;
		main.GetType().GetMethod("ExecuteCommand",Instance).Invoke(main,new object[]{"_Action"});
		Require(_Error!=null,"Bookmark default command");
		_Error=null;
		nav.SelectedIndex=9;
		var exchange=(FrameworkElement)body.Content;
		Require(((Button)exchange.FindName("_Apply")).IsDefault && main.AcceptButton==null,"Info default");
		Choose(a,()=>Click(open));
		Until(()=>exchange.IsEnabled && ((DataGrid)exchange.FindName("_Files")).Items.Count==1);
		nav.SelectedIndex=1;
		var auto=(FunctionControl)Page();
		// 在剩余托管页隔离按键路由，避免实际启动导入。
		auto.DefaultButton.Click-=(EventHandler)Delegate.CreateDelegate(typeof(EventHandler),auto,
			auto.GetType().GetMethod("_ImportButton_Click",Instance));
		int clicks=0;
		auto.DefaultButton.Click+=delegate { clicks++; };
		var enter=typeof(FunctionControl).GetMethod("ProcessDialogKey",Instance);
		Require((bool)enter.Invoke(auto,new object[]{WF.Keys.Enter}) && clicks==1,"Enter action");
		var key=typeof(FunctionControl).GetMethod("ProcessCmdKey",Instance);
		Choose(b,()=>key.Invoke(auto,new object[]{new WF.Message(),WF.Keys.Control|WF.Keys.D}));
		Until(()=>!((System.ComponentModel.BackgroundWorker)Field(auto,"_AddDocumentWorker")).IsBusy);
		Require(((WF.ListView)Field(auto,"_ItemList")).Items.Count==1,"Ctrl+D");
		Require((bool)key.Invoke(auto,new object[]{new WF.Message(),WF.Keys.Control|WF.Keys.S}) && clicks==2,"Ctrl+S");
		nav.SelectedIndex=8;
		main.GetType().GetMethod("SetPageStatus",Instance).Invoke(main,new object[]{auto,"hidden"});
		Require(status.Text==a,"Hidden statistics");
		Console.WriteLine("PASS Enter, Ctrl+D, Ctrl+S and hidden status");
		Window.Close();
	}
}
