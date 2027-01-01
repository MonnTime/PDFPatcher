using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using EditorControl = PDFPatcher.Views.Editor.EditorPage;
using iTextSharp.text.pdf;
using WF = System.Windows.Forms;

class EditorDocumentTests : ExtractPageTests, IDialogService
{
	static Window Window;
	static ComboBox Documents;
	static bool Discard;
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		if(message.Contains("任务尚未结束")) return true;
		Require(message.Contains("放弃"), message);
		return Discard ? (bool?)false : null;
	}
	static object Field(object o, string name) { return o.GetType().GetField(name, Instance).GetValue(o); }
	static object Prop(object o, string name) { return o.GetType().GetProperty(name, Instance).GetValue(o, null); }
	static EditorControl Current {
		get { return (EditorControl)((ContentControl)Window.FindName("_ContentHost")).Content; }
	}
	static FrameworkElement Tree(EditorControl e) { return (FrameworkElement)Field(e, "_BookmarkBox"); }
	static object Item(EditorControl e,int index) { return Tree(e).GetType().GetMethod("GetBookmark").Invoke(Tree(e),new object[]{index}); }
	static object Model(EditorControl e) { return Prop(Field(e,"_controller"), "Model"); }
	static void Until(Func<bool> done) {
		var timer = Stopwatch.StartNew();
		do {
			Window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
			Require(timer.ElapsedMilliseconds < 15000, "Timeout");
		} while (!done());
	}
	static void Forward(params string[] paths) {
		using (var p = Process.Start(Path.GetFullPath("PDFPatcher.exe"), "\"" + string.Join("\" \"", paths) + "\"")) {
			Until(() => p.HasExited);
			Require(p.ExitCode == 0, "Forward");
		}
	}
	static void CloseOne() {
		((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>!(bool)Field(Window,"_Closing"));
	}
	static EditorControl Check(int index, string file, int pages, int count) {
		Documents.SelectedIndex = index;
		var e = Current;
		Until(() => !e.IsBusy);
		var viewer = Field(e, "_ViewerBox");
		Require(e.DocumentPath == file && Prop(Prop(viewer,"Document"),"FilePath").ToString() == file
			&& (int)Prop(viewer,"TotalPageCount") == pages && (int)Tree(e).GetType().GetMethod("GetItemCount").Invoke(Tree(e),null)==count, file);
		Console.WriteLine("Checked {0}: {1} pages, {2} bookmarks", Path.GetFileName(file), pages, count);
		return e;
	}
	static void Edit(EditorControl editor, string title) {
		EditTitle(editor,title);
		Require(editor.IsDirty, "Edit");
	}
	static void Save(string name, int pages) {
		var e = Current;
		string dest = Path.GetFullPath(name);
		bool shown = false;
		using (var timer = new WF.Timer { Interval = 50 }) {
			timer.Tick += delegate {
				foreach (Window form in Window.OwnedWindows) {
					if (form.GetType().Name != "SavePdfDialog") continue;
					timer.Stop();
					shown = ((PDFPatcher.Views.Controls.FilePickerBox)form.FindName("_SourceFileBox")).Text == e.DocumentPath;
					((CheckBox)form.FindName("_OverwriteBox")).IsChecked = false;
					((PDFPatcher.Views.Controls.FilePickerBox)form.FindName("_TargetFileBox")).Text = dest;
					((Button)form.FindName("_OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
					if(form.IsVisible) form.Close();
					return;
				}
			};
			timer.Start();
			e.ExecuteCommand("_SavePDF");
		}
		Require(shown, "Source");
		Until(() => !e.IsBusy && !(bool)Prop(Window,"IsWorkerBusy"));
		Require(!e.IsDirty && (string)Prop(Model(e),"LastSavedPdfPath") == dest, "Save " + name);
		using (var pdf = new PdfReader(dest)) {
			Require(pdf.NumberOfPages == pages && !pdf.IsRebuilt(), name);
			Require(pdf.Catalog.Get(new PdfName("PDFPatcher")).ToString()==ProductVersion,"PDF version");
			CheckProducer(pdf);
		}
		Console.WriteLine("Saved " + name);
	}
	static void Test() {
		string a = Sample("A.pdf","A",12), b = Sample("B.pdf","B",2);
		string ha = Hash(a), hb = Hash(b);
		Forward(a,b);
		Require(Documents.Items.Count == 2 && Current.DocumentPath == b, "A/B");
		var first = Check(0,a,12,3);
		var viewer = Field(first,"_ViewerBox");
		viewer.GetType().GetProperty("LiteralZoom").SetValue(viewer,"125%",null);
		viewer.GetType().GetProperty("CurrentPageNumber").SetValue(viewer,4,null);
		Until(() => (int)Prop(viewer,"CurrentPageNumber") == 4 && (string)Prop(viewer,"LiteralZoom") == "125%");
		var controller = Field(first,"_controller");
		var registry=controller.GetType().Assembly.GetType("PDFPatcher.Functions.Editor.EditorCommands")
			.GetField("__Commands",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null);
		var commands=(System.Collections.IDictionary)Field(registry,"_container");
		var groups=new System.Collections.Generic.Dictionary<string,int>();
		foreach(object command in commands.Values) {
			string name=command.GetType().Name.Split('`')[0];
			if(!groups.ContainsKey(name))groups[name]=0;
			groups[name]++;
		}
		Require(groups.Count==24 && groups["ViewerCommand"]==21 && groups["QuickSelectCommand"]==10
			&& groups["BookmarkMarkerCommand"]==14 && groups["SaveDocumentCommand"]==5,"command registry");
		Console.WriteLine("PASS registered commands "+commands.Count+" across "+groups.Count+" files");
		var view=Prop(controller,"View");
		var contract=view.GetType().Assembly.GetType("PDFPatcher.Functions.Editor.IEditView");
		var bookmarks=contract.GetProperty("Bookmark").GetValue(view,null);
		var reader=contract.GetProperty("Viewer").GetValue(view,null);
		Require(reader==viewer && !(bookmarks is WF.Control),"view adapters");
		first.ExecuteCommand("_SelectAll");
		Require((int)Prop(bookmarks,"SelectionCount")==3,"all bookmarks");
		first.ExecuteCommand("_SelectNone");
		Tree(first).GetType().GetMethod("SelectObject").Invoke(Tree(first),new[]{Item(first,1)});
		var selected=Prop(bookmarks,"FirstSelected");
		Require(selected==Item(first,1) && selected==Prop(bookmarks,"Focused"),"focused bookmark");
		first.ExecuteCommand("_BookmarkBoldButton");
		Require(first.IsDirty && ((MenuItem)Field(first,"_UndoButton")).IsEnabled,"style undo enabled");
		var panel=Tree(first);
		var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(panel),0,Key.F12){RoutedEvent=Keyboard.KeyDownEvent};
		panel.RaiseEvent(key);
		Require(key.Handled,"F12 routed from bookmark tree");
		Require(panel.Visibility==Visibility.Collapsed,"collapse A");
		var other=Check(1,b,2,0);
		var otherPanel=Tree(other);
		var hidden=otherPanel.Visibility;
		other.ExecuteCommand("_ShowBookmarks");
		Require(panel.Visibility==Visibility.Collapsed && otherPanel.Visibility!=hidden && !other.IsDirty,"independent panels");
		other.ExecuteCommand("_ApplyOptions");
		Require(otherPanel.Visibility==hidden && panel.Visibility==Visibility.Collapsed,"apply to B");
		Check(0,a,12,3);
		first.ExecuteCommand("_ApplyOptions");
		Require(panel.IsVisible && Prop(bookmarks,"FirstSelected")==selected,"restore A selection");
		controller.GetType().GetMethod("Undo",Instance).Invoke(controller,new object[]{1});
		Require(!first.IsDirty && !other.IsDirty && !((MenuItem)Field(first,"_UndoButton")).IsEnabled,"undo style in A");
		first.ExecuteCommand("_SelectNone");
		Console.WriteLine("PASS selection, style, undo, reader and bookmark options per document");
		Edit(first,"Edited");
		CloseOne();
		Require(Current == first && first.IsDirty, "Decline");
		var second = Check(1,b,2,0);
		Require(!second.IsDirty && Prop(Model(first),"Undo") != Prop(Model(second),"Undo"), "Isolation");
		Forward(b,a.ToUpperInvariant(),a);
		Require(Current == first && Documents.Items.Count == 2 && first.IsDirty, "Duplicate");
		controller.GetType().GetMethod("Undo", Instance).Invoke(controller, new object[]{1});
		Require(!first.IsDirty && !second.IsDirty, "Undo");
		Edit(first,"SavedTitle");
		Save("first.pdf",12);
		Check(1,b,2,0);
		Require(Prop(Model(second),"LastSavedPdfPath") == null,"Inherited target");
		Save("second.pdf",2);
		Require((string)Prop(Model(first),"LastSavedPdfPath") == Path.GetFullPath("first.pdf"),"Changed target");
		Current.ExecuteCommand("OpenFile",Path.GetFullPath("first.pdf"));
		var copy = Check(2,Path.GetFullPath("first.pdf"),12,3);
		Require((string)Prop(Item(copy,0),"Title") == "SavedTitle","Title");
		Edit(copy,"Discard");
		Discard = true;
		CloseOne();
		CloseOne();
		CloseOne();
		Until(() => first.IsDisposed && second.IsDisposed && copy.IsDisposed);
		Forward(Path.GetFullPath("second.pdf"),Path.GetFullPath("first.pdf"));
		Check(0,Path.GetFullPath("second.pdf"),2,0);
		copy = Check(1,Path.GetFullPath("first.pdf"),12,3);
		Require((string)Prop(Item(copy,0),"Title") == "SavedTitle","Reopen");
		CloseOne();
		CloseOne();
		Forward(b,a);
		Check(0,b,2,0);
		Check(1,a,12,3);
		Current.ExecuteCommand("OpenFile", Sample("pending.pdf","pending",500));
		var pending = Current;
		Require(pending.IsBusy,"Loading");
		Documents.SelectedIndex = 0;
		Documents.SelectedIndex = 2;
		CloseOne();
		Until(() => pending.IsDisposed);
		Check(0,b,2,0);
		Check(1,a,12,3);
		Require(Hash(a)==ha && Hash(b)==hb && _Error == null,"Originals");
		Console.WriteLine("PASS editor isolation");
	}
	[STAThread]
	static int Main() {
		var app = new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
			try {
				Dialogs.Current = new EditorDocumentTests();
				Window = app.MainWindow;
				((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
				Documents = (ComboBox)Window.FindName("_Documents");
				Test();
				Window.Close();
			}
			catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
