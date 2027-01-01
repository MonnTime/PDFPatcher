using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using PDFPatcher.Common;
using iTextSharp.text.pdf;
using Editor=PDFPatcher.Views.Editor.EditorPage;
using PDFPatcher.Views.Inspector;
using PDFPatcher.Views.Controls;

class PasswordTests : SaveDocumentTests {
	[STAThread]
	static int Main(string[] args) {
		using(var timeout=new System.Threading.Timer(_=>Environment.Exit(3),null,30000,-1))
			return RunPasswords(args.FirstOrDefault());
	}
}

partial class SaveDocumentTests {
	static readonly string Secret=Guid.NewGuid().ToString("N").Substring(0,16);
	static readonly string Incorrect=Guid.NewGuid().ToString("N").Substring(0,16);
	static string Encrypted(string name,bool encrypt) {
		var file=Path.GetFullPath(name+".pdf");
		var pass=encrypt?Encoding.ASCII.GetBytes(Secret):null;
		using(var doc=new iTextSharp.text.Document()) {
			var writer=PdfWriter.GetInstance(doc,File.Open(file,FileMode.CreateNew));
			if(encrypt)writer.SetEncryption(Encoding.ASCII.GetBytes(Guid.NewGuid().ToString("N")),pass,PdfWriter.ALLOW_PRINTING,PdfWriter.STANDARD_ENCRYPTION_128);
			doc.Open();
			doc.Add(new iTextSharp.text.Paragraph("Source PDF"));
			new PdfOutline(writer.RootOutline,new PdfDestination(PdfDestination.FIT),"KnownTitle");
			doc.NewPage();
			doc.Add(new iTextSharp.text.Paragraph("Second page"));
		}
		using(var reader=new PdfReader(file,pass))
			Require(reader.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST).GetAsString(PdfName.TITLE).ToUnicodeString()=="KnownTitle","fixture");
		return file;
	}

	[DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,int cmd);
	[DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
	[DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
	static int Errors,Overwrites,Confirmations;
	static bool Shift;
	static bool RequestClose;
	static bool LockedAfterCancel;
	static int Result=6;
	static void WithPasswords(string label,Action run,params string[] entries) {
		int shown=0;
		Errors=Overwrites=Confirmations=0;
		Window last=null;
		bool valid=true;
		IntPtr previous=IntPtr.Zero;
		var owner=new WindowInteropHelper(Window).Handle;
		var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(60) };
		timer.Tick+=delegate {
			EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr h,IntPtr data) {
				if(Class(h)!="#32770" || h==previous || !IsWindowVisible(h))return true;
				if(GetDlgItem(h,1)!=IntPtr.Zero && GetDlgItem(h,2)!=IntPtr.Zero && GetDlgItem(h,6)==IntPtr.Zero)return true;
				valid &= GetWindow(h,4)==owner || Window.OwnedWindows.Cast<Window>().Any(w=>GetWindow(h,4)==new WindowInteropHelper(w).Handle);
				previous=h;
				if(GetDlgItem(h,6)!=IntPtr.Zero) {
					if(GetDlgItem(h,2)!=IntPtr.Zero)Overwrites++;
					else Confirmations++;
					if(Shift) {
						var keys=new byte[256];
						valid &= GetKeyboardState(keys);
						keys[16]=128;
						valid &= SetKeyboardState(keys);
					}
					PostMessage(GetDlgItem(h,Result),0xf5,IntPtr.Zero,IntPtr.Zero);
				}
				else {
					Errors++;
					var ok=GetDlgItem(h,1);
					PostMessage(ok==IntPtr.Zero?GetDlgItem(h,2):ok,0xf5,IntPtr.Zero,IntPtr.Zero);
				}
				return true;
			},IntPtr.Zero);
			var f=Window.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.GetType().Name=="PasswordEntryDialog");
			if(f==null || f==last)return;
			if(RequestClose) {
				RequestClose=false;
				Result=2;
				Window.Close();
				return;
			}
			if((bool)Field(Window,"_Closing"))return;
			last=f;
			var box=(PasswordBox)f.FindName("_PasswordBox");
			valid &= f.Owner==Window && f.Dispatcher==Window.Dispatcher && box.Password.Length==0 && f.Title.EndsWith(".pdf")
				&& !f.Title.Contains(Path.GetDirectoryName(Path.GetFullPath(".")));
			string entry=shown<entries.Length?entries[shown]:null;
			shown++;
			if(entry==null)f.Close();
			else {
				box.Password=entry;
				((Button)f.FindName("_Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			}
		};
		var original=new byte[256];
		if(Shift)Require(GetKeyboardState(original),"keyboard state");
		timer.Start();
		try { run(); } finally {
			timer.Stop();
			if(Shift)Require(SetKeyboardState(original),"restore keyboard state");
		}
		Console.WriteLine(label+" prompts="+shown+" messages="+Errors+" three-way="+Overwrites+" confirm="+Confirmations);
		Require(valid && shown==entries.Length,label+" owner, thread, filename or prompt count");
		var log=(ListBox)((FrameworkElement)Window.FindName("_Log")).FindName("_List");
		Require(!log.Items.OfType<TextBlock>().Any(x=>x.Text.Contains(Secret) || x.Text.Contains(Incorrect)),"password in log");
	}

	static string[] Titles(Editor page) {
		var tree=Field(page,"_BookmarkBox");
		int count=(int)tree.GetType().GetMethod("GetItemCount").Invoke(tree,null);
		return Enumerable.Range(0,count).Select(i=>(string)Prop(tree.GetType().GetMethod("GetBookmark").Invoke(tree,new object[]{i}),"Title")).ToArray();
	}
	static Editor OpenEditor(string file) {
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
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
		Require(Errors==0 && page.DocumentPath==empty && page.IsDirty && Titles(page).Single()=="KnownTitle","imported title");
		page.ExecuteCommand("_Undo");
		Require(!page.IsDirty && Titles(page).Length==0,"undo");
		WithPasswords("cached import",import);
		Require(Errors==0 && Titles(page).Single()=="KnownTitle","cached title");
		page.ExecuteCommand("_Undo");
		WithPasswords("cached reader",()=>page=OpenEditor(file));
		Require(Errors==0 && Titles(page).Single()=="KnownTitle" && Prop(Field(page,"_ViewerBox"),"Document")!=null,"reader title");
		var other=Encrypted("other",true);
		WithPasswords("cancel import",delegate {
			Choose(other,()=>page.ExecuteCommand("_ImportBookmark"));
			Until(()=>!page.IsBusy);
		},(string)null);
		Require(Errors==1 && Titles(page).Single()=="KnownTitle" && !page.IsDirty && page.DocumentPath==file,"cancel retained document");
		CheckReleased(other);
		WithPasswords("fresh reader",()=>page=OpenEditor(other),Secret);
		Require(Errors==0 && Titles(page).Single()=="KnownTitle" && page.DocumentPath==other && !page.IsDirty
			&& Prop(Field(page,"_ViewerBox"),"Document")!=null && Hash(file)==hash,"fresh reader title");
		Console.WriteLine("PASS plain, encrypted open and import, undo, cache, retry and cancel");
	}
	static void CheckReleased(string file) {
		try {
			using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)) {}
			Console.WriteLine("cancel: exclusive reopen passed");
		}
		catch(IOException ex) {
			LockedAfterCancel=true;
			Console.Error.WriteLine("FAIL cancel: exclusive reopen "+ex.HResult.ToString("X"));
		}
	}

	static void TestPage(bool render) {
		var file=Encrypted("E",true);
		var hash=Hash(file);
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=render?6:4;
		var page=(FrameworkElement)Page();
		var input=(FilePickerBox)page.FindName("_Source");
		input.GetType().GetMethod("SelectFiles",Instance).Invoke(input,new object[]{new[]{file}});
		((TextBox)page.FindName("_Range")).Text="1";
		if(render)((CheckBox)page.FindName("_Merge")).SetCurrentValue(CheckBox.IsCheckedProperty,true);
		else ((CheckBox)page.FindName("_Number")).SetCurrentValue(CheckBox.IsCheckedProperty,false);
		var runner=Field(Window,"_Runner");
		string target=Path.GetFullPath("target.pdf");
		File.WriteAllText(target,"keep");
		Action run=delegate {
			if(render)((ComboBox)page.FindName("_Target")).Text=target;
			else ((FilePickerBox)page.FindName("_Target")).Text=target;
			((Button)page.FindName(render?"_Render":"_Extract")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			Until(()=>!(bool)Prop(runner,"IsBusy") && page.IsEnabled);
		};
		WithPasswords("cancel",run,(string)null);
		Require(Errors==1 && File.ReadAllText(target)=="keep" && Hash(file)==hash,"cancelled page");
		CheckReleased(file);
		WithPasswords("retry",run,Incorrect,Secret);
		Require(Errors==0 && Overwrites==1,"retry confirmation");
		using(var pdf=new PdfReader(target))Require(pdf.NumberOfPages==1 && !pdf.IsRebuilt(),"retry PDF");
		target=Path.GetFullPath("cached.pdf");
		WithPasswords("cached",run);
		using(var pdf=new PdfReader(target))Require(pdf.NumberOfPages==1 && !pdf.IsRebuilt(),"cached PDF");
		var other=Encrypted("fresh",true);
		input.GetType().GetMethod("SelectFiles",Instance).Invoke(input,new object[]{new[]{other}});
		target=Path.GetFullPath("fresh-output.pdf");
		WithPasswords("fresh",run,Secret);
		using(var pdf=new PdfReader(target))Require(pdf.NumberOfPages==1 && !pdf.IsRebuilt(),"fresh PDF");
		if(!render) {
			((TextBox)page.FindName("_Range")).Text="1;2";
			var second=Path.ChangeExtension(target,null)+"[2].pdf";
			File.WriteAllText(second,"OLD");
			Result=7;
			Shift=true;
			WithPasswords("shift skip",run);
			Require(Overwrites==1 && File.ReadAllText(second)=="OLD","shift skip");
			Result=6;
			WithPasswords("shift replace",run);
			Require(Overwrites==1,"shift replace");
			using(var pdf=new PdfReader(second))Require(pdf.NumberOfPages==1,"second replaced");
			Shift=false;
			Result=7;
			WithPasswords("new batch",run);
			Require(Overwrites==2,"batch reset");
		}
		Require(Hash(file)==hash && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"protected input");
		Console.WriteLine("PASS "+(render?"MuPDF":"iTextSharp")+" encrypted page");
	}
	static void TestInspector() {
		var file=Encrypted("E",true);
		var hash=Hash(file);
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=10;
		var page=(InspectorPage)Page();
		Action open=delegate {
			page.ExecuteCommand("OpenFile",file);
			Until(()=>!page.IsBusy);
		};
		RequestClose=true;
		WithPasswords("inspector close request",open,(string)null);
		Require(Window.IsVisible && !RequestClose && Overwrites==1 && Errors==1 && String.IsNullOrEmpty(page.DocumentPath),"modal close cancel");
		CheckReleased(file);
		Result=6;
		WithPasswords("inspector retry",open,Incorrect,Secret);
		Require(page.DocumentPath==file && ((TreeView)page.FindName("_Tree")).Items.Count==3,"inspector roots");
		WithPasswords("inspector cache",open);
		Require(Hash(file)==hash && Errors==0,"inspector input");
		Console.WriteLine("PASS inspector and close while prompting");
	}
	protected static int RunPasswords(string mode) {
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Window=app.MainWindow;
				Require(Dialogs.Current.GetType().Name=="WpfDialogService","application dialog service");
				switch(mode) {
					case "extract":TestPage(false);break;
					case "render":TestPage(true);break;
					case "inspect":TestInspector();break;
					default:TestEncryptedBookmarks();break;
				}
				Window.Close();
			} catch(Exception ex) {Console.Error.WriteLine(ex);Environment.Exit(1);}
		}));
		int code=app.Run();
		if(code==0) {
			var config=File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"AppConfig.json"));
			Require(!config.Contains(Secret) && !config.Contains(Incorrect),"password in config");
		}
		return code==0 && LockedAfterCancel ? 4 : code;
	}
}
