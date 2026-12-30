using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

class RecentExitTests : ExtractPageTests {
	delegate bool Callback(IntPtr h,IntPtr p);
	[DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h,Callback callback,IntPtr data);
	[DllImport("user32.dll")] static extern int GetClassName(IntPtr h,StringBuilder name,int size);
	[DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
	[DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
	[DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h,ref System.Drawing.Point point);
	[DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
	[DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h,out int pid);

	static int Rows(Process process) {
		int count=-1;
		EnumChildWindows(process.MainWindowHandle,delegate(IntPtr h,IntPtr unused) {
			var name=new StringBuilder(256);
			GetClassName(h,name,256);
			if(name.ToString().IndexOf("syslistview32",StringComparison.OrdinalIgnoreCase)>=0)
				count=Math.Max(count,(int)SendMessage(h,0x1004,IntPtr.Zero,IntPtr.Zero));
			return true;
		},IntPtr.Zero);
		return count;
	}
	static AutomationElement[] Find(AutomationElement root,ControlType type) {
		return root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,type))
			.Cast<AutomationElement>().ToArray();
	}
	static void Click(Process process,AutomationElement owner,AutomationElement item,bool arrow) {
		var rect=item.Current.BoundingRectangle;
		var point=new System.Drawing.Point((int)(rect.Right-(arrow?5:rect.Width/2)),(int)(rect.Top+rect.Height/2));
		var handle=arrow?(IntPtr)owner.Current.NativeWindowHandle:WindowFromPoint(point);
		int pid;
		GetWindowThreadProcessId(handle,out pid);
		Require(pid==process.Id && ScreenToClient(handle,ref point),"Wrong window");
		var pos=(IntPtr)((point.Y<<16)+point.X);
		PostMessage(handle,0x200,IntPtr.Zero,pos);
		PostMessage(handle,0x201,(IntPtr)1,pos);
		PostMessage(handle,0x202,IntPtr.Zero,pos);
	}
	static void RunCase(string mode,string input) {
		int page=mode=="merge"?1:mode=="info"?9:mode=="inspect"?10:0;
		string label=page==10?"打开":"添加文件";
		File.WriteAllText("AppConfig.json","{\"保存程序设置\":true,\"最近使用的文档\":{\"源文件\":[\""+input.Replace("\\","\\\\")+"\"]}}");
		int lastRecord;
		using(var log=new EventLog("Application")) {
			var entries=log.Entries;
			lastRecord=entries.Count==0?0:entries[entries.Count-1].Index;
		}
		using(var p=Process.Start(Path.GetFullPath("PDFPatcher.exe"))) {
			try {
				Require(p.WaitForInputIdle(10000) && !p.WaitForExit(1000),"Startup");
				p.Refresh();
				var root=AutomationElement.FromHandle(p.MainWindowHandle);
				((SelectionItemPattern)Find(root,ControlType.ListItem)[page].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				Thread.Sleep(550);
				bool patch=page==0 || page==1 || page==9;
				int before=patch?Find(root,ControlType.DataItem).Length:Rows(p);
				if(mode!="plain") {
					var bar=patch?root:Find(root,ControlType.ToolBar).First(b=>Find(b,ControlType.Button).Any(x=>x.Current.Name.StartsWith(label)));
					var add=Find(bar,ControlType.Button).First(x=>patch?x.Current.AutomationId=="_Recent":x.Current.Name.StartsWith(label));
					if(patch)((InvokePattern)add.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
					else Click(p,bar,add,true);
					Thread.Sleep(500);
					var windows=AutomationElement.RootElement.FindAll(TreeScope.Children,
						new PropertyCondition(AutomationElement.ProcessIdProperty,p.Id));
					var menu=windows.Cast<AutomationElement>().SelectMany(w=>Find(w,ControlType.MenuItem))
						.First(x=>x.Current.Name.EndsWith("A.pdf"));
					if(mode=="dismiss" && patch) {
						menu.SetFocus();
						var r=menu.Current.BoundingRectangle;
						var popup=WindowFromPoint(new System.Drawing.Point((int)(r.Left+5),(int)(r.Top+5)));
						int pid;
						GetWindowThreadProcessId(popup,out pid);
						Require(pid==p.Id,"Unexpected menu owner");
						PostMessage(popup,0x100,(IntPtr)27,IntPtr.Zero);
						PostMessage(popup,0x101,(IntPtr)27,IntPtr.Zero);
					}
					else if(mode=="dismiss") Click(p,bar,add,true);
					else if(mode=="click") Click(p,null,menu,false);
					else ((InvokePattern)menu.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
					Thread.Sleep(1000);
					try {
						Require(menu.Current.IsOffscreen,"Recent menu still visible");
					}
					catch(ElementNotAvailableException) { /* 已销毁的弹出菜单 */ }
				}
				int after=patch?Find(root,ControlType.DataItem).Length:Rows(p);
				Require(before==0 && (page==10?after>0:after==(mode=="plain" || mode=="dismiss"?0:1)),"Rows "+before+" -> "+after);
				Require(p.WaitForInputIdle(5000) && p.CloseMainWindow() && p.WaitForExit(20000),"Normal close");
				using(var log=new EventLog("Application")) {
					var entries=log.Entries;
					var events=Enumerable.Range(0,entries.Count).Reverse().Select(i=>entries[i]).TakeWhile(e=>e.Index>lastRecord)
						.Where(e=>e.InstanceId==1000 && e.Message.Contains(Path.GetFullPath("PDFPatcher.exe"))
							|| e.InstanceId==1026 && e.Message.Contains("PDFPatcher.exe")).ToArray();
					Console.WriteLine("{0} pid={1} rows={2}->{3} exit=0x{4:X8} events={5}",mode,p.Id,before,after,p.ExitCode,events.Length);
					foreach(var e in events) Console.WriteLine(e.Message);
					Require(p.ExitCode==0 && events.Length==0,"Exit failure");
				}
			}
			finally {
				if(!p.HasExited) { p.Kill(); p.WaitForExit(); }
			}
		}
	}
	[STAThread]
	static int Main(string[] args) {
		try {
			var a=Sample("A.pdf","A",12);
			var hash=Hash(a);
			foreach(var mode in args.Length>0?args:new[]{"plain","dismiss","invoke","click","plain","dismiss","invoke","click","merge","info","inspect"}) RunCase(mode,a);
			Require(Hash(a)==hash,"Input changed");
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}
