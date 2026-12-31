using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Views.Controls;
using PDFPatcher.Views.Pages;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

class RenamePageTests : IDialogService
{
	static readonly BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
	static int _Errors, _Prompts;
	static bool? _Answer;
	static RenamePage _Page;
	static DataGrid _Grid;
	static object _Runner;

	public void ShowError(string message) { _Errors++; Console.WriteLine(message); }
	public void ShowError(string message, Exception ex) { throw new Exception(message, ex); }
	public void ShowInfo(string message) { throw new Exception(message); }
	public bool ConfirmYesNo(string message) { throw new Exception(message); }
	public bool ConfirmOkCancel(string message) { throw new Exception(message); }
	public bool TryGetPassword(string filePath,out string password) { throw new Exception("Unexpected password prompt"); }
	public bool? ConfirmYesNoCancel(string message) { _Prompts++; return _Answer; }

	static object Get(object obj, string name) {
		return obj.GetType().GetProperty(name, Instance).GetValue(obj, null);
	}
	static void Set(object obj, string name, object value) {
		obj.GetType().GetProperty(name, Instance).SetValue(obj, value, null);
	}
	static void Call(string method, object first = null, object second = null) {
		_Page.GetType().GetMethod(method, Instance).Invoke(_Page, new[] { first, second });
	}
	static void Require(bool ok, string message) {
		if (!ok) throw new Exception(message);
	}
	static void Wait() {
		var limit = DateTime.UtcNow.AddSeconds(15);
		do {
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
			Require(DateTime.UtcNow < limit, "Timeout");
		} while (!_Page.IsEnabled || (bool)Get(_Runner, "IsBusy"));
	}
	static void Sample(string path, string author, int count) {
		var doc = new iTextSharp.text.Document();
		var writer = PdfWriter.GetInstance(doc, File.Open(path, FileMode.CreateNew));
		doc.AddAuthor(author);
		doc.Open();
		for (int i = 1; i <= count; i++) {
			doc.NewPage();
			doc.Add(new iTextSharp.text.Paragraph("PAGE " + i));
			if (count == 12 && i % 4 == 1) {
				new PdfOutline(writer.RootOutline, new PdfDestination(PdfDestination.FIT), "Chapter" + i);
			}
		}
		doc.Close();
	}
	static string Hash(string path) {
		using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(path)));
	}
	static void Preview(int errors) {
		int count = -1;
		Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
			var dialog = Application.Current.Windows.OfType<PDFPatcher.Views.Dialogs.RenamePreviewDialog>().Single();
			var rows = ((System.Collections.IEnumerable)dialog.DataContext).Cast<object>().ToArray();
			count = rows.Count(r => (bool)Get(r, "HasError") && !String.IsNullOrEmpty((string)Get(r, "Status")));
			dialog.Close();
		}));
		Call("Preview_Click");
		Require(count == errors, "Preview conflict rows: " + count);
	}
	static void Run(string scenario) {
		string dir = Directory.CreateDirectory(scenario).FullName + "\\";
		string a = dir + "A.pdf", b = dir + "B.pdf", c = dir + "C.pdf";
		Sample(a, "B", 12);
		Sample(b, "C", 2);
		string originalA = Hash(a), originalB = Hash(b);
		bool repeated = scenario == "repeatMove";
		Call("AddFiles", new[] { a, repeated ? a : b });
		Wait();
		Set(_Page.DataContext, "KeepSource", scenario != "move" && scenario != "locked" && !repeated);
		bool conflict = scenario == "direct" || scenario == "preview" || scenario == "edit" || scenario == "duplicate" || repeated;
		bool skip = scenario == "skip";
		string output = conflict || skip ? dir : dir + "out\\";
		string first = output + "B.pdf", second = output + "C.pdf";
		((FilePickerBox)_Page.FindName("_Target")).SetCurrentValue(FilePickerBox.TextProperty,
			output + (scenario == "duplicate" ? "D.pdf" : "<作者>.pdf"));
		Wait();
		_Errors = _Prompts = 0;
		_Answer = scenario == "cancel" ? (bool?)null : scenario != "no";
		if (scenario == "preview" || scenario == "duplicate") Preview(2);
		if (repeated) {
			Set(Get(_Grid.Items[1], "DocInfo"), "Author", "D");
			Preview(2);
		}
		if (skip) {
			Set(Get(_Grid.Items[0], "DocInfo"), "Author", "A");
			Preview(0);
		}
		if (scenario == "edit") {
			Call("SortNames", true, true);
			Require((string)Get(_Grid.Items[0], "FileName") == "B.pdf", "Sort");
			Set(Get(_Grid.Items[1], "DocInfo"), "Author", "D");
			Preview(0);
			Set(Get(_Grid.Items[1], "DocInfo"), "Author", "B");
		}
		bool late = scenario == "lateCancel";
		bool existing = scenario == "yes" || scenario == "no" || scenario == "cancel" || scenario == "locked";
		if (late) {
			_Answer = null;
			Directory.CreateDirectory(output);
			File.Copy(a, second);
		}
		if (existing) {
			Preview(0);
			Directory.CreateDirectory(output);
			File.Copy(b, first);
		}
		using (var fileLock = scenario == "locked" ? File.Open(first, FileMode.Open, FileAccess.Read, FileShare.None) : null) {
			Call("Rename_Click");
			Wait();
		}
		Require(_Prompts == (existing || late ? 1 : 0) && _Errors == (conflict ? 1 : 0), "Unexpected dialogs");
		if (!conflict) {
			var status = ((TextBlock)Application.Current.MainWindow.FindName("_StatusText")).Text;
			var total = (ProgressBar)Application.Current.MainWindow.FindName("_TotalProgress");
			var expected = late || scenario == "cancel" ? "已取消" : scenario == "locked" ? "部分失败"
				: skip || scenario == "no" ? "部分跳过" : "成功";
			Require(status.StartsWith(expected + "：") && total.Maximum == 2 &&
				total.Value == (scenario == "cancel" ? 0 : late || scenario == "locked" ? 1 : 2), scenario + ": " + status);
		}
		if (conflict) {
			Require(Hash(a) == originalA && Hash(b) == originalB && Directory.GetFiles(dir).Length == 2, "Cross-row overwrite");
		}
		else if (skip) {
			Require(Hash(a) == originalA && Hash(b) == originalB && Hash(c) == originalB, "Skip same name");
		}
		else if (late) {
			Require(Hash(a) == originalA && Hash(b) == originalB && Hash(first) == originalA && Hash(second) == originalA, "Late cancel");
		}
		else {
			bool locked = scenario == "locked", move = scenario == "move";
			Require(Hash(first) == (existing && (locked || _Answer != true) ? originalB : originalA), "First output");
			Require(scenario == "cancel" ? !File.Exists(second) : Hash(second) == originalB, "Second output");
			Require(move ? !File.Exists(a) : Hash(a) == originalA, "First source");
			Require(move || locked ? !File.Exists(b) : Hash(b) == originalB, "Second source");
			Require(!Directory.EnumerateFiles(output, "*.tmp").Any(), "Staging file left behind");
			using (var pdf = new PdfReader(first)) Require(pdf.NumberOfPages == (Hash(first) == originalA ? 12 : 2), "Pages");
		}
		Console.WriteLine("PASS " + scenario);
	}
	[STAThread]
	static int Main() {
		var app = new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
			try {
				Dialogs.Current = new RenamePageTests();
				var window = app.MainWindow;
				_Runner = window.GetType().GetField("_Runner", Instance).GetValue(window);
				((ListBox)window.FindName("_Navigation")).SelectedIndex = 7;
				_Page = (RenamePage)((ContentControl)window.FindName("_ContentHost")).Content;
				_Grid = (DataGrid)_Page.FindName("_Files");
				foreach (var scenario in new[] { "direct", "preview", "copy", "move", "yes", "no", "cancel", "locked", "skip", "duplicate", "lateCancel", "repeatMove", "edit" }) {
					Run(scenario);
				}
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
