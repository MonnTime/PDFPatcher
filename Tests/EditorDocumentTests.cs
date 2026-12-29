using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Functions;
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
		get { return (EditorControl)Prop(((ContentControl)Window.FindName("_ContentHost")).Content, "Page"); }
	}
	static WF.ListView Tree(EditorControl e) { return (WF.ListView)Field(e, "_BookmarkBox"); }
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
			&& (int)Prop(viewer,"TotalPageCount") == pages && Tree(e).Items.Count == count, file);
		Console.WriteLine("Checked {0}: {1} pages, {2} bookmarks", Path.GetFileName(file), pages, count);
		return e;
	}
	static void Edit(EditorControl editor, string title) {
		var list = Tree(editor);
		list.Focus();
		list.Items[0].Selected = true;
		list.FocusedItem = list.Items[0];
		var col = Prop(list,"BookmarkNameColumn");
		col.GetType().GetMethod("PutValue", Instance).Invoke(col, new object[] { Prop(list.Items[0],"RowObject"), title });
		Require(editor.IsDirty, "Edit");
	}
	static void Save(string name, int pages) {
		var e = Current;
		string dest = Path.GetFullPath(name);
		bool shown = false;
		using (var timer = new WF.Timer { Interval = 50 }) {
			timer.Tick += delegate {
				foreach (WF.Form form in WF.Application.OpenForms) {
					if (form.GetType().Name != "SavePdfForm") continue;
					timer.Stop();
					shown = ((WF.Control)Field(form,"_SourceFileBox")).Text == e.DocumentPath;
					((WF.CheckBox)Field(form,"_OverwriteBox")).Checked = false;
					((WF.Control)Field(form,"_TargetFileBox")).Text = dest;
					((WF.Button)Field(form,"_OkButton")).PerformClick();
					return;
				}
			};
			timer.Start();
			e.ExecuteCommand("_SavePDF");
		}
		Require(shown, "Source");
		Until(() => !(bool)Prop(Field(Window,"_LegacyMainForm"),"IsWorkerBusy"));
		Require(!e.IsDirty && (string)Prop(Model(e),"LastSavedPdfPath") == dest, "Save " + name);
		using (var pdf = new PdfReader(dest)) Require(pdf.NumberOfPages == pages && !pdf.IsRebuilt(), name);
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
		Edit(first,"Edited");
		CloseOne();
		Require(Current == first && first.IsDirty, "Decline");
		var second = Check(1,b,2,0);
		Require(!second.IsDirty && Prop(Model(first),"Undo") != Prop(Model(second),"Undo"), "Isolation");
		Forward(b,a.ToUpperInvariant(),a);
		Require(Current == first && Documents.Items.Count == 2 && first.IsDirty, "Duplicate");
		var controller = Field(first,"_controller");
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
		Require((string)Prop(Prop(Tree(copy).Items[0],"RowObject"),"Title") == "SavedTitle","Title");
		Edit(copy,"Discard");
		Discard = true;
		CloseOne();
		CloseOne();
		CloseOne();
		Until(() => first.IsDisposed && second.IsDisposed && copy.IsDisposed);
		Forward(Path.GetFullPath("second.pdf"),Path.GetFullPath("first.pdf"));
		Check(0,Path.GetFullPath("second.pdf"),2,0);
		copy = Check(1,Path.GetFullPath("first.pdf"),12,3);
		Require((string)Prop(Prop(Tree(copy).Items[0],"RowObject"),"Title") == "SavedTitle","Reopen");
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
				Documents = (ComboBox)Window.FindName("_Documents");
				Test();
				Window.Close();
			}
			catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
