using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using Point=System.Drawing.Point;

// 单独运行：需要交互桌面，拖动期间不要操作鼠标。
class ExplorerDropTests : SaveDocumentTests {
	[STAThread]
	static int Main() {
		try { ExplorerDrop(); return 0; }
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}

partial class SaveDocumentTests {
	[DllImport("user32.dll")] static extern bool MoveWindow(IntPtr h,int x,int y,int w,int height,bool repaint);
	[DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
	[DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
	[DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
	[DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,int mode);
	[DllImport("user32.dll")] static extern void mouse_event(int flags,int x,int y,int buttons,IntPtr extra);
	[DllImport("user32.dll")] static extern bool SetProcessDPIAware();
	static Point Inside(AutomationElement item,int dx) {
		var r=item.Current.BoundingRectangle;
		return new Point((int)r.Left+dx,(int)(r.Top+r.Height/2));
	}
	static void DragMouse(IntPtr source,Point start,IntPtr dest,Point end) {
		Require(GetAncestor(WindowFromPoint(start),2)==source && GetAncestor(WindowFromPoint(end),2)==dest,"Obscured test window");
		SetCursorPos(start.X,start.Y);
		Thread.Sleep(200);
		mouse_event(2,0,0,0,IntPtr.Zero);
		try {
			Thread.Sleep(150);
			for(int i=1;i<=32;i++) {
				SetCursorPos(start.X+(end.X-start.X)*i/32,start.Y+(end.Y-start.Y)*i/32);
				Thread.Sleep(20);
			}
			Thread.Sleep(300);
		}
		finally { mouse_event(4,0,0,0,IntPtr.Zero); }
		Thread.Sleep(900);
	}
	protected static void ExplorerDrop() {
		SetProcessDPIAware();
		Point original;
		GetCursorPos(out original);
		var folder=Directory.CreateDirectory("Drop-"+Guid.NewGuid().ToString("N"));
		var file=Sample(Path.Combine(folder.FullName,"DropSample.pdf"),"Drop",12);
		var second=Sample(Path.Combine(folder.FullName,"Second.pdf"),"Second",2);
		string hash=Hash(file);
		IntPtr explorer=IntPtr.Zero;
		using(var p=Process.Start(Path.GetFullPath("PDFPatcher.exe"))) {
			try {
				WaitRelease(p,()=>p.MainWindowHandle!=IntPtr.Zero && p.MainWindowTitle.Contains("PDF 补丁丁"),"Startup");
				Thread.Sleep(1000);
				var app=p.MainWindowHandle;
				var root=AutomationElement.FromHandle(app);
				var screen=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
				Require(screen.Width>=1700,"Need a wide desktop");
				MoveWindow(app,screen.Left+650,screen.Top+20,screen.Width-680,screen.Height-50,true);
				Process.Start("explorer.exe","/n,\""+folder.FullName+"\"");
				WaitRelease(p,delegate {
					EnumWindows(delegate(IntPtr h,IntPtr data) {
						if(Class(h)=="CabinetWClass" && AutomationElement.FromHandle(h).Current.Name.EndsWith(folder.Name)) explorer=h;
						return explorer==IntPtr.Zero;
					},IntPtr.Zero);
					return explorer!=IntPtr.Zero;
				},"Explorer window");
				var shell=AutomationElement.FromHandle(explorer);
				var pattern=(WindowPattern)shell.GetCurrentPattern(WindowPattern.Pattern);
				if(pattern.Current.WindowVisualState!=WindowVisualState.Normal) pattern.SetWindowVisualState(WindowVisualState.Normal);
				MoveWindow(explorer,screen.Left+5,screen.Top+50,630,screen.Height-100,true);
				Thread.Sleep(1000);
				var list=shell.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
				var sample=list.Cast<AutomationElement>().Single(x=>x.Current.Name.StartsWith("DropSample"));
				var other=list.Cast<AutomationElement>().Single(x=>x.Current.Name.StartsWith("Second"));
				var header=ById(root,"_HeaderTitle").Single();
				var blank=Inside(header,(int)header.Current.BoundingRectangle.Width/2);
				DragMouse(explorer,Inside(sample,36),app,blank);
				var docs=ById(root,"_Documents").Single();
				var selection=(SelectionPattern)docs.GetCurrentPattern(SelectionPattern.Pattern);
				Require(selection.Current.GetSelection().Single().Current.Name==file,"Window drop");
				Console.WriteLine("PASS Explorer -> window");
				var nav=ById(root,"_Navigation").Single().FindAll(TreeScope.Descendants,
					new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
				((SelectionItemPattern)nav[4].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				Thread.Sleep(400);
				var source=ById(root,"_PathBox")[0];
				var picker=(ValuePattern)source.GetCurrentPattern(ValuePattern.Pattern);
				Require(picker.Current.Value==file,"Transferred source");
				DragMouse(explorer,Inside(other,36),app,Inside(source,60));
				Require(picker.Current.Value==second,"Source picker");
				Console.WriteLine("PASS Explorer -> extraction source");
				((SelectionItemPattern)nav[3].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				Thread.Sleep(400);
				source=ById(root,"_PathBox")[0];
				picker=(ValuePattern)source.GetCurrentPattern(ValuePattern.Pattern);
				Require(picker.Current.Value==second,"Bookmark transferred source");
				((SelectionItemPattern)sample.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				((SelectionItemPattern)other.GetCurrentPattern(SelectionItemPattern.Pattern)).AddToSelection();
				DragMouse(explorer,Inside(sample,36),app,Inside(source,60));
				Require(picker.Current.Value.StartsWith("<选定了 2 个文件>") && ById(root,"_Generate").Length==1,"Bookmark drop");
				Console.WriteLine("PASS Explorer -> bookmark source (two PDFs)");
				foreach(var index in new[]{0,1,7,9}) {
					((SelectionItemPattern)nav[index].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
					Thread.Sleep(400);
					var grid=ById(root,"_Files").Single();
					((SelectionItemPattern)sample.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
					((SelectionItemPattern)other.GetCurrentPattern(SelectionItemPattern.Pattern)).AddToSelection();
					DragMouse(explorer,Inside(sample,36),app,Inside(grid,100));
					var rows=(GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
					Require(rows.Current.RowCount==2,"Grid count "+rows.Current.RowCount);
					var first=rows.GetItem(0,0);
					var last=rows.GetItem(1,0);
					var originalName=first.Current.Name;
					var lastName=last.Current.Name;
					var end=Inside(last,40);
					end.Y=(int)last.Current.BoundingRectangle.Bottom-3;
					DragMouse(app,Inside(first,40),app,end);
					Require(originalName!=lastName && rows.GetItem(0,0).Current.Name==lastName &&
						rows.GetItem(1,0).Current.Name==originalName,"Reorder");
					Console.WriteLine("PASS Explorer -> list "+index+" and mouse reorder");
				}
				((SelectionItemPattern)nav[10].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				Thread.Sleep(400);
				var tree=ById(root,"_Tree").Single();
				((SelectionItemPattern)other.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
				DragMouse(explorer,Inside(other,36),app,Inside(tree,60));
				WaitRelease(p,()=>ById(root,"_StatusText").Any(x=>x.Current.Name==second),"Inspector path");
				Require(tree.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.TreeItem)).Count==3
					&& ((SelectionItemPattern)nav[10].GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected,"Inspector drop");
				Console.WriteLine("PASS Explorer -> inspector");
				Require(p.CloseMainWindow() && p.WaitForExit(10000) && p.ExitCode==0 && Hash(file)==hash,"Exit");
			}
			finally {
				if(explorer!=IntPtr.Zero && AutomationElement.FromHandle(explorer).Current.Name.EndsWith(folder.Name))
					PostMessage(explorer,16,IntPtr.Zero,IntPtr.Zero);
				SetCursorPos(original.X,original.Y);
				if(!p.HasExited) { p.Kill(); p.WaitForExit(); }
			}
		}
	}
}
