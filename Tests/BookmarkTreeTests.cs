using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PDFPatcher.Model;
using PDFPatcher.Common;
using WF = System.Windows.Forms;

class BookmarkTreeTests : ExtractPageTests {
	static readonly Assembly Product=typeof(PDFPatcher.App).Assembly;
	static UserControl view;
	static Window window;
	static TreeView tree;
	static object controller,undo;
	static PdfInfoXmlDocument doc;
	static BookmarkElement[] roots;
	static object Get(object o,string key) { return o.GetType().GetProperty(key,Instance).GetValue(o,null); }
	static object Invoke(object o,string name,params object[] args) {
		return o.GetType().InvokeMember(name,Instance|BindingFlags.InvokeMethod,null,o,args);
	}
	static object Call(string name,params object[] args) { return Invoke(view,name,args); }
	static void Run(string name) { Call("Run",name,true); Pump(); }
	static void Pump() { window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {})); }
	static void Select(params BookmarkElement[] items) {
		view.GetType().GetProperty("SelectedObjects").SetValue(view,items,null);
		Pump();
	}
	static bool Dirty { get { return (bool)Get(undo,"IsDirty"); } }
	static int Count { get { return (int)Get(view,"SelectionCount"); } }
	static void Undo() { Run("_Undo"); }
	static IEnumerable<T> Visuals<T>(DependencyObject parent) where T:DependencyObject {
		for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
			var c=VisualTreeHelper.GetChild(parent,i);
			if(c is T) yield return (T)c;
			foreach(var item in Visuals<T>(c)) yield return item;
		}
	}
	// 仅替代尚未接入的外壳及系统剪贴板；命令、XML、处理器、撤销和控件均来自实际 Release。
	class Host : RealProxy {
		public Host() : base(Product.GetType("PDFPatcher.Functions.Editor.IEditView",true)) {}
		List<BookmarkElement> clipboard;
		public override IMessage Invoke(IMessage message) {
			var call=(IMethodCallMessage)message;
			object result=null;
			switch(call.MethodName) {
				case "GetType": result=Product.GetType("PDFPatcher.Functions.Editor.IEditView"); break;
				case "get_Bookmark": result=view; break;
				case "get_Viewer": break;
				case "get_AffectsDescendantBookmarks": result=Get(view,"AffectsDescendants"); break;
				case "get_InsertBeforeCurrent": result=false; break;
				case "set_CanUndo": case "ResetUndoMenu": break;
				case "CopyBookmarks":
					var snapshot=new PdfInfoXmlDocument();
					clipboard=((List<BookmarkElement>)call.Args[0]).ConvertAll(b=>(BookmarkElement)snapshot.ImportNode(b,true));
					Require(((string)call.Args[1]).Contains(clipboard[0].Title),"clipboard text");
					break;
				case "PasteBookmarks": Call("CopyOrMoveElement",clipboard,call.Args[0],call.Args[1],true,true,Get(view,"AffectsDescendants")); break;
				case "ShowSearch": Search(); break;
				default: throw new Exception(call.MethodName);
			}
			return new ReturnMessage(result,null,0,call.LogicalCallContext,call);
		}
	}
	static void Start() {
		view=(UserControl)Activator.CreateInstance(Product.GetType("PDFPatcher.Views.Editor.BookmarkEditorView",true));
		tree=(TreeView)view.FindName("Tree");
		controller=Product.GetType("PDFPatcher.Functions.Editor.Controller",true).GetConstructors().Single().Invoke(new[]{new Host().GetTransparentProxy()});
		var model=Get(controller,"Model");
		undo=Get(model,"Undo");
		doc=(PdfInfoXmlDocument)Get(model,"Document");
		roots=new BookmarkElement[600];
		for(int i=0;i<roots.Length;i++) {
			var b=roots[i]=doc.BookmarkRoot.AppendBookmark();
			b.SetTitleAndGotoPagePosition("Item "+i,i+1,20);
		}
		roots[0].Title="第一章";
		roots[0].ScaleFactor=1.25f;
		var child=roots[0];
		for(int i=0;i<8;i++) {
			child=child.AppendBookmark();
			child.SetTitleAndGotoPagePosition("Level "+i+new string('文',120),12,20);
		}
		Call("Attach",controller);
		window=new Window {Content=view,Width=540,Height=420};
		window.Show();
		Pump();
	}
	static FrameworkElement Row(BookmarkElement b) {
		return Visuals<Grid>(tree).First(g=>g.Name=="Row" && Get(g.DataContext,"Item")==b);
	}
	static void Aligned(BookmarkElement b) {
		var page=Visuals<TextBlock>(Row(b)).First(t=>t.Name=="PageCell");
		var header=(TextBlock)view.FindName("PageHeader");
		var dx=page.TranslatePoint(new Point(),view).X-header.TranslatePoint(new Point(),view).X;
		Require(Math.Abs(dx)<=1 && Math.Abs(page.ActualWidth-60)<1,"column delta="+dx+" width="+page.ActualWidth+" depth "+b.Title);
	}
	static void Virtualization() {
		Require((int)Call("GetItemCount")==600,"roots");
		Select(roots[0],roots[599]);
		Run("_BookmarkBoldButton");
		Run("_MarkBookmarkBlue");
		var scroll=Visuals<ScrollViewer>(tree).First();
		int max=0;
		for(int i=0;i<6;i++) {
			window.Width=i%2==0 ? 540 : 400;
			Run("_ExpandAll");
			Require((int)Call("GetItemCount")==608,"expanded");
			scroll.ScrollToTop(); Pump();
			Aligned(roots[0]);
			Require(Visuals<TextBlock>(Row(roots[0])).Any(t=>t.Text=="125%"),"zoom value");
			var deep=(BookmarkElement)Call("GetBookmark",8);
			Aligned(deep);
			scroll.ScrollToEnd(); Pump();
			var row=Row(roots[599]);
			Require(Count==2 && (bool)Get(row.DataContext,"Selected") && roots[599].MarkerColor!=0
				&& Visuals<TextBlock>(row).First(t=>t.Name=="Title").FontWeight==FontWeights.Bold,"recycled style");
			var plain=Row(roots[598]);
			Require(!Equals(((Grid)plain).Background,((Grid)row).Background),"selected background");
			Require(!(bool)Get(plain.DataContext,"Selected") && Visuals<TextBlock>(plain).First(t=>t.Name=="Title").FontWeight==FontWeights.Normal,"leaked style");
			max=Math.Max(max,Visuals<TreeViewItem>(tree).Count());
			Run("_CollapseAll");
			Require((int)Call("GetItemCount")==600 && Count==2,"collapsed");
		}
		Require(max>0 && max<150,"realized "+max);
		Undo();
		Require(!Dirty && roots[599].TextStyle==System.Drawing.FontStyle.Regular,"undo bold");
		Run("_SelectBlueMarks");
		Require(Count==2,"mark select");
		Run("_UnmarkBookmark");
		Require(!(bool)Get(view,"HasMarker"),"unmark");
		var nested=(BookmarkElement)roots[0].FirstChild.FirstChild;
		Select(nested);
		Call("Collapse",roots[0]); Pump();
		Require(Count==0 && Get(view,"Focused")==null,"hidden selection cannot be edited");
		Call("Expand",roots[0]); Pump();
		Require(Count==1 && Get(view,"Focused")==nested && (bool)Get(Row(nested).DataContext,"Current"),"restore child focus");
		Run("_CollapseAll");
		Console.WriteLine("PASS 608 nodes, 6 expand/scroll/collapse cycles, max realized at end="+max);
	}
	static void Key(TextBox input,Key key) {
		input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
		Pump();
	}
	static TextBox Editor() {
		Pump();
		return Visuals<TextBox>(tree).Single(t=>t.IsVisible);
	}
	static void Edit() {
		Call("BeginEdit",roots[380]);
		var input=Editor();
		input.Text="新标题";
		Key(input,System.Windows.Input.Key.Escape);
		Require(!Dirty && roots[380].Title=="Item 380","cancel");
		Call("BeginEdit",roots[380]);
		input=Editor();
		input.Text="新标题";
		Key(input,System.Windows.Input.Key.Enter);
		Require(Dirty && roots[380].Title=="新标题","commit");
		Undo();
		Require(!Dirty && roots[380].Title=="Item 380","undo");
		Call("BeginEdit",roots[380]);
		EditLines(Editor());
		Require(Dirty && roots[380].Title=="第一行\r\n第二行","multiline title");
		Undo();
		Run("_EditPage");
		input=Editor();
		input.Text="0";
		Key(input,System.Windows.Input.Key.Enter);
		Require(!Dirty && roots[380].Page==381 && input.IsVisible,"invalid page");
		input.Text="15";
		Key(input,System.Windows.Input.Key.Enter);
		Require(Dirty && roots[380].Page==15,"page");
		Undo();
		Run("_InsertBookmark");
		Require(doc.Bookmarks.Count==601 && Dirty,"insert");
		Key(Editor(),System.Windows.Input.Key.Escape);
		Undo();
		Require(doc.Bookmarks.Count==600 && !Dirty,"undo insert");
		Console.WriteLine("PASS offscreen edit, cancel, commit, page validation, insert and undo");
	}
	static void Selection() {
		Select(roots[2]);
		Call("Pick",roots[8],ModifierKeys.Shift);
		Call("Pick",roots[4],ModifierKeys.Control);
		Require(Count==6 && (int)Get(view,"SelectedIndex")==2,"range");
		Run("_IncrementPageNumber");
		Require(roots[2].Page==4 && roots[4].Page==5 && roots[8].Page==10,"batch page");
		Undo();
		Run("_BookmarkItalicButton");
		Require(roots[8].TextStyle==System.Drawing.FontStyle.Italic && roots[4].TextStyle==0,"batch italic");
		Undo();
		Run("_SelectAll"); Require(Count==600,"all");
		Run("_InvertSelection"); Require(Count==0,"invert");
		Run("“第N章”"); Require(Count==1 && Get(view,"Focused")==roots[0],"quick");
		((CheckBox)view.FindName("IncludeChildren")).IsChecked=true;
		Run("_IncrementPageNumber");
		var child=(BookmarkElement)roots[0].FirstChild;
		Require(child.Page==13 && roots[0].Page==2,"descendant");
		Undo();
		Select(roots[0],child);
		Require(((IList)Call("GetSelectedElements",false)).Count==1,"nested selection");
		Run("_DeleteBookmark");
		Require(doc.Bookmarks.Count==599 && roots[0].ParentNode==null,"delete");
		Undo();
		Require(doc.Bookmarks[0]==roots[0] && child.ParentNode==roots[0] && !Dirty,"undo delete");
		Select(roots[10]);
		tree.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(tree),0,System.Windows.Input.Key.Add){RoutedEvent=Keyboard.PreviewKeyDownEvent});
		Require(roots[10].Page==12 && Dirty,"key plus");
		Undo();
		Visuals<Button>(view).First(b=>(string)b.Tag=="_BookmarkBoldButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Require(roots[10].TextStyle==System.Drawing.FontStyle.Bold,"toolbar");
		Undo();
		tree.ContextMenu.Items.OfType<MenuItem>().First(m=>(string)m.Tag=="_BookmarkItalicButton").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
		Require(roots[10].TextStyle==System.Drawing.FontStyle.Italic,"menu");
		Undo();
		Console.WriteLine("PASS range, toggle, quick, styles, batch pages, descendants, delete and undo");
	}
	static void MergeAndReload() {
		var a=roots[11]; var b=roots[12];
		var comment=b.AppendChild(doc.CreateComment("keep"));
		Select(a,b);
		var before=doc.OuterXml;
		Run("_MergeBookmark");
		Require(_Error!=null && !Dirty && doc.OuterXml==before,"merge guard");
		_Error=null;
		b.RemoveChild(comment);
		Run("_MergeBookmark");
		Require(Dirty && doc.Bookmarks.Count==599 && a.Title.Contains(b.Title),"merge");
		Undo();
		Require(!Dirty && a.Title=="Item 11" && a.NextSibling==b,"undo merge");
		var small=new PdfInfoXmlDocument();
		var first=small.BookmarkRoot.AppendBookmark();
		first.Title="Fresh";
		Invoke(controller,"LoadInfoDocument",small,false);
		Pump();
		Require((int)Call("GetItemCount")==1 && Count==0 && Get(view,"Focused")==null && !Dirty,"reload");
		Aligned(first);
		Require(Visuals<ScrollViewer>(tree).First().ScrollableHeight==0,"no scroll");
		Select(first);
		Run("_DeleteBookmark");
		Require((int)Call("GetItemCount")==0 && Dirty,"delete last");
		Undo();
		Require((int)Call("GetItemCount")==1 && !Dirty,"restore last");
		Console.WriteLine("PASS merge guard and undo, reload, header without scrollbar, last node deletion");
	}
	static void Move() {
		var before=doc.OuterXml;
		var items=new List<BookmarkElement>{roots[2],roots[3]};
		Call("CopyOrMoveElement",items,roots[0],true,true,false,false);
		Require(roots[2].ParentBookmark==roots[0] && roots[2].NextSibling==roots[3],"move");
		Undo();
		Require(doc.OuterXml==before,"move undo");
		Call("CopyOrMoveElement",new List<BookmarkElement>{roots[0]},roots[0].FirstChild,true,true,false,false);
		Require(!Dirty && doc.OuterXml==before,"cycle");
		Select(roots[0]);
		Run("_Copy");
		Select(roots[10]);
		Run("_Paste");
		var copied=(BookmarkElement)roots[10].NextSibling;
		Require(copied!=roots[0] && copied.OuterXml==roots[0].OuterXml,"deep paste");
		Undo();
		Select(roots[7]);
		Run("_LevelDown");
		Require(roots[7].ParentBookmark==roots[6],"level down");
		Run("_LevelUp");
		Require(roots[7].ParentBookmark==null,"level up");
		Undo(); Undo();
		// 移走最后一个孩子后 XmlDocument 会将空元素输出为成对标签。
		var normalized=new System.Xml.XmlDocument();
		normalized.LoadXml(doc.OuterXml);
		foreach(System.Xml.XmlElement leaf in normalized.SelectNodes("//*[not(node())]")) leaf.IsEmpty=true;
		Require(!Dirty && normalized.OuterXml==before,"levels undo");
		Console.WriteLine("PASS move, cycle rejection, snapshot paste, levels, XML undo");
	}
	static void Search() {
		var type=Product.GetType("PDFPatcher.Processor.BookmarkMatcher");
		var method=type.GetMethod("Create",BindingFlags.NonPublic|BindingFlags.Static);
		var matcher=method.Invoke(null,new object[]{"Item 39",Enum.ToObject(method.GetParameters()[1].ParameterType,0),true,false});
		Require(((IList)Call("SearchBookmarks",matcher)).Count==11 && Count==11,"search");
		var form=(Window)Activator.CreateInstance(Product.GetType("PDFPatcher.Views.Dialogs.BookmarkSearchDialog"),Instance,null,
			new object[]{controller,new Func<bool>(()=>true)},null);
		((ComboBox)form.FindName("_Text")).Text="Match";
		Require((int)Invoke(form,"Replace",matcher)==11,"replace");
		form.Close();
	}
	static void DialogsTest() {
		Run("_SearchReplace");
		Require(roots[39].Title=="Match" && roots[390].Title=="Match0","replaced");
		Undo();
		Select(roots[30]);
		using(var timer=new WF.Timer{Interval=100}) {
			timer.Tick+=delegate {
				foreach(Window f in window.OwnedWindows) {
					if(f.GetType().Name!="ActionEditorDialog") continue;
					timer.Stop();
					((TextBox)f.FindName("_TitleBox")).Text="Action edit";
					((Button)f.FindName("_OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
					if(f.IsVisible) f.Close();
					return;
				}
			};
			timer.Start();
			Run("_BookmarkAction");
		}
		Require(roots[30].Title=="Action edit" && Dirty,"action editor");
		Undo();
		Require(roots[30].Title=="Item 30" && !Dirty,"action undo");
		Console.WriteLine("PASS search, replace 11, action dialog and undo");
	}
	[STAThread] static int Main() {
		try {
			var app=new Application();
			Dialogs.Current=new BookmarkTreeTests();
			Start(); Virtualization(); Edit(); Selection(); Move(); DialogsTest(); MergeAndReload();
			window.Close();
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}
