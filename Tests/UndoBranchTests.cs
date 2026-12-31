using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using iTextSharp.text.pdf;
using WF = System.Windows.Forms;

class UndoBranchTests : SaveDocumentTests {
	[STAThread]
	static int Main() { return RunUndoBranch(); }
}

partial class SaveDocumentTests {
	static int prompts;
	static void Label(EditorControl editor, string button) {
		var view=editor.GetType().GetInterface("IEditView");
		view.GetMethod("ShowPageLabel").Invoke(editor,new object[]{1});
		var form=(WF.Form)Field(editor,"_labelForm");
		Require(form.Visible,"label form");
		if(button=="_OkButton") {
			((WF.Control)Field(form,"_PrefixBox")).Text="New-";
			((WF.ComboBox)Field(form,"_NumericStyleBox")).SelectedIndex=1;
		}
		var action=(WF.Button)Field(form,button);
		Require(action.Enabled,"label button");
		action.PerformClick();
		Require(!form.Visible,"label command");
	}
	static void LabelSave() {
		var source=Path.GetFullPath("label.pdf");
		using(var reader=new PdfReader(Sample("base.pdf","labels",12)))
		using(var stamper=new PdfStamper(reader,File.Create(source))) {
			var labels=new PdfPageLabels();
			labels.AddPageLabel(1,PdfPageLabels.DECIMAL_ARABIC_NUMERALS,"Old-",1);
			stamper.Writer.PageLabels=labels;
		}
		var hash=Hash(source);
		using(var reader=new PdfReader(source)) Require(PdfPageLabels.GetPageLabels(reader)[0]=="Old-1","input label");
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
		((EditorControl)Page()).ExecuteCommand("OpenFile",source);
		var editor=(EditorControl)Page();
		Until(()=>!editor.IsBusy);
		Require(editor.DocumentPath==source,"actual active source "+editor.DocumentPath);
		var model=Prop(Field(editor,"_controller"),"Model");
		var doc=(PdfInfoXmlDocument)Prop(model,"Document");
		Edit(editor,"Before labels");
		var unchanged=Path.GetFullPath("unchanged.pdf");
		Save(editor,unchanged);
		using(var reader=new PdfReader(unchanged)) {
			var values=PdfPageLabels.GetPageLabels(reader);
			Require(values!=null && values[0]=="Old-1" && values[11]=="Old-12","preserve unchanged labels");
			Console.WriteLine("PASS title only: first={0}",values[0]);
		}
		Until(()=>!editor.IsBusy);
		Label(editor,"_CancelButton");
		Require(!editor.IsDirty,"cancel label");
		Label(editor,"_OkButton");
		Require(doc.PageLabels.Count==1 && ((PageLabelElement)doc.PageLabels[0]).PrefixLabel=="New-","edited label");
		var dirty=editor.IsDirty;
		Console.WriteLine("changed label dirty={0}",dirty);
		Edit(editor,"Label test");
		var txt=Path.GetFullPath("labels.txt");
		Choose(txt,()=>editor.ExecuteCommand("_SaveAsInfoFile"));
		var exported=editor.IsDirty;
		Require(File.ReadAllText(txt).Contains("Label test") && !File.ReadAllText(txt).Contains("New-"),"simple TXT");
		Console.WriteLine("TXT omits label, dirty={0}",exported);
		Edit(editor,"Before change");
		var changed=Path.GetFullPath("changed.pdf");
		Save(editor,changed);
		using(var reader=new PdfReader(changed)) {
			var values=PdfPageLabels.GetPageLabels(reader);
			Require(values!=null && values[0]=="New-I" && values[11]=="New-XII","save changed labels");
			Console.WriteLine("PASS edited: first={0}",values[0]);
		}
		Until(()=>!editor.IsBusy);
		Label(editor,"_RemoveLabelButton");
		Require(doc.PageLabels.Count==0 && (int)Prop(Prop(model,"PageLabels"),"Count")==0,"removed label");
		var deletionDirty=editor.IsDirty;
		Console.WriteLine("deleted last label dirty={0}",deletionDirty);
		Edit(editor,"After deletion");
		var output=Path.GetFullPath("deleted.pdf");
		Save(editor,output);
		bool removed;
		using(var reader=new PdfReader(output)) {
			removed=!reader.Catalog.Contains(PdfName.PAGELABELS);
			Console.WriteLine("labels in memory=0, output first={0}, dirty={1}",removed?"none":PdfPageLabels.GetPageLabels(reader)[0],editor.IsDirty);
		}
		Until(()=>!editor.IsBusy);
		Label(editor,"_OkButton");
		Require(doc.PageLabels.Count==1,"re-added");
		Require(Page()==editor,"active before close");
		((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!(bool)Field(Window,"_Closing"));
		Console.WriteLine("label close prompts={0} retained={1} sourceUnchanged={2} dirty={3} error={4}",prompts,Page()==editor,Hash(source)==hash,editor.IsDirty,_Error);
		Require(prompts==1 && Page()==editor && Hash(source)==hash && dirty && exported && removed && deletionDirty,"label persistence and close");
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
		Field(editor,"_controller").GetType().GetMethod("Undo",Instance).Invoke(Field(editor,"_controller"),new object[]{1});
		Require(!editor.IsDirty && doc.PageLabels.Count==0,"undo re-added label");
	}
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
				prompts=0;
				LabelSave();
				Window.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
