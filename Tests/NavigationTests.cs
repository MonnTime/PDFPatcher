using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using EditorControl = PDFPatcher.Views.Editor.EditorPage;
using PDFPatcher.Views.Controls;
using WF=System.Windows.Forms;
using PDFPatcher.Views.Inspector;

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
				foreach(Window f in Window.OwnedWindows) {
					if(f.GetType().Name!="ReaderOptionsDialog") continue;
					t.Stop();
					if(value==null) {
						Click((Button)f.FindName("_Reset"));
						f.Close();
						return;
					}
					((ComboBox)f.FindName("_BookmarkFontSizeBox")).Text=value;
					((CheckBox)f.FindName("_FullPageScrollBox")).IsChecked=true;
					((Button)f.FindName("_OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
					if(f.IsVisible) f.Close();
					return;
				}
			};
			t.Start();
			editor.ExecuteCommand("_Option");
		}
	}
	static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
	static void SettingsKey() {
		bool seen=false;
		Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Window.OwnedWindows.Cast<Window>().SingleOrDefault(x=>x.IsVisible);
			if(w==null)return;
			seen=w.GetType().Name=="PatcherOptionsDialog";
			w.Close();
		}));
		var handler=Window.GetType().GetMethod("HandlePageKey",Instance);
		Require((bool)handler.Invoke(Window,new object[]{Key.G,ModifierKeys.Control}) && seen,"Ctrl+G "+Page().GetType().Name);
	}
	static Window Search(EditorControl editor) {
		editor.ExecuteCommand("_SearchReplace");
		return Window.OwnedWindows.Cast<Window>().Single(f=>f.GetType().Name=="BookmarkSearchDialog" && f.IsVisible);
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
		var dialog=(Microsoft.Win32.OpenFileDialog)typeof(EditorControl).GetMethod("DocumentDialog",
			System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,new object[]{false});
		var editor=(EditorControl)Page();
		Choose(a,()=>Click(open));
		Until(()=>!editor.IsBusy);
		Require(status.Text==a,"Editor status");
		var list=(TreeView)Field(Field(editor,"_BookmarkBox"),"Tree");
		var size=list.FontSize;
		Options(editor,"19");
		int left=0;
		editor.Deselected+=delegate { left++; };
		var search=Search(editor);
		nav.SelectedIndex=4;
		Until(()=>true);
		var extract=(FrameworkElement)body.Content;
		var source=(FilePickerBox)extract.FindName("_Source");
		Console.WriteLine("font {0}->{1}, left={2}, search={3}, source={4}, status={5}, filter={6}",
			size,list.FontSize,left,search.IsVisible,source.Text,status.Text,dialog.Filter);
		Require(left==1 && !search.IsVisible && source.Files.SequenceEqual(new[]{a}) && status.Text!=a,"Leave");
		Require(list.FontSize*72/96==19 && dialog.Filter.Contains("*.pdf") && dialog.DefaultExt.TrimStart('.')=="pdf"
			&& source.FileFilter.Contains("*.pdf"),"Options/filter");
		Require(reset.IsEnabled && ((Button)extract.FindName("_Extract")).IsDefault,"Reset/default");
		Choose(b,()=>Click(open));
		var target=(FilePickerBox)extract.FindName("_Target");
		target.Text="keep.pdf";
		var model=extract.DataContext;
		Reply=false;
		Click(reset);
		Require(Prompt!=null && model==extract.DataContext,"Decline reset");
		Prompt=null;
		Reply=true;
		Window.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Window,new object[]{"_ResetOptions"});
		Require(Prompt!=null && model!=extract.DataContext,"Accept reset");
		for(int i=0;i<3;i++) {
			nav.SelectedIndex=8;
			Require(status.Text==a && !reset.IsEnabled,"Restore editor");
			search=Search(editor);
			nav.SelectedIndex=4;
			Require(left==i+2 && !search.IsVisible && source.Text==b && target.Text=="keep.pdf","Repeated switch");
			editor.DocumentPath=a;
			Require(status.Text!=a,"Hidden editor");
			var handlers=(Delegate)typeof(EditorControl).GetField("Deselected",Instance).GetValue(editor);
			Require(handlers.GetInvocationList().Length==1,"Search subscription");
		}
		Console.WriteLine("PASS search, options, source, reset and hidden editor");
		nav.SelectedIndex=3;
		var generator=(FrameworkElement)body.Content;
		var box=(FilePickerBox)generator.FindName("_Source");
		Require(box.Text==b && ((Button)generator.FindName("_Generate")).IsDefault,"Bookmark source/default");
		Choose(a,()=>Click(open));
		Require(box.Text==a,"Auto bookmark open");
		nav.SelectedIndex=2;
		Choose(b,()=>Click(open));
		nav.SelectedIndex=3;
		Require(box.Text==a,"Preserve bookmark input");
		nav.SelectedIndex=11;
		Require(!open.IsEnabled && !reset.IsEnabled,"Placeholder");
		nav.SelectedIndex=10;
		var inspector=(InspectorPage)Page();
		Choose(a,()=>Click(open));
		Until(()=>!inspector.IsBusy);
		Require(status.Text==a && ((TreeView)inspector.FindName("_Tree")).Items.Count==3,"Inspector roots");
		nav.SelectedIndex=4;
		Require(source.Text==b,"Preserve extraction");
		Console.WriteLine("PASS default button, inspector open and S10");
		nav.SelectedIndex=8;
		Choose(b,()=>Click(open));
		var second=(EditorControl)Page();
		Until(()=>!second.IsBusy);
		Options(second,"15");
		Options(second,null);
		Require((bool)Prop(Field(editor,"_ViewerBox"),"FullPageScroll") && (bool)Prop(Field(second,"_ViewerBox"),"FullPageScroll"),"all readers and reset cancellation");
		Require(second!=editor && list.FontSize==20 && ((TreeView)Field(Field(second,"_BookmarkBox"),"Tree")).FontSize==20,"All editors");
		var docs=(ComboBox)Window.FindName("_Documents");
		var changes=new System.Collections.Generic.List<string>();
		EventHandler<PDFPatcher.Common.EventArgs<object>> onChanged=delegate(object sender,PDFPatcher.Common.EventArgs<object> e) {
			Require(sender==Window && e.Data!=null && e.Data==body.Content && e.Data==Prop(Window,"ActivePage"),"Active page");
			var active=(FrameworkElement)e.Data;
			var action=(active.FindName("_Apply") ?? active.FindName("_Generate")) as Button;
			if(action!=null)Require(action.IsDefault,"Active button "+active.GetType().Name);
			changes.Add("selected");
		};
		Window.GetType().GetEvent("ActivePageChanged",Instance).GetAddMethod(true).Invoke(Window,new object[]{onChanged});
		EventHandler leave=delegate { changes.Add("left"); };
		second.Deselected+=leave;
		search=Search(second);
		docs.SelectedIndex=0;
		docs.SelectedIndex=0;
		Require(!search.IsVisible && status.Text==a && changes.SequenceEqual(new[]{"left","selected"}),"Document notifications");
		second.Deselected-=leave;
		for(int round=0;round<2;round++) {
			for(int i=0;i<12;i++) {
				changes.Clear();
				var previous=body.Content;
				var old=previous as InspectorPage;
				if(old!=null) old.Deselected+=leave;
				var previousEditor=previous as EditorControl;
				if(previousEditor!=null) previousEditor.Deselected+=leave;
				nav.SelectedIndex=i;
				Until(()=>true);
				Require(body.Content!=previous && changes.SequenceEqual(old==null && previousEditor==null?new[]{"selected"}:new[]{"left","selected"}),"S02 "+i);
				if(previousEditor!=null) previousEditor.Deselected-=leave;
				if(old!=null) old.Deselected-=leave;
				Require(open.IsEnabled==(i!=11) && reset.IsEnabled==(i==0 || i>=2 && i<=6),"Actions "+i);
			}
		}
		Console.WriteLine("PASS S02 two rounds, document selection and hidden options");
		nav.SelectedIndex=0;
		var patch=(FrameworkElement)body.Content;
		SettingsKey();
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
		Window.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Window,new object[]{"_Action"});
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
		Window.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Window,new object[]{"_Action"});
		Require(_Error!=null,"Extract default command");
		nav.SelectedIndex=3;
		_Error=null;
		Window.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Window,new object[]{"_Action"});
		Require(_Error!=null,"Bookmark default command");
		_Error=null;
		nav.SelectedIndex=9;
		var exchange=(FrameworkElement)body.Content;
		SettingsKey();
		Require(((Button)exchange.FindName("_Apply")).IsDefault,"Info default");
		Choose(a,()=>Click(open));
		Until(()=>exchange.IsEnabled && ((DataGrid)exchange.FindName("_Files")).Items.Count==1);
		nav.SelectedIndex=1;
		var merge=(FrameworkElement)body.Content;
		SettingsKey();
		var grid=(DataGrid)merge.FindName("_Files");
		Require(grid.Items.Count==0 && ((Button)merge.FindName("_Apply")).IsDefault,"Merge default");
		var mergeTarget=(FilePickerBox)merge.FindName("_Target");
		var handler=Window.GetType().GetMethod("HandlePageKey",Instance);
		Choose(b,()=>Require((bool)handler.Invoke(Window,new object[]{Key.D,ModifierKeys.Control}),"Ctrl+D"));
		Until(()=>merge.IsEnabled && grid.Items.Count==1);
		Console.WriteLine("PASS Ctrl+D");
		_Runner=Field(Window,"_Runner");
		foreach(var key in new[]{"^s","{ENTER}"}) {
			var path=key=="^s"?"keyboard.pdf":"enter.pdf";
			mergeTarget.Text=path;
			if(key=="^s") Require((bool)handler.Invoke(Window,new object[]{Key.S,ModifierKeys.Control}),"Ctrl+S");
			else {
				Window.Activate();
				var check=(CheckBox)merge.FindName("_Individual");
				Require(check.Focus(),"Enter focus");
				Until(()=>check.IsKeyboardFocused);
				var handle=new System.Windows.Interop.WindowInteropHelper(Window).Handle;
				PostMessage(handle,0x100,(IntPtr)13,(IntPtr)0x1c0001);
				PostMessage(handle,0x101,(IntPtr)13,(IntPtr)unchecked((int)0xc01c0001));
			}
			Until(()=>System.IO.File.Exists(path) && !(bool)Prop(_Runner,"IsBusy") && merge.IsEnabled);
			Console.WriteLine("PASS key "+key);
		}
		nav.SelectedIndex=8;
		grid.UnselectAll();
		Window.GetType().GetMethod("DocumentChanged",Instance).Invoke(Window,new object[]{inspector,null});
		Require(status.Text==a,"Hidden statistics");
		Console.WriteLine("PASS Enter, Ctrl+D, Ctrl+S and hidden status");
		Window.Close();
	}
}
