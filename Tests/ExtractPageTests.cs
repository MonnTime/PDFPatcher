using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Views.Controls;
using PDFPatcher.Views.Pages;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

class ExtractPageTests : IDialogService
{
	protected const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
	static ExtractPagesPage _Page;
	protected static object _Runner;
	protected static string _Error;
	protected static readonly string ProductVersion=FileVersionInfo.GetVersionInfo(typeof(PDFPatcher.App).Assembly.Location).ProductVersion;
	protected static void CheckProduct(System.Xml.XmlDocument xml) {
		Require(xml.DocumentElement.GetAttribute("程序名称")=="PDFPatcher"
			&& xml.DocumentElement.GetAttribute("程序版本")=="0.3.3","XML product or format");
	}
	protected static void CheckProducer(PdfReader pdf) {
		Require(pdf.Info["Producer"]=="iTextSharp™ 5.5.14-SNAPSHOT ©2000-2019 iText Group NV","PDF Producer "+pdf.Info["Producer"]);
	}
	protected static void EditLines(TextBox box) {
		box.Text="第一行替换第二行";
		box.Select(3,2);
		foreach(bool shift in new[]{true,false}) {
			var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(box),0,Key.Enter) {
				RoutedEvent=Keyboard.PreviewKeyDownEvent
			};
			WithModifier(shift,()=>box.RaiseEvent(key));
			Require(key.Handled && box.Text=="第一行\r\n第二行","multiline "+shift+" "+box.Text);
			if(shift) Require(box.IsVisible && box.CaretIndex==5,"still editing");
		}
	}
	[DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
	[DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
	protected static void WithModifier(bool shift,Action action) {
		var original=new byte[256];
		Require(GetKeyboardState(original),"get keyboard");
		var keys=(byte[])original.Clone();
		keys[0x10]=keys[0x11]=keys[0x12]=0;
		Array.Clear(keys,0xa0,6);
		keys[shift?0x10:0x11]=keys[shift?0xa0:0xa2]=128;
		try {
			Require(SetKeyboardState(keys),"set modifier");
			action();
		}
		finally { Require(SetKeyboardState(original),"restore keyboard"); }
	}
	protected static void EditTitle(PDFPatcher.Views.Editor.EditorPage editor,string title) {
		var view=(FrameworkElement)editor.FindName("_BookmarkBox");
		if(!view.IsVisible) editor.ExecuteCommand("_ShowBookmarks");
		view.UpdateLayout();
		var type=view.GetType();
		var item=type.GetMethod("GetBookmark").Invoke(view,new object[]{0});
		type.GetMethod("BeginEdit").Invoke(view,new[]{item});
		var row=type.GetField("_editing",Instance).GetValue(view);
		Require(row!=null,"begin WPF title edit");
		row.GetType().GetProperty("Draft").SetValue(row,title,null);
		Require(editor.FinishEditing() && ((PDFPatcher.Model.BookmarkElement)item).Title==title,"commit WPF title");
	}
	static int _Reply, _Prompts;

	public bool TryGetPassword(string filePath,out string password) { throw new Exception("Unexpected password prompt"); }
	public void ShowError(string message) { _Error = message; }
	public void ShowError(string message, Exception ex) { _Error = message + ex; }
	public void ShowInfo(string message) { throw new Exception(message); }
	public bool ConfirmYesNo(string message) { throw new Exception(message); }
	public bool ConfirmOkCancel(string message) { throw new Exception(message); }
	public bool? ConfirmYesNoCancel(string message) {
		Require(message.StartsWith("是否覆盖目标文件？") && _Reply!=0,"Unexpected confirmation: "+message);
		var service=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.Services.WpfDialogService");
		return ((IDialogService)Activator.CreateInstance(service,Application.Current)).ConfirmYesNoCancel(message);
	}

	protected static void Require(bool ok, string message) {
		if (!ok) throw new Exception(message + " " + _Error);
	}
	protected static string Hash(string file) {
		using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(file)));
	}
	protected static string Sample(string file, string author, int pages, bool duplicate = false) {
		var doc = new iTextSharp.text.Document();
		var writer = PdfWriter.GetInstance(doc, File.Open(file, FileMode.CreateNew));
		doc.AddAuthor(author);
		doc.Open();
		for (int i = 1; i <= pages; i++) {
			doc.NewPage();
			if (pages == 2) {
				doc.Add(iTextSharp.text.Image.GetInstance(1, 1, 3, 8, new byte[] { (byte)i, 80, 200 }));
			}
			else {
				doc.Add(new iTextSharp.text.Paragraph("PAGE " + i));
			}
			if (pages == 12 && i % 4 == 1) {
				new PdfOutline(writer.RootOutline, new PdfDestination(PdfDestination.FIT), duplicate ? "Same" : "Chapter" + i);
			}
			if (pages == 3) {
				var field = new TextField(writer, new iTextSharp.text.Rectangle(50, 500, 250, 550), "Entry" + i);
				field.Text = "Value" + i;
				writer.AddAnnotation(field.GetTextField());
			}
		}
		doc.Close();
		return Path.GetFullPath(file);
	}
	static void Verify(string source, string target, params int[] pages) {
		using (var input = new PdfReader(source))
		using (var pdf = new PdfReader(target)) {
			Require(pdf.NumberOfPages == pages.Length && pdf.Info["Author"] == input.Info["Author"], target);
			CheckProducer(pdf);
			for (int i = 0; i < pages.Length; i++) {
				Require(input.GetPageContent(pages[i]).SequenceEqual(pdf.GetPageContent(i + 1)), target + " page " + i);
			}
		}
	}

	// 普通覆盖转交实际 WPF 服务，只回应本测试进程中的三选一提示。
	delegate bool WindowCallback(IntPtr h, IntPtr data);
	[DllImport("user32.dll")] static extern bool EnumThreadWindows(int thread, WindowCallback callback, IntPtr data);
	[DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h, int id);
	[DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
	static void Answer() {
		using (var process = Process.GetCurrentProcess()) {
			foreach (ProcessThread thread in process.Threads) {
				EnumThreadWindows(thread.Id, delegate(IntPtr h, IntPtr unused) {
					if (GetDlgItem(h, 6) != IntPtr.Zero && GetDlgItem(h, 7) != IntPtr.Zero && GetDlgItem(h, 2) != IntPtr.Zero) {
						_Prompts++;
						PostMessage(GetDlgItem(h, _Reply), 0xf5, IntPtr.Zero, IntPtr.Zero);
					}
					return true;
				}, IntPtr.Zero);
			}
		}
	}

	static void Run(string scenario, string[] inputs, string target, string range = "1-2", int mode = 0,
		bool number = false, string exclude = "", bool error = false, int reply = 0) {
		var picker = _Page.FindName("_Source");
		picker.GetType().GetMethod("SelectFiles", Instance).Invoke(picker, new object[] { inputs });
		((FilePickerBox)_Page.FindName("_Target")).Text = target;
		((TextBox)_Page.FindName("_Range")).Text = range;
		((TextBox)_Page.FindName("_Exclude")).Text = exclude;
		((ComboBox)_Page.FindName("_Mode")).SetCurrentValue(ComboBox.SelectedIndexProperty, mode);
		((CheckBox)_Page.FindName("_Number")).SetCurrentValue(CheckBox.IsCheckedProperty, (bool?)number);
		var pages = _Page.FindName("_Pages");
		pages.GetType().GetProperty("Value").SetValue(pages, 5d, null);
		var messages = Execute(scenario, error, reply, delegate {
			((Button)_Page.FindName("_Extract")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		});
		if (scenario == "S03") Require(messages.Contains("成功提取文件内容到 <<" + Path.GetFullPath(target)), "Success log: " + messages);
		if (scenario == "late cancel") Require(messages.Contains("已经取消操作") && messages.Contains("提取完成 1 份"), "Cancel log");
		var window = Application.Current.MainWindow;
		var status = ((TextBlock)window.FindName("_StatusText")).Text;
		var total = (ProgressBar)window.FindName("_TotalProgress");
		var current = (ProgressBar)window.FindName("_Progress");
		var expected = error ? (scenario == "partial failure" ? "部分失败" : "失败")
			: reply == 2 ? "已取消" : reply == 7 ? (scenario == "skip all" ? "全部跳过" : "部分跳过") : "成功";
		Require(status.StartsWith(expected + "：") && messages.Contains(status), scenario + ": " + status + messages);
		if (scenario == "relative macro") Require(total.Maximum == 4 && total.Value == 4 && current.Maximum == 2 && current.Value == 2, "Two documents");
		if (scenario == "late cancel" || scenario == "partial failure") Require(total.Maximum == 3 && total.Value == 1 && current.Value == 1, "Partial output");
		if (scenario == "retry") Require(total.Value == 1 && total.Maximum == 1 && !messages.Contains("取消操作"), "Stale progress");
	}

	protected static string Execute(string scenario, bool error, int reply, Action click) {
		Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
		_Error = null;
		_Prompts = 0;
		_Reply = reply == 0 ? 2 : reply;
		var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
		timer.Tick += delegate { Answer(); };
		timer.Start();
		click();
		var deadline = DateTime.UtcNow.AddSeconds(20);
		do {
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
			Require(DateTime.UtcNow < deadline, "Timeout " + scenario);
		} while ((bool)_Runner.GetType().GetProperty("IsBusy").GetValue(_Runner, null));
		timer.Stop();
		_Reply=0;
		var log = (ListBox)((FrameworkElement)Application.Current.MainWindow.FindName("_Log")).FindName("_List");
		var messages = String.Join("\n", log.Items.OfType<TextBlock>().Select(t => t.Text));
		Require((_Error != null) == error && (reply == 0 ? _Prompts == 0 : _Prompts > 0), scenario + ": " + messages);
		Require(!messages.Contains(".pdfpatcher-"), "Temporary output in log");
		Require(!Directory.EnumerateFileSystemEntries(".", ".pdfpatcher-*", SearchOption.AllDirectories).Any(), "Temporary output");
		Console.WriteLine("Checked " + scenario);
		return messages;
	}

	static void Test() {
		var a = Sample("A.pdf", "B", 12);
		var b = Sample("B.pdf", "C", 2);
		var ha = Hash(a);
		var hb = Hash(b);
		foreach (var text in new[] { "abc", "90-95", "1,abc", "1,90", "0", "-13", "1-13", "1-", "1; ;2", ";1", "1；", ",", "1, ,2" }) {
			Run("invalid " + text, new[] { a }, "bad/out.pdf", text, error: true);
			Require(_Error.Contains("A.pdf") && _Error.Contains("组页码"), "Range diagnostic");
		}
		Run("invalid exclusion", new[] { a }, "bad/out.pdf", exclude: "1,abc", error: true);
		Require(_Error.Contains("排除页码"), "Exclusion diagnostic");
		Run("all excluded", new[] { a }, "bad/out.pdf", "1-3", exclude: "1-3", error: true);
		Run("empty second", new[] { a }, "bad/out.pdf", "1;2-3", exclude: "3-2", error: true);
		Require(_Error.Contains("第 2 组"), "Second group");
		Run("empty chapter", new[] { a }, "bad/out.pdf", mode: 1, exclude: "5-8", error: true);
		Require(_Error.Contains("第 2 组"), "Second chapter");
		Run("empty tail", new[] { a }, "bad/out.pdf", mode: 2, exclude: "-2--1", error: true);
		Require(_Error.Contains("第 3 组"), "Short tail");
		Run("shorter file", new[] { a, b }, "bad/<作者>.pdf", "1;3", error: true);
		Require(_Error.Contains("B.pdf") && _Error.Contains("第 2 组"), "Shorter file");
		Run("empty shorter file", new[] { a, b }, "bad/<作者>.pdf", "", exclude: "1-2", error: true);
		Require(_Error.Contains("B.pdf") && !Directory.Exists("bad"), "Batch wrote before validation");
		Run("blank", new[] { a }, "valid/all.pdf", "  ");
		Verify(a, "valid/all.pdf", Enumerable.Range(1,12).ToArray());
		Run("reverse", new[] { a }, "valid/rev.pdf", "5-1；-1--4;1--10", exclude: "2,-2");
		Verify(a, "valid/rev.pdf", 5, 4, 3, 1);
		Verify(a, "valid/rev[2].pdf", 12, 10, 9);
		Verify(a, "valid/rev[3].pdf", 1, 3);
		Run("relative pages", new[] { a, b }, "valid/<作者>.pdf", "-1 1");
		Verify(a, "valid/B.pdf", 12, 1);
		Verify(b, "valid/C.pdf", 2, 1);
		Run("partial chapter", new[] { a }, "valid/book.pdf", mode: 1, exclude: "5-6");
		Verify(a, "valid/book/Chapter5.pdf", 7, 8);
		Run("partial tail", new[] { a }, "valid/count.pdf", mode: 2, exclude: "-1");
		Verify(a, "valid/count[3].pdf", 11);
		Run("collision", new[] { a, b }, "<作者>.pdf", error: true);
		Require(Hash(a) == ha && Hash(b) == hb && !File.Exists("C.pdf") && _Error.Contains("B.pdf"), "Collision");
		var numbered = Sample("B[2].pdf", "Q", 2);
		var hn = Hash(numbered);
		Run("derived collision", new[] { a, numbered }, "<作者>.pdf", "1;2", number: true, error: true);
		Require(!File.Exists("B[1].pdf") && Hash(numbered) == hn, "Derived collision");
		Run("S03", new[] { a }, "out/first.pdf", "1-3");
		Verify(a, "out/first.pdf", 1, 2, 3);
		var options=(PDFPatcher.ExtractPageOptions)_Page.DataContext.GetType().GetProperty("Options").GetValue(_Page.DataContext,null);
		options.KeepDocumentProperties=false;
		Run("remove properties",new[]{a},"out/clean.pdf","1-3");
		using(var clean=new PdfReader("out/clean.pdf")) {
			Require(clean.NumberOfPages==3 && !clean.Info.ContainsKey("Author"),"remove author");
			Require(String.IsNullOrEmpty(clean.Info["Producer"]),"removed Producer");
		}
		options.KeepDocumentProperties=true;
		Run("ranges", new[] { a }, "out/r.pdf", "1-3;4；5-6", exclude: "2");
		Verify(a, "out/r.pdf", 1, 3);
		Verify(a, "out/r[2].pdf", 4);
		Verify(a, "out/r[3].pdf", 5, 6);
		Run("page count", new[] { a }, "out/p.pdf", mode: 2, number: true);
		Verify(a, "out/p[1].pdf", 1, 2, 3, 4, 5);
		Verify(a, "out/p[2].pdf", 6, 7, 8, 9, 10);
		Verify(a, "out/p[3].pdf", 11, 12);
		Run("unnumbered first", new[] { a }, "out/q.pdf", mode: 2);
		Verify(a, "out/q.pdf", 1, 2, 3, 4, 5);
		Verify(a, "out/q[2].pdf", 6, 7, 8, 9, 10);
		Run("bookmarks", new[] { a }, "out/chapters.pdf", mode: 1);
		for (int i = 1; i <= 9; i += 4) Verify(a, "out/chapters/Chapter" + i + ".pdf", i, i + 1, i + 2, i + 3);
		var same = Sample("same.pdf", "Same", 12, true);
		Run("duplicate bookmarks", new[] { same }, "out/book.pdf", mode: 1, error: true);
		Require(!Directory.Exists("out/book"), "Duplicate title");
		Run("numbered bookmarks", new[] { same }, "out/book.pdf", mode: 1, number: true);
		Verify(same, "out/book/2 - Same.pdf", 5, 6, 7, 8);
		Run("multiple", new[] { a, b }, Path.GetFullPath("out/ignored.pdf"));
		Verify(a, "out/A.pdf", 1, 2);
		Verify(b, "out/B.pdf", 1, 2);
		Run("relative macro", new[] { a, b }, "out/macro/<作者>.pdf", "1;2", number: true);
		Verify(a, "out/macro/B[1].pdf", 1);
		Verify(b, "out/macro/C[2].pdf", 2);
		var c = Sample("C.pdf", "Form", 3);
		Run("form", new[] { c }, "out/form.pdf", "2-3");
		Verify(c, "out/form.pdf", 2, 3);
		using (var pdf = new PdfReader("out/form.pdf")) {
			Require(pdf.AcroFields.Fields.Count == 2, "Fields");
			for (int i = 2; i <= 3; i++) {
				Require(pdf.AcroFields.GetField("Entry" + i) == "Value" + i
					&& pdf.AcroFields.GetFieldItem("Entry" + i).GetPage(0) == i - 1, "Entry" + i);
			}
		}
		foreach (int reply in new[] { 6, 7, 2 }) {
			var output = "out/reply" + reply;
			File.Copy(b, output + ".pdf");
			Run("overwrite " + reply, new[] { a }, output + ".pdf", "1;2", reply: reply);
			if (reply == 6) Verify(a, output + ".pdf", 1);
			else Require(Hash(output + ".pdf") == hb, "Old output");
			if (reply == 2) Require(!File.Exists(output + "[2].pdf"), "Cancel");
			else Verify(a, output + "[2].pdf", 2);
		}
		File.Copy(b, "out/late[2].pdf");
		Run("late cancel", new[] { a }, "out/late.pdf", "1;2;3", reply: 2);
		Verify(a, "out/late.pdf", 1);
		Require(Hash("out/late[2].pdf") == hb && !File.Exists("out/late[3].pdf"), "Late cancel");
		Run("retry", new[] { a }, "out/retry.pdf");
		Verify(a, "out/retry.pdf", 1, 2);
		Run("skip all", new[] { a }, "out/late[2].pdf", reply: 7);
		File.Copy(b, "out/partial[2].pdf");
		using (File.Open("out/partial[2].pdf", FileMode.Open, FileAccess.Read, FileShare.None)) {
			Run("partial failure", new[] { a }, "out/partial.pdf", "1;2;3", error: true, reply: 6);
		}
		Verify(a, "out/partial.pdf", 1);
		Require(Hash("out/partial[2].pdf") == hb && !File.Exists("out/partial[3].pdf"), "Partial failure");
		File.Copy(b, "out/empty.pdf");
		Run("protected first", new[] { a }, "out/empty.pdf", "1;2", exclude: "2", error: true);
		Require(Hash("out/empty.pdf") == hb && !File.Exists("out/empty[2].pdf"), "First output changed");
		Run("empty result", new[] { a }, "out/empty.pdf", "1-3", exclude: "1-3", error: true);
		Require(Hash("out/empty.pdf") == hb, "Empty replaced old file");
		File.Copy(b, "out/locked.pdf");
		using (File.Open("out/locked.pdf", FileMode.Open, FileAccess.Read, FileShare.None)) {
			Run("locked", new[] { a }, "out/locked.pdf", error: true, reply: 6);
		}
		Require(Hash("out/locked.pdf") == hb && Hash(a) == ha && Hash(b) == hb, "Original files");
		Console.WriteLine("PASS extraction");
	}

	[STAThread]
	static int Main() {
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		var app = new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
			try {
				Dialogs.Current = new ExtractPageTests();
				var window = app.MainWindow;
				_Runner = window.GetType().GetField("_Runner", Instance).GetValue(window);
				((ListBox)window.FindName("_Navigation")).SelectedIndex = 4;
				_Page = (ExtractPagesPage)((ContentControl)window.FindName("_ContentHost")).Content;
				app.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
				Test();
				window.Close();
			}
			catch (Exception ex) {
				Console.Error.WriteLine(ex);
				app.Shutdown(1);
			}
		}));
		return app.Run();
	}
}
