using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;

class UndoBranchTests : SaveDocumentTests {
	[STAThread]
	static int Main() { return RunUndoBranch(); }
}

partial class SaveDocumentTests {
	static int prompts;
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		Console.WriteLine(message);
		prompts++;
		return null;
	}
	static void Branch() {
		var source=Sample("source.pdf","undo",12);
		var before=Hash(source);
		var xml=Path.GetFullPath("saved.xml");
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
		var editor=(EditorControl)Page();
		editor.ExecuteCommand("OpenFile",source);
		Until(()=>!editor.IsBusy);
		var controller=Field(editor,"_controller");
		var model=Prop(controller,"Model");
		var first=(BookmarkElement)((PdfInfoXmlDocument)Prop(model,"Document")).Bookmarks[0];
		var original=first.Title;
		Edit(editor,"Saved");
		Choose(xml,()=>editor.ExecuteCommand("_SaveBookmark"));
		Require(!editor.IsDirty && first.Title=="Saved" && _Error==null,"save");
		var saved=Hash(xml);
		controller.GetType().GetMethod("Undo",Instance).Invoke(controller,new object[]{1});
		Require(editor.IsDirty && first.Title==original,"undo past save");
		// 使用和 Edit 相同的标题列，先记录关闭行为，再断言修改标记。
		var list=(System.Windows.Forms.ListView)Field(editor,"_BookmarkBox");
		var column=Prop(list,"BookmarkNameColumn");
		column.GetType().GetMethod("PutValue",Instance).Invoke(column,new object[]{first,"Different"});
		var dirty=editor.IsDirty;
		var disk=new PdfInfoXmlDocument();
		disk.Load(xml);
		var title=((BookmarkElement)disk.Bookmarks[0]).Title;
		Require(title=="Saved" && first.Title=="Different","branch titles");
		Console.WriteLine("disk={0} memory={1} dirty={2}",title,first.Title,dirty);
		((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!(bool)Field(Window,"_Closing"));
		var kept=Page()==editor;
		Console.WriteLine("prompts={0} retained={1} sourceUnchanged={2} xmlUnchanged={3}",prompts,kept,Hash(source)==before,Hash(xml)==saved);
		Require(dirty && prompts==1 && kept && editor.IsDirty && first.Title=="Different"
			&& Hash(source)==before && Hash(xml)==saved && _Error==null,"branch close must be cancellable");
		Reply=true;
		Prompt=null;
		using(File.Open(xml,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) editor.ExecuteCommand("_SaveBookmark");
		Require(_Error!=null && editor.IsDirty && Hash(xml)==saved,"failed save preserves branch");
		_Error=Prompt=null;
		editor.ExecuteCommand("_SaveBookmark");
		disk.Load(xml);
		Require(!editor.IsDirty && ((BookmarkElement)disk.Bookmarks[0]).Title=="Different" && _Error==null,"resave");
		Console.WriteLine("PASS undo branch, cancel and resave");
		Action<int> undo=n=>controller.GetType().GetMethod("Undo",Instance).Invoke(controller,new object[]{n});
		Edit(editor,"After save");
		undo(1);
		Require(!editor.IsDirty && first.Title=="Different","return to reachable save point");
		Edit(editor,"Second");
		Edit(editor,"Third");
		Prompt=null;
		editor.ExecuteCommand("_SaveBookmark");
		Require(!editor.IsDirty && _Error==null,"third saved");
		undo(2);
		Require(editor.IsDirty && first.Title=="Different","two undos");
		Edit(editor,"Branch two");
		Edit(editor,"Branch three");
		Edit(editor,"Branch four");
		undo(1);
		Require(editor.IsDirty && first.Title=="Branch three","old depth stays dirty");
		var nav=(ListBox)Window.FindName("_Navigation");
		nav.SelectedIndex=10;
		Until(()=>Page()!=editor);
		Window.Close();
		Until(()=>!(bool)Field(Window,"_Closing"));
		Require(Window.IsVisible && prompts==2 && editor.IsDirty && _Error==null,"hidden cancel");
		nav.SelectedIndex=8;
		Require(Page()==editor,"return");
		Prompt=null;
		editor.ExecuteCommand("_SaveBookmark");
		Require(!editor.IsDirty && _Error==null,"final save");
		((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!(bool)Field(Window,"_Closing"));
		Require(Page()!=editor && prompts==2,"clean close");
		var reopened=(EditorControl)Page();
		reopened.ExecuteCommand("OpenFile",xml);
		Until(()=>!reopened.IsBusy);
		var current=Prop(Field(reopened,"_controller"),"Model");
		var loaded=(PdfInfoXmlDocument)Prop(current,"Document");
		Require(!reopened.IsDirty && !(bool)Prop(Prop(current,"Undo"),"CanUndo")
			&& ((BookmarkElement)loaded.Bookmarks[0]).Title=="Branch three" && Hash(source)==before,"reopen");
		Console.WriteLine("PASS reachable save, multi-step branch, hidden exit cancel, clean close and reopen");
	}
	protected static int RunUndoBranch() {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				Branch();
				Window.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
