using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using iTextSharp.text.pdf;

partial class SaveDocumentTests {
	[DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr data);
	[DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window,out int pid);
	static AutomationElement[] ById(AutomationElement root,string id) {
		return root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id))
			.Cast<AutomationElement>().ToArray();
	}
	static void WaitRelease(Process process,Func<bool> done,string stage) {
		var timer=Stopwatch.StartNew();
		while(!done()) {
			Require(!process.HasExited && timer.Elapsed.TotalSeconds<40,stage);
			Thread.Sleep(10);
			process.Refresh();
		}
	}
	static void AnswerRelease(Process process,int answer,string expected) {
		IntPtr dialog=IntPtr.Zero;
		WaitRelease(process,delegate {
			IntPtr button=IntPtr.Zero;
			EnumWindows(delegate(IntPtr h,IntPtr p) {
				int pid;
				GetWindowThreadProcessId(h,out pid);
				if(pid==process.Id && Class(h)=="#32770" && IsWindowVisible(h) && GetDlgItem(h,6)!=p && GetDlgItem(h,7)!=p) {
					var labels=AutomationElement.FromHandle(h).FindAll(TreeScope.Children,Condition.TrueCondition);
					if(labels.Cast<AutomationElement>().Any(x=>x.Current.Name.Contains(expected))) {
						dialog=h;
						button=GetDlgItem(h,answer);
					}
				}
				return button==p;
			},IntPtr.Zero);
			return button!=IntPtr.Zero && PostMessage(button,0xf5,IntPtr.Zero,IntPtr.Zero);
		},"Release confirmation: "+expected);
		WaitRelease(process,()=>!IsWindowVisible(dialog),"Dismiss confirmation");
	}
	static void SetText(AutomationElement element,string value) {
		((ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern)).SetValue(value);
	}
	protected static void ReleaseClose() {
		Require(!File.Exists("AppConfig.json"),"Run in a fresh test directory");
		var input=Sample("release.pdf","Release",12);
		var hash=Hash(input);
		var folder=Directory.CreateDirectory("release-output").FullName;
		using(var process=Process.Start(Path.GetFullPath("PDFPatcher.exe"))) {
			try {
				WaitRelease(process,()=>process.MainWindowHandle!=IntPtr.Zero && process.MainWindowTitle.Contains("PDF 补丁丁"),"Startup");
				process.WaitForInputIdle(5000);
				AutomationElement root=null;
				WaitRelease(process,delegate {
					if(process.MainWindowHandle==IntPtr.Zero) return false;
					try {
						root=AutomationElement.FromHandle(process.MainWindowHandle);
						return ById(root,"_Navigation").Length==1;
					}
					catch(ElementNotAvailableException) { return false; }
				},"Navigation");
				var items=ById(root,"_Navigation")[0].FindAll(TreeScope.Descendants,
					new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
				using(var forward=Process.Start(Path.GetFullPath("PDFPatcher.exe"),"\""+input+"\"")) {
					Require(forward.WaitForExit(10000) && forward.ExitCode==0,"Forward");
				}
				WaitRelease(process,()=>ById(root,"_Documents").Length==1,"Editor");
				Thread.Sleep(800);
				var buttons=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button))
					.Cast<AutomationElement>().ToArray();
				var insert=buttons.First(x=>x.Current.Name.StartsWith("插入"));
				((InvokePattern)insert.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
				((SelectionItemPattern)items[4].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				WaitRelease(process,()=>ById(root,"_PathBox").Length==2,"Extract");
				Require(process.CloseMainWindow(),"Dirty close");
				AnswerRelease(process,2,"release.pdf");
				WaitRelease(process,()=>root.Current.IsEnabled && ById(root,"_Extract")[0].Current.IsEnabled,"Cancel exit");
				Console.WriteLine("PASS independent Release: hidden editor cancel");
				var paths=ById(root,"_PathBox");
				SetText(paths[0],input);
				SetText(paths[1],Path.Combine(folder,"out.pdf"));
				SetText(ById(root,"_Range")[0],string.Join(";",Enumerable.Repeat("1-12",180)));
				((InvokePattern)ById(root,"_Extract")[0].GetCurrentPattern(InvokePattern.Pattern)).Invoke();
				WaitRelease(process,()=>Directory.EnumerateFiles(folder,"*.pdf",SearchOption.AllDirectories).Any(),"First write");
				Require(process.CloseMainWindow(),"Release close");
				AnswerRelease(process,6,"任务尚未结束");
				AnswerRelease(process,7,"release.pdf");
				Require(process.WaitForExit(90000),"Release exit timeout");
				Require(process.ExitCode==0,"Release exit "+process.ExitCode);
				var files=Directory.GetFiles(folder);
				Require(files.Length==180 && Directory.GetDirectories(folder).Length==0 && Hash(input)==hash,"Release files");
				foreach(var f in files) Verify(f,12,"Release");
				Console.WriteLine("PASS independent Release: 180 files, exit=0");
			}
			finally {
				if(!process.HasExited) { process.Kill(); process.WaitForExit(); }
			}
		}
		File.Delete("AppConfig.json");
	}
}
