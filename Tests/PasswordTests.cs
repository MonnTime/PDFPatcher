using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using PDFPatcher.Common;
using iTextSharp.text.pdf;
using Editor=PDFPatcher.Views.Editor.EditorPage;
using WF=System.Windows.Forms;

class PasswordTests : SaveDocumentTests {
	[STAThread]
	static int Main() { return RunPasswords(); }
}

partial class SaveDocumentTests {
	static readonly string Secret=Guid.NewGuid().ToString("N").Substring(0,16);
	static readonly string Incorrect=Guid.NewGuid().ToString("N").Substring(0,16);
	static string Encrypted(string name,bool encrypt) {
		var file=Path.GetFullPath(name+".pdf");
		var pass=encrypt?Encoding.ASCII.GetBytes(Secret):null;
		using(var doc=new iTextSharp.text.Document()) {
			var writer=PdfWriter.GetInstance(doc,File.Open(file,FileMode.CreateNew));
			if(encrypt)writer.SetEncryption(pass,Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")),PdfWriter.ALLOW_PRINTING,PdfWriter.STANDARD_ENCRYPTION_128);
			doc.Open();
			doc.Add(new iTextSharp.text.Paragraph("Source PDF"));
			new PdfOutline(writer.RootOutline,new PdfDestination(PdfDestination.FIT),"KnownTitle");
		}
		using(var reader=new PdfReader(file,pass))
			Require(reader.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST).GetAsString(PdfName.TITLE).ToUnicodeString()=="KnownTitle","fixture");
		return file;
	}

	static void WithPasswords(string label,Action run,params string[] entries) {
		int shown=0;
		_Error=null;
		WF.Form last=null;
		var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(60) };
		timer.Tick+=delegate {
				var f=WF.Application.OpenForms.Cast<WF.Form>().LastOrDefault(x=>x.GetType().Name=="PasswordEntryForm" && x.IsHandleCreated && x.Visible);
				if(f==null || f==last)return;
				last=f;
				string entry=shown<entries.Length?entries[shown]:null;
				shown++;
				Console.WriteLine("dialog "+shown);
				f.BeginInvoke(new Action(delegate {
					if(entry!=null)((WF.TextBox)Field(f,"_PasswordBox")).Text=entry;
					((WF.Button)Field(f,entry==null?"_CancelButton":"_OkButton")).PerformClick();
				}));
		};
		timer.Start();
		try { run(); } finally { timer.Stop(); }
		Console.WriteLine(label+" prompts="+shown+" error="+(_Error!=null));
		Require(shown==entries.Length,label+" prompt count");
	}

	static string[] Titles(Editor page) {
		var tree=Field(page,"_BookmarkBox");
		int count=(int)tree.GetType().GetMethod("GetItemCount").Invoke(tree,null);
		return Enumerable.Range(0,count).Select(i=>(string)Prop(tree.GetType().GetMethod("GetBookmark").Invoke(tree,new object[]{i}),"Title")).ToArray();
	}
	static Editor OpenEditor(string file) {
		((Editor)Page()).ExecuteCommand("OpenFile",file);
		var page=(Editor)Page();
		Until(()=>!page.IsBusy);
		return page;
	}
	static void TestEncryptedBookmarks() {
		var plain=Encrypted("plain",false);
		var file=Encrypted("E",true);
		var hash=Hash(file);
		var empty=Sample("blank.pdf","Blank",1);
		var control=OpenEditor(plain);
		Require(Titles(control).Single()=="KnownTitle" && !control.IsDirty,"plain");
		var page=OpenEditor(empty);
		Action import=delegate {
			Choose(file,()=>page.ExecuteCommand("_ImportBookmark"));
			Until(()=>!page.IsBusy);
		};
		WithPasswords("cold import retry",import,Incorrect,Secret);
		Require(_Error==null && page.DocumentPath==empty && page.IsDirty && Titles(page).Single()=="KnownTitle","imported title");
		page.ExecuteCommand("_Undo");
		Require(!page.IsDirty && Titles(page).Length==0,"undo");
		WithPasswords("cached import",import);
		Require(_Error==null && Titles(page).Single()=="KnownTitle","cached title");
		page.ExecuteCommand("_Undo");
		WithPasswords("cached reader",()=>page=OpenEditor(file));
		Require(_Error==null && Titles(page).Single()=="KnownTitle" && Prop(Field(page,"_ViewerBox"),"Document")!=null,"reader title");
		var other=Encrypted("other",true);
		WithPasswords("cancel import",delegate {
			Choose(other,()=>page.ExecuteCommand("_ImportBookmark"));
			Until(()=>!page.IsBusy);
		},(string)null);
		Require(_Error!=null && Titles(page).Single()=="KnownTitle" && !page.IsDirty && page.DocumentPath==file,"cancel retained document");
		WithPasswords("fresh reader",()=>page=OpenEditor(other),Secret);
		Require(_Error==null && Titles(page).Single()=="KnownTitle" && page.DocumentPath==other && !page.IsDirty
			&& Prop(Field(page,"_ViewerBox"),"Document")!=null && Hash(file)==hash,"fresh reader title");
		Console.WriteLine("PASS plain, encrypted open and import, undo, cache, retry and cancel");
	}

	protected static int RunPasswords() {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				TestEncryptedBookmarks();
				Window.Close();
			} catch(Exception ex) {Console.Error.WriteLine(ex);app.Shutdown(1);}
		}));
		int code=app.Run();
		if(code==0) {
			var config=File.ReadAllText("AppConfig.json");
			Require(!config.Contains(Secret) && !config.Contains(Incorrect),"password in config");
		}
		return code;
	}
}
