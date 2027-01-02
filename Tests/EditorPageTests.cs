using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Views.Editor;
using iTextSharp.text.pdf;
using D=System.Drawing;
using WF=System.Windows.Forms;

class EditorPageTests : SaveDocumentTests {
	[STAThread]
	static int Main(string[] args) {
		bool partialRun=args.Length==1 && args[0]=="--partial-editor";
		bool ocrBookmarks=args.Length==1 && args[0]=="--ocr-bookmarks";
		if(args.Length!=0 && !partialRun && !ocrBookmarks) return 2;
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try { Integration(app.MainWindow,partialRun,ocrBookmarks); }
			catch(Exception ex) {
				Console.Error.WriteLine(ex);
				try { ReleaseEditor(); }
				finally { app.Shutdown(1); }
			}
		}));
		return app.Run();
	}
}

partial class SaveDocumentTests {
	static EditorPage editor;
	static object viewer,tree;
	static PdfInfoXmlDocument document;
	static bool? wait;
	protected static void ReleaseEditor() {
		if(Window==null)return;
		foreach(ComboBoxItem entry in ((ComboBox)Window.FindName("_Documents")).Items) {
			var page=(EditorPage)entry.Tag;
			if(page.IsDisposed)continue;
			bool stopped=false;
			Call(page,"CloseWhenIdle",new Action(()=>stopped=true));
			Until(()=>stopped);
			page.Dispose();
		}
	}
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		Require(message.Contains("任务尚未结束"),"unexpected dirty editor");
		return wait;
	}
	static void Set(object target,string name,object value) {
		target.GetType().GetProperty(name,Instance).SetValue(target,value,null);
	}
	static object Call(object target,string name,params object[] args) {
		return target.GetType().GetMethods(Instance).Single(m=>m.Name==name && m.GetParameters().Length==args.Length).Invoke(target,args);
	}
	static void Pump() { Until(()=>true); }
	static void Open(string path) {
		((EditorPage)Page()).ExecuteCommand("OpenFile",path);
		editor=(EditorPage)Page();
		Until(()=>!editor.IsBusy);
		Require(editor.DocumentPath==path && _Error==null,"editor source");
		viewer=Field(editor,"_ViewerBox");
		tree=Field(editor,"_BookmarkBox");
		Require(((FrameworkElement)tree).IsEnabled && ((Button)Field(editor,"SaveButton")).IsEnabled,"editor unlocked after load");
		document=(PdfInfoXmlDocument)Prop(Prop(Field(editor,"_controller"),"Model"),"Document");
		Set(viewer,"LiteralZoom","100%");
		Pump();
	}
	static void Pin(int page,int x,int y) {
		var origin=(D.Point)Call(viewer,"GetVirtualImageOffset",page);
		origin.Offset(x,y);
		Set(viewer,"PinPoint",origin);
	}
	static void Dismiss(string command,string name) {
		bool seen=false;
		using(var timer=new WF.Timer{Interval=100}) {
			timer.Tick+=delegate {
				foreach(Window f in Window.OwnedWindows) if(f.GetType().Name==name) {
					timer.Stop();
					seen=true;
					f.Close();
					return;
				}
			};
			timer.Start();
			editor.ExecuteCommand(command);
		}
		Require(seen && _Error==null,"dialog "+name);
	}
	static void Press(Window w,string name) {
		((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
	}
	static void Input(Action run,Action<Window> check,string name="BookmarkInputDialog") {
		Exception error=null;
		bool seen=false;
		Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Application.Current.Windows.Cast<Window>().SingleOrDefault(x=>x.GetType().Name==name);
			if(w==null)return;
			seen=true;
			try { check(w); }
			catch(Exception ex) { error=ex; }
			finally { if(w.IsVisible)w.Close(); }
		}));
		run();
		if(error!=null)throw error;
		Require(seen,"WPF input "+name+" "+_Error);
	}
	static void PropertyTests() {
		var before=document.OuterXml;
		var item=(System.Xml.XmlElement)document.Bookmarks[1];
		// 撤销删除的属性时，XmlElement.SetAttribute 会将它追加到末尾。
		Func<string[]> attributes=()=>item.Attributes.Cast<System.Xml.XmlAttribute>().Select(a=>a.OuterXml).OrderBy(a=>a).ToArray();
		var initial=attributes();
		var surrounding=before.Replace(item.OuterXml,"<selected/>");
		foreach(var choice in new[]{"适合区域","命名位置","打开外部PDF文档","打开网址","启动程序","执行脚本","无"}) {
			Call(tree,"SelectObject",item);
			Input(()=>editor.ExecuteCommand("_BookmarkAction"),delegate(Window w) {
				Require(w.Owner==Window,"action owner");
				var action=(ComboBox)w.FindName("_ActionBox");
				action.SelectedItem=choice=="适合区域" || choice=="命名位置"?"转到页面":choice;
				((TextBox)w.FindName("_TitleBox")).Text="动作测试";
				if(choice=="适合区域") {
					((ComboBox)w.FindName("_ZoomRateBox")).Text=choice;
					((TextBox)w.FindName("_PageBox")).Text="1.2";
					Press(w,"_OkButton");
					Require(w.IsVisible && document.OuterXml==before,"invalid page");
					((TextBox)w.FindName("_PageBox")).Text="4";
					((TextBox)w.FindName("_LeftBox")).Text="20";
					((TextBox)w.FindName("_TopBox")).Text="100";
					((TextBox)w.FindName("_WidthBox")).Text="30";
					((TextBox)w.FindName("_HeightBox")).Text="40";
				}
				else if(choice=="命名位置") {
					((RadioButton)w.FindName("_GotoNamedDestBox")).IsChecked=true;
					((TextBox)w.FindName("_NamedBox")).Text="chapter";
				}
				else if(choice=="执行脚本") ((TextBox)w.FindName("_ScriptContentBox")).Text="/* sample */";
				else ((TextBox)w.FindName("_PathBox")).Text="sample";
				Press(w,"_OkButton");
				Require(!w.IsVisible,"accepted "+choice);
			},"ActionEditorDialog");
			Require(editor.IsDirty && item.GetAttribute("文本")=="动作测试","dirty "+choice);
			if(choice=="适合区域")Require(item.GetAttribute("右")=="50" && item.GetAttribute("下")=="60","rectangle");
			else if(choice=="命名位置")Require(!item.HasAttribute("页码") && item.GetAttribute("命名位置")=="chapter","named");
			else if(choice=="无")Require(!item.HasAttribute("动作") && !item.HasAttribute("页码"),"no action");
			else Require(item.GetAttribute("动作")==choice && item.HasAttribute(choice=="执行脚本"?"脚本内容":"路径"),choice);
			editor.ExecuteCommand("_Undo");
			before=document.OuterXml;
			Require(!editor.IsDirty && initial.SequenceEqual(attributes()) && before.Replace(item.OuterXml,"<selected/>")==surrounding,"action undo "+choice);
		}
		foreach(bool accept in new[]{false,true,false}) {
			Input(()=>editor.ExecuteCommand("_Properties"),delegate(Window w) {
				Require(w.Owner==Window && ((TextBox)w.FindName("_FilePathBox")).Text==editor.DocumentPath,"info owner");
				var fields=(System.Collections.Generic.Dictionary<string,TextBox>)Field(w,"_boxes");
				if(editor.IsDirty)Require(fields["标题"].Text=="新标题","reopen title");
				fields["标题"].Text="新标题";
				fields["作者"].Text="新作者";
				if(accept)Press(w,"_OkButton");
			},"DocumentInfoDialog");
			if(accept)Require(editor.IsDirty && document.InfoNode.Author=="新作者","metadata dirty");
			else if(!editor.IsDirty)Require(document.OuterXml==before,"metadata cancel");
		}
		editor.ExecuteCommand("_Undo");
		Require(document.OuterXml==before && !editor.IsDirty,"metadata undo");
		var context=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext");
		var original=context.GetProperty("Editor").GetValue(null,null);
		Input(()=>editor.ExecuteCommand("_SavePDF"),delegate(Window save) {
			Input(()=>Press(save,"_Options"),delegate(Window options) {
				Require(options.Owner==save && !((TabControl)options.FindName("_Tabs")).Items.Contains(options.FindName("_MetadataTab")),"nested save");
				((PDFPatcher.PatcherOptions)options.DataContext).RemoveBookmarks=true;
				Press(options,"_Accept");
			},"PatcherOptionsDialog");
			Input(()=>Press(save,"_Options"),w=>Require(((PDFPatcher.PatcherOptions)w.DataContext).RemoveBookmarks,"draft"),"PatcherOptionsDialog");
		},"SavePdfDialog");
		Require(original==context.GetProperty("Editor").GetValue(null,null) && !((PDFPatcher.PatcherOptions)original).RemoveBookmarks,"save options cancelled");
		Console.WriteLine("PASS action types, rectangle, named, metadata undo, nested save draft and cancel");
	}
	static void InputTests() {
		var before=document.OuterXml;
		foreach(string cmd in new[]{"坐标缩放","_ChangeCoordinates","_ShiftMultiPageNumber","_ShiftMultiPageNumberTakeFollowing"}) {
			Input(()=>editor.ExecuteCommand(cmd),delegate(Window w) {
				Require(w.Owner==Window,"owner");
				if(cmd.Contains("Shift"))Require(((CheckBox)w.FindName("_Following")).IsChecked==cmd.EndsWith("Following"),"shift default");
			});
			Require(before==document.OuterXml && !editor.IsDirty,"cancel "+cmd);
		}
		foreach(string value in new[]{"1.5","保持不变","-1000","1000","299999","-299999"}) {
			bool zoom=value=="1.5" || value=="保持不变";
			bool coordinate=value.EndsWith("1000");
			var cmd=zoom?"坐标缩放":coordinate?"_ChangeCoordinates":"_ShiftMultiPageNumber";
			Call(tree,"SelectObject",document.Bookmarks[1]);
			Input(()=>editor.ExecuteCommand(cmd),delegate(Window w) {
				Action<string> set=delegate(string text) {
					if(zoom)((ComboBox)w.FindName("_Rate")).Text=text;
					else ((TextBox)w.FindName(coordinate?"_Amount":"_Pages")).Text=text;
					Press(w,"_Accept");
				};
				if(coordinate)((RadioButton)w.FindName("_Absolute")).IsChecked=true;
				set("");
				Require(w.IsVisible,"reject empty");
				set(zoom?"NaN":coordinate?"1000.01":"-300000");
				Require(w.IsVisible,"reject invalid");
				set(value);
				Require(!w.IsVisible && w.DialogResult==true,"accept "+value);
			});
			var item=(BookmarkElement)document.Bookmarks[1];
			if(value=="1.5")Require(item.GetAttribute("比例")=="1.5","zoom applied");
			if(coordinate)Require(item.GetAttribute("上")==value,"coordinate applied");
			if(value=="299999")Require(item.GetAttribute("页码")=="300004","shift applied");
			if(editor.IsDirty)editor.ExecuteCommand("_Undo");
			Require(!editor.IsDirty && before==document.OuterXml,"undo "+value);
		}
		Console.WriteLine("PASS input boundaries, cancellation and undo");
	}
	static void CommandsTest(bool partialRun) {
		Call(tree,"SelectObject",document.Bookmarks[1]);
		var item=(BookmarkElement)document.Bookmarks[1];
		var previous=item.ForeColor;
		var colorItem=((MenuItem)editor.FindName("BookmarkMenu")).Items.OfType<MenuItem>().Single(i=>i.Header.ToString()=="文字颜色…");
		foreach(bool accept in new[]{false,true}) {
			ChooseColor(Window,accept,()=>colorItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
			Require(accept?item.ForeColor.ToArgb()==D.Color.FromArgb(25,75,125).ToArgb():item.ForeColor==previous,"editor color");
		}
		editor.ExecuteCommand("_Undo");
		Require(item.ForeColor==previous && !editor.IsDirty,"undo editor color");
		Dismiss("_BookmarkAction","ActionEditorDialog");
		InputTests();
		Dismiss("_Properties","DocumentInfoDialog");
		PropertyTests();
		Pin(1,60,60);
		editor.ExecuteCommand("_PageProperties");
		var properties=(Window)Field(editor,"_pageForm");
		Require(properties.IsVisible && properties.Owner==Window && (int)Prop(properties,"PageNumber")==1,"page properties");
		DragTool(properties,partialRun);
		Require(((TextBox)properties.FindName("_Dimensions")).Text.Contains("595"),"page width");
		var tabs=(TabControl)properties.FindName("_MainTab");
		tabs.SelectedIndex=1;
		Require(((DataGrid)properties.FindName("_TextStyleBox")).Items.Count>0,"text styles");
		tabs.SelectedIndex=2;
		Require(((string)Field(properties,"_commands")).Contains("PAGE"),"page operators");
		tabs.SelectedIndex=3;
		Require(((DataGrid)properties.FindName("_ImagesBox")).ItemsSource!=null,"image list");
		Window.Activate();
		Pump();
		Require(!properties.IsVisible && Field(editor,"_pageForm")==null,"page deactivate");
		editor.GetType().GetInterface("IEditView").GetMethod("ShowPageLabel").Invoke(editor,new object[]{1});
		var label=(Window)Field(editor,"_labelForm");
		DragTool(label,partialRun);
		Set(label.FindName("_StartAtBox"),"Value",1.5);
		Press(label,"_OkButton");
		Require(label.IsVisible && !editor.IsDirty && ((TextBlock)label.FindName("_Error")).Text.Length>0,"fractional label");
		Window.Activate();
		Pump();
		Press(label,"_OkButton");
		Require(!label.IsVisible && Field(editor,"_labelForm")==null && !editor.IsDirty,"label deactivate and stale OK");
		var png=Path.GetFullPath("page.png");
		Choose(png,()=>editor.ExecuteCommand("_SavePageImage"));
		using(var image=D.Image.FromFile(png)) Require(image.Size==((D.Bitmap)Call(viewer,"GetPageImage",1)).Size,"page PNG");
		var hash=Hash(png);
		Reply=false; Prompt=null;
		Choose(png,()=>editor.ExecuteCommand("_SavePageImage"));
		Require(Prompt.Contains(png) && Hash(png)==hash,"decline PNG");
		Prompt=null;
		var registry=typeof(EditorPage).Assembly.GetType("PDFPatcher.Functions.Editor.EditorCommands")
			.GetField("__Commands",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
		var commands=(IDictionary)Field(registry,"_container");
		Require(commands.Count==103,"registry");
		Call(tree,"SelectObject",document.Bookmarks[1]);
		editor.ExecuteCommand("_LevelDown");
		Require(document.Bookmarks.Count==2,"level down");
		editor.ExecuteCommand("_LevelUp");
		Require(document.Bookmarks.Count==3,"level up");
		editor.ExecuteCommand("_Undo");
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty && document.Bookmarks.Count==3,"levels undo");
		foreach(string name in commands.Keys) {
			var group=commands[name].GetType().Name.Split('`')[0];
			if(group=="QuickSelectCommand") {
				editor.ExecuteCommand(name);
				if(name=="“第N章”") Require((int)Prop(tree,"SelectionCount")==3,"chapter pattern");
			}
			if(group=="BookmarkSelectionCommand") {
				editor.ExecuteCommand("_SelectAll");
				editor.ExecuteCommand(name);
			}
			if(group=="SimpleBookmarkCommand" || group=="BookmarkStyleCommand" ||
				group=="BookmarkActionCommand" && !name.StartsWith("_") && name!="坐标缩放" ||
				new[]{"_SetCurrentCoordinates","_Delete","_DeleteBookmark","_IncrementPageNumber","_DecrementPageNumber","_LevelDown"}.Contains(name)) {
				Call(tree,"SelectObject",document.Bookmarks[1]);
				var saved=document.Bookmarks.Count;
				editor.ExecuteCommand(name);
				if(editor.IsDirty) editor.ExecuteCommand("_Undo");
				Require(!editor.IsDirty && document.Bookmarks.Count==saved && _Error==null,"undo "+name);
			}
			Require(_Error==null,name);
		}
		foreach(var color in new[]{"Red","Yellow","Green","Blue","Cyan","Purple"}) {
			Call(tree,"SelectObject",document.Bookmarks[0]);
			editor.ExecuteCommand("_MarkBookmark"+color);
			editor.ExecuteCommand("_SelectNone");
			editor.ExecuteCommand("_Select"+color+"Marks");
			Require((int)Prop(tree,"SelectionCount")==1,"mark "+color);
			editor.ExecuteCommand("_UnmarkBookmark");
		}
		editor.ExecuteCommand("_MarkBookmarkRed");
		Reply=true; Prompt=null;
		editor.ExecuteCommand("_ClearBookmarkMarks");
		Require(!(bool)Prop(tree,"HasMarker") && Prompt!=null,"clear marks");
		Prompt=null;
		var state=Window.WindowState;
		bool full=false;
		foreach(var name in new[]{"_NextPage","_PreviousPage","_LastPage","_FirstPage","_ScrollHorizontal","_ScrollHorizontalLeftToRight","_ScrollVertical",
			"_GrayColorSpace","_TrueColorSpace","_InvertColor","_MoveMode","_SelectionMode","_FullPageScroll","_ShowTextBorders","_DarkMode","_GreenMode","_ShowAnnotations","_FullScreen","_FullScreen"}) {
			editor.ExecuteCommand(name);
			Pump();
			Require(_Error==null,"viewer "+name);
			if(name=="_FullScreen") {
				full=!full;
				Require(Window.WindowState==(full?WindowState.Maximized:state) && (Window.WindowStyle==WindowStyle.None)==full,"visible fullscreen");
				Require(((FrameworkElement)Window.FindName("_ExitFullScreen")).IsVisible==full && ((FrameworkElement)Window.FindName("_StatusBar")).IsVisible!=full
					&& ((FrameworkElement)Window.FindName("_Navigation")).IsVisible!=full,"editor fullscreen chrome");
			}
		}
		Set(viewer,"LiteralZoom","100%");
		Pump();
		Require((int)Prop(viewer,"CurrentPageNumber")==1 && (bool)Prop(viewer,"InvertColor") && !(bool)Prop(viewer,"GrayScale"),"viewer commands");
		editor.ExecuteCommand("_InvertColor");
		editor.ExecuteCommand("_GreenMode");
		editor.ExecuteCommand("_ShowTextBorders");
		editor.ExecuteCommand("_ShowAnnotations");
		editor.ExecuteCommand("_MoveMode");
		Pin(1,85,100);
		editor.ExecuteCommand("_AutoBookmark");
		var auto=(Window)Field(editor,"_autoBookmarkForm");
		Require(auto.IsVisible && auto.Owner==Window,"auto form");
		DragTool(auto,partialRun);
		auto.Close();
		var bitmap=(D.Bitmap)Call(viewer,"GetPageImage",1);
		Pin(1,(int)(bitmap.Width*48.0/595),(int)(bitmap.Height*50.0/842));
		editor.ExecuteCommand("_AutoBookmarkLevel1");
		auto=(Window)Field(editor,"_autoBookmarkForm");
		var styles=(DataGrid)auto.FindName("_BookmarkConditionBox");
		Require(auto.IsVisible && styles.Items.Count>0,"auto style");
		styles.SelectedIndex=0;
		var style=Prop(styles.SelectedItem,"Style");
		ColorTest(auto,styles.SelectedItem,false);
		ColorTest(auto,styles.SelectedItem,true);
		var menu=(MenuItem)auto.FindName("_SetPatternMenu");
		var custom=menu.Items.OfType<MenuItem>().Single(i=>Object.Equals(i.Tag,"CustomPattern"));
		Action pattern=()=>custom.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
		Input(pattern,delegate(Window w) {
			Require(w.Owner==auto,"pattern owner");
			((TextBox)w.FindName("_Expression")).Text="[";
			Press(w,"_Accept");
			Require(w.IsVisible,"invalid pattern");
			((TextBox)w.FindName("_Expression")).Text=".*";
			((CheckBox)w.FindName("_Case")).IsChecked=true;
			Press(w,"_Accept");
		});
		var savedPattern=(MatchPattern)Field(style,"MatchPattern");
		Require(savedPattern.Text==".*" && savedPattern.MatchCase,"pattern applied");
		var xml=Path.GetFullPath("styles.xml");
		Set(styles.SelectedItem,"Level",3);
		Set(Prop(styles.SelectedItem,"Bookmark"),"IsBold",true);
		Choose(xml,()=>Call(auto,"SaveList",null,null));
		Require(File.Exists(xml) && File.ReadAllText(xml).Contains("autoBookmark"),"save styles");
		Call(auto,"Remove",null,null);
		Require(styles.Items.Count==0,"remove style");
		Choose(xml,()=>Call(auto,"LoadList",null,null));
		styles.SelectedIndex=0;
		style=Prop(styles.SelectedItem,"Style");
		savedPattern=(MatchPattern)Field(style,"MatchPattern");
		Require((int)Field(style,"Level")==3 && (bool)Prop(Field(style,"Bookmark"),"IsBold") && savedPattern.Text==".*" && savedPattern.MatchCase,"reload styles");
		Set(styles.SelectedItem,"Level",1);
		File.WriteAllText(xml,"<autoBookmark><style/></autoBookmark>");
		Choose(xml,()=>Call(auto,"LoadList",null,null));
		Require(_Error!=null && style==Prop(styles.SelectedItem,"Style"),"reject bad style without losing list");
		_Error=null;
		Choose(null,()=>Call(auto,"LoadList",null,null));
		Require(styles.Items.Count==1 && _Error==null,"cancel style load");
		Input(pattern,delegate(Window w) { ((TextBox)w.FindName("_Expression")).Text="cancel"; });
		Require(savedPattern==Field(style,"MatchPattern"),"pattern cancel");
		Input(pattern,delegate(Window w) {
			var box=(TextBox)w.FindName("_Expression");
			Require(box.Text==".*","pattern reopen");
			box.Clear();
			Press(w,"_Accept");
		});
		Require(Field(style,"MatchPattern")==null,"clear pattern");
		((CheckBox)auto.FindName("_KeepExistingBookmarksBox")).IsChecked=false;
		Press(auto,"_AutoBookmarkButton");
		Require(editor.IsDirty && document.Bookmarks.Count==12,"generated 12");
		auto.Close();
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty && document.Bookmarks.Count==3,"undo generated");
		editor.ExecuteCommand("_BookmarkHere");
		var insert=(Window)Field(editor,"_insertForm");
		var title=(TextBox)insert.FindName("_TitleBox");
		Pump();
		CheckPlacement(insert);
		DragTool(insert,partialRun);
		Require(insert.IsVisible && title.Text.Contains("PAGE") && title.IsKeyboardFocused && title.SelectedText==title.Text,"native title");
		title.Clear();
		Press(insert,"_OkButton");
		Require(insert.IsVisible && !editor.IsDirty,"empty insert");
		ToolKey(insert,WF.Keys.Escape);
		Require(!insert.IsVisible,"escape hides insert");
		Require(Window.IsActive && editor.IsKeyboardFocusWithin && !((FrameworkElement)Field(viewer,"Pin")).IsVisible,"editor focus and pin");
		editor.ExecuteCommand("_BookmarkHere");
		Window.Activate();
		Pump();
		Require(!insert.IsVisible && !editor.IsDirty,"deactivate insert");
		editor.ExecuteCommand("_BookmarkHere");
		title.Text="测试书签";
		ToolKey(insert,WF.Keys.Enter);
		Require(!insert.IsVisible,"enter hides insert");
		Require(editor.IsDirty && document.Bookmarks.Count==4,"keyboard insert");
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty && document.Bookmarks.Count==3,"undo insert");
		Set(viewer,"SelectionRegion",D.RectangleF.Empty);
		Console.WriteLine("PASS dialogs, PNG, actions, selection, patterns, marks, viewer settings and fullscreen");
	}
	[StructLayout(LayoutKind.Sequential)]
	struct Bounds { public int Left,Top,Right,Bottom; }
	[DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint command);
	static void ColorTest(Window auto,object row,bool accept) {
		var old=Prop(Prop(row,"Bookmark"),"ForeColor");
		ChooseColor(auto,accept,()=>Call(auto,"PickColor",new Button { DataContext=row },null));
		var current=(D.Color)Prop(Prop(row,"Bookmark"),"ForeColor");
		Require(auto.IsVisible && (accept?current.ToArgb()==D.Color.FromArgb(25,75,125).ToArgb():old.Equals(current)),"color "+accept+" "+current);
		if(accept)Console.WriteLine("PASS color owner, cancel and RGB "+current);
	}
	static void ChooseColor(Window window,bool accept,Action open) {
		var owner=new System.Windows.Interop.WindowInteropHelper(window).Handle;
		bool owned=false;
		int ticks=0;
		using(var timer=new WF.Timer { Interval=150 }) {
			timer.Tick+=delegate {
				EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr h,IntPtr p) {
					if(Class(h)!="#32770" || !IsWindowVisible(h))return true;
					owned=GetWindow(h,4)==owner;
					if(accept && ++ticks<4) {
						SendMessage(GetDlgItem(h,706),12,p,"25");
						SendMessage(GetDlgItem(h,707),12,p,"75");
						SendMessage(GetDlgItem(h,708),12,p,"125");
						PostMessage(h,0x111,(IntPtr)1,p);
					}
					else PostMessage(h,0x10,p,p);
					return false;
				},IntPtr.Zero);
			};
			timer.Start();
			open();
		}
		Require(owned,"color owner");
	}
	static void MergeDialogs() {
		var nav=(ListBox)Window.FindName("_Navigation");
		nav.SelectedIndex=1;
		var merge=(FrameworkElement)Page();
		var grid=(DataGrid)merge.FindName("_Files");
		Action<string,string[]> command=(name,paths)=>merge.GetType().GetMethod("ExecuteCommand",Instance).Invoke(merge,new object[]{name,paths});
		Choose(null,()=>command("Folder",new string[0]));
		Require(grid.Items.Count==0,"cancel folder");
		var folder=Directory.CreateDirectory("合并 目录").FullName;
		Choose(folder,()=>command("Folder",new string[0]));
		Until(()=>!(bool)Prop(merge,"IsAddingFiles"));
		Require(grid.Items.Count==1,"merge folder");
		command("OpenFile",new[]{Sample("colorA.pdf","merge1",1),Sample("colorB.pdf","merge2",1)});
		Until(()=>!(bool)Prop(merge,"IsAddingFiles"));
		Require(grid.Items.Count==3 && grid.SelectedItems.Count==2,"two merge rows");
		command("_SetBookmarkTitle",new string[0]);
		var marks=grid.SelectedItems.Cast<object>().Select(row=>(BookmarkSettings)Prop(Prop(row,"Item"),"Bookmark")).ToArray();
		var old=marks.Select(m=>m.ForeColor).ToArray();
		Action pick=()=>command("_BookmarkColorButton",new string[0]);
		ChooseColor(Window,false,pick);
		Require(marks.Select(m=>m.ForeColor).SequenceEqual(old),"cancel merge color");
		ChooseColor(Window,true,pick);
		Require(marks.All(m=>m.ForeColor.ToArgb()==D.Color.FromArgb(25,75,125).ToArgb()),"multi merge color");
		Console.WriteLine("PASS merge folder and multi-row color");
		nav.SelectedIndex=8;
	}
	[DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out Bounds rect);
	static void CheckPlacement(Window tool) {
		var region=(D.RectangleF)Prop(viewer,"SelectionRegion");
		var pin=(D.Point)Prop(viewer,"PinPoint");
		float x=region.IsEmpty ? pin.X : (bool)Prop(viewer,"IsReversalLayout") ? region.Right : region.Left;
		var point=(D.Point)Call(viewer,"TransposeVirtualImageToClient",x,region.IsEmpty ? (float)pin.Y : region.Top);
		var origin=((FrameworkElement)Field(viewer,"Viewport")).PointToScreen(new Point());
		var anchor=new D.Point((int)origin.X+point.X,(int)origin.Y+point.Y);
		var area=WF.Screen.FromPoint(anchor).WorkingArea;
		Bounds r;
		Require(GetWindowRect(new System.Windows.Interop.WindowInteropHelper(tool).Handle,out r),"tool bounds");
		Require(r.Left==Math.Max(area.Left,Math.Min(area.Right-(r.Right-r.Left),anchor.X+20))
			&& r.Top==Math.Max(area.Top,Math.Min(area.Bottom,anchor.Y)-(r.Bottom-r.Top)),"insert anchor "+anchor+" -> "+r.Left+","+r.Top);
		Console.WriteLine("PASS anchor {0} -> {1},{2} area={3} DPI={4}",anchor,r.Left,r.Top,area,System.Windows.Media.VisualTreeHelper.GetDpi(tool).PixelsPerInchX);
	}
	[DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
	static void ToolKey(Window tool,WF.Keys key) {
		Pump();
		Require(tool.IsActive,"active tool "+key);
		var handle=new System.Windows.Interop.WindowInteropHelper(tool).Handle;
		PostMessage(handle,0x100,(IntPtr)key,IntPtr.Zero);
		PostMessage(handle,0x101,(IntPtr)key,IntPtr.Zero);
		Pump();
	}
	static void DragTool(Window tool,bool partialRun) {
		if(Directory.Exists("OCR"))return;
		var place=tool.GetType().BaseType.GetMethod("Place",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
		foreach(int scale in new[]{100,125,150,200}) {
			var area=new D.Rectangle(-1920,-100,1920,1080);
			var size=new D.Size(5*scale,3*scale);
			var point=(D.Point)place.Invoke(null,new object[]{area,new D.Point(-1,979),size,true});
			Require(point.X==-size.Width && point.Y==979-size.Height,"negative screen "+scale);
		}
		if(partialRun) {
			Console.WriteLine("PARTIAL: {0} simulated placement only, skipping drag",tool.GetType().Name);
			return;
		}
		bool topmost=tool.Topmost;
		var original=WF.Cursor.Position;
		try {
			tool.Topmost=true;
			tool.Activate();
			var ready=Task.Delay(400);
			Until(()=>ready.IsCompleted);
			var start=tool.PointToScreen(new Point(6,6));
			var area=WF.Screen.FromPoint(new D.Point((int)start.X,(int)start.Y)).WorkingArea;
			int dx=start.X<area.Left+area.Width/2 ? 75 : -75;
			int dy=start.Y<area.Top+area.Height/2 ? 65 : -65;
			RequireVisible(tool,new D.Point((int)start.X,(int)start.Y));
			var drag=Task.Run(delegate {
				SetCursorPos((int)start.X,(int)start.Y);
				Thread.Sleep(120);
				mouse_event(2,0,0,0,IntPtr.Zero);
				try {
					Thread.Sleep(120);
					for(int i=1;i<=10;i++) {
						SetCursorPos((int)start.X+dx*i/10,(int)start.Y+dy*i/10);
						Thread.Sleep(35);
					}
				}
				finally { mouse_event(4,0,0,0,IntPtr.Zero); }
			});
			Until(()=>drag.IsCompleted);
			drag.Wait();
			Pump();
			var end=tool.PointToScreen(new Point(6,6));
			Require(Math.Abs(end.X-start.X-dx)<4 && Math.Abs(end.Y-start.Y-dy)<4,"tool drag "+start+" -> "+end);
			Console.WriteLine("PASS {0} drag {1} -> {2}, screens={3}, simulated negative screen",tool.GetType().Name,start,end,WF.Screen.AllScreens.Length);
		}
		finally { WF.Cursor.Position=original; tool.Topmost=topmost; }
	}
	[DllImport("user32.dll")] static extern IntPtr WindowFromPoint(D.Point p);
	[DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int mode);
	[DllImport("user32.dll")] static extern void mouse_event(int flags,int x,int y,int data,IntPtr extra);
	static System.Collections.Generic.IEnumerable<Grid> Rows(DependencyObject parent) {
		for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++) {
			var c=System.Windows.Media.VisualTreeHelper.GetChild(parent,i);
			var g=c as Grid;
			if(g!=null && g.Name=="Row") yield return g;
			foreach(var row in Rows(c)) yield return row;
		}
	}
	static D.Point Screen(FrameworkElement element,double x,double y) {
		var p=element.PointToScreen(new Point(x,y));
		var result=new D.Point((int)p.X,(int)p.Y);
		RequireVisible(Window,result);
		return result;
	}
	static void RequireVisible(Window window,D.Point point) {
		var handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
		var deadline=Task.Delay(2500);
		Until(()=>GetAncestor(WindowFromPoint(point),2)==handle || deadline.IsCompleted);
		Require(GetAncestor(WindowFromPoint(point),2)==handle,"obscured "+point+" "+window.GetType().Name+" "+Class(WindowFromPoint(point)));
	}
	static void BookmarkTheme() {
		var manager=ModernWpf.ThemeManager.Current;
		var original=manager.ApplicationTheme;
		var row=Rows((FrameworkElement)tree).First(r=>Prop(r.DataContext,"Ink")==null);
		var title=(TextBlock)((Grid)row.Children[0]).Children.OfType<TextBlock>().Single(t=>t.Name=="Title");
		try {
			foreach(var mode in new[]{ModernWpf.ApplicationTheme.Light,ModernWpf.ApplicationTheme.Dark}) {
				manager.ApplicationTheme=mode;
				Pump();
				Require(title.IsVisible && title.Foreground.ToString()==(mode==ModernWpf.ApplicationTheme.Light?"#FF000000":"#FFFFFFFF"),"bookmark ink "+title.Foreground);
			}
			Require(!editor.IsDirty,"theme dirtied document");
			Console.WriteLine("PASS live bookmark title theme");
		}
		finally { manager.ApplicationTheme=original; Pump(); }
	}
	static void MouseTest() {
		Window.Topmost=true;
		Window.WindowState=WindowState.Maximized;
		Window.Activate();
		var delay=Task.Delay(450);
		Until(()=>delay.IsCompleted);
		var rows=Rows((FrameworkElement)tree).ToArray();
		var start=Screen(rows[0],40,12);
		var end=Screen(rows[2],rows[2].ActualWidth-24,12);
		var original=WF.Cursor.Position;
		try {
			var work=Task.Run(delegate {
				SetCursorPos(start.X,start.Y);
				Thread.Sleep(150);
				mouse_event(2,0,0,0,IntPtr.Zero);
				try {
					Thread.Sleep(100);
					for(int i=1;i<=24;i++) {
						SetCursorPos(start.X+(end.X-start.X)*i/24,start.Y+(end.Y-start.Y)*i/24);
						Thread.Sleep(25);
					}
				}
				finally { mouse_event(4,0,0,0,IntPtr.Zero); }
				Thread.Sleep(350);
			});
			Until(()=>work.IsCompleted);
			work.Wait();
			Pump();
			Require(editor.IsDirty && document.Bookmarks.Count==2 && document.Bookmarks[1].ChildNodes.Count==1,
				"mouse drag "+document.BookmarkRoot.OuterXml+" "+Class(WindowFromPoint(end)));
			editor.ExecuteCommand("_Undo");
			Pump();
			Require(!editor.IsDirty && document.Bookmarks.Count==3,"drag undo");
			var p=Screen(Rows((FrameworkElement)tree).First(),40,12);
			SetCursorPos(p.X,p.Y);
			Pump();
			for(int j=0;j<2;j++) {
				mouse_event(2,0,0,0,IntPtr.Zero);
				mouse_event(4,0,0,0,IntPtr.Zero);
				Pump();
			}
			Require(Field(tree,"_editing")!=null,"double click");
			Call(tree,"CancelCellEdit");
			var page=(TextBox)Field(editor,"_CurrentPageBox");
			page.Focus();
			var pos=Screen(page,12,12);
			SetCursorPos(pos.X,pos.Y);
			Pump();
			mouse_event(0x800,0,0,-120,IntPtr.Zero);
			Until(()=>page.Text=="2");
			editor.ExecuteCommand("_FirstPage");
			Pump();
			Console.WriteLine("PASS actual mouse drag into child, undo, double click and wheel");
		}
		finally { WF.Cursor.Position=original; Window.Topmost=false; }
	}
	[DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
	[DllImport("user32.dll")] static extern bool CloseClipboard();
	static void CheckClipboard() {
		var contract=editor.GetType().GetInterfaces().Single(t=>t.Name=="IEditView");
		using(var bitmap=new D.Bitmap(17,11)) {
			bitmap.SetPixel(7,5,D.Color.Orange);
			contract.GetMethod("CopyImage").Invoke(editor,new object[]{bitmap});
		}
		Pump();
		using(var image=(D.Bitmap)WF.Clipboard.GetImage())
			Require(image!=null && image.Width==17 && image.Height==11 && image.GetPixel(7,5).R==255,"independent clipboard bitmap");
		var previous=document.OuterXml;
		var snapshot=typeof(EditorPage).GetField("_copies",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
		var copies=snapshot.GetValue(null);
		using(var ready=new ManualResetEventSlim())
		using(var release=new ManualResetEventSlim()) {
			var holder=Task.Run(delegate {
				Require(OpenClipboard(IntPtr.Zero),"acquire test clipboard");
				try { ready.Set(); release.Wait(15000); }
				finally { CloseClipboard(); }
			});
			try {
				Require(ready.Wait(3000),"occupy clipboard");
				_Error=null;
				editor.ExecuteCommand("_Copy");
				Require(_Error!=null && document.OuterXml==previous && snapshot.GetValue(null)==copies,"blocked copy preserves document and snapshot");
			}
			finally { release.Set(); holder.Wait(); }
			_Error=null;
		}
		Console.WriteLine("PASS independent bitmap and occupied clipboard");
	}
	static void SearchAndCopy(bool partialRun) {
		editor.ExecuteCommand("_SearchReplace");
		var search=(Window)Field(editor,"_searchForm");
		editor.ExecuteCommand("_SearchReplace");
		Require(search.Owner==Window && search==Field(editor,"_searchForm"),"search owner and reuse");
		var query=(ComboBox)search.FindName("_Query");
		var text=(ComboBox)search.FindName("_Text");
		text.Text="Section";
		Press(search,"_Replace");
		Require(!editor.IsDirty && ((TextBlock)search.FindName("_Result")).Text.Length>0,"empty query");
		((RadioButton)search.FindName("_Regex")).IsChecked=true;
		query.Text="[";
		Press(search,"_Replace");
		Require(!editor.IsDirty && ((TextBlock)search.FindName("_Result")).Text.Contains("失败"),"bad regex");
		((RadioButton)search.FindName("_XPath")).IsChecked=true;
		query.Text="[";
		Press(search,"_Find");
		Require(!editor.IsDirty && ((TextBlock)search.FindName("_Result")).Text.Contains("失败"),"bad XPath");
		query.Text="@文本='Chapter5'";
		Press(search,"_Find");
		Require(!(bool)((Button)search.FindName("_Replace")).IsEnabled && (int)Prop(tree,"SelectionCount")==1,"XPath");
		((RadioButton)search.FindName("_Regex")).IsChecked=true;
		query.Text="^Chapter[59]$";
		Press(search,"_Next");
		Require(Prop(tree,"FirstSelected")==document.Bookmarks[2],"next");
		Press(search,"_Replace");
		Require(((BookmarkElement)document.Bookmarks[2]).Title=="Section" && ((BookmarkElement)document.Bookmarks[1]).Title=="Chapter5","selection only");
		editor.ExecuteCommand("_Undo");
		((RadioButton)search.FindName("_Normal")).IsChecked=true;
		((CheckBox)search.FindName("_Full")).IsChecked=true;
		((CheckBox)search.FindName("_Case")).IsChecked=true;
		foreach(var miss in new[]{"chapter5","Chapter"}) {
			query.Text=miss;
			Press(search,"_Find");
			Require(((TextBlock)search.FindName("_Result")).Text.Contains("没有找到"),"strict match "+miss);
		}
		query.Text="Chapter5";
		Press(search,"_Find");
		Require(Prop(tree,"FirstSelected")==document.Bookmarks[1],"strict match");
		((CheckBox)search.FindName("_Full")).IsChecked=false;
		((CheckBox)search.FindName("_Case")).IsChecked=false;
		query.Text="Chapter";
		Press(search,"_Find");
		Require((int)Prop(tree,"SelectionCount")==3,"search all");
		Call(tree,"SelectObject",document.Bookmarks[1]);
		((RadioButton)search.FindName("_All")).IsChecked=true;
		Press(search,"_Replace");
		Require(editor.IsDirty && ((BookmarkElement)document.Bookmarks[2]).Title=="Section9","replace");
		Require(query.Items.Contains("Chapter") && text.Items.Contains("Section"),"history");
		search.Close();
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty,"undo search");
		Call(tree,"SelectObject",document.Bookmarks[1]);
		editor.ExecuteCommand("_ViewerScrollToBookmark");
		Pump();
		Require((int)Prop(viewer,"CurrentPageNumber")==5 && ((TextBox)Field(editor,"_CurrentPageBox")).Text=="5","bookmark to page");
		if(!partialRun) {
			CheckClipboard();
			editor.ExecuteCommand("_Copy");
			Pump();
			Require(WF.Clipboard.GetText().Contains("Chapter5"),"system copy "+_Error);
		}
		Edit(editor,"After copy");
		var first=editor;
		editor.ExecuteCommand("_SearchReplace");
		search=(Window)Field(editor,"_searchForm");
		((ComboBox)search.FindName("_Query")).Text="Chapter";
		((ComboBox)search.FindName("_Text")).Text="stale";
		editor.ExecuteCommand("_AutoBookmark");
		var auto=(Window)Field(editor,"_autoBookmarkForm");
		var insert=(Window)Field(editor,"_insertForm");
		Require(auto.IsVisible && insert!=null,"tools before switch");
		var old=document.OuterXml;
		Open(Sample("other.pdf","other",5));
		Require(!search.IsVisible && Field(first,"_searchForm")==null,"search closed on switch");
		Require(!auto.IsVisible && Field(first,"_autoBookmarkForm")==null && Field(first,"_insertForm")==null,"tools closed on switch");
		var current=document.OuterXml;
		Press(auto,"_AutoBookmarkButton");
		Press(insert,"_OkButton");
		Press(search,"_Replace");
		Require(document.OuterXml==current && ((PdfInfoXmlDocument)Prop(Prop(Field(first,"_controller"),"Model"),"Document")).OuterXml==old,"no stale replacement");
		if(partialRun) {
			Require(!editor.IsDirty && first.IsDirty,"separate dirty state");
			first.ExecuteCommand("_Undo");
			Require(!first.IsDirty && document.OuterXml==current,"undo in inactive document");
			Console.WriteLine("PASS switch, stale tools rejected and independent undo");
			return;
		}
		editor.ExecuteCommand("_Paste");
		Require(document.Bookmarks.Count==1 && ((BookmarkElement)document.Bookmarks[0]).Title=="Chapter5","snapshot "+_Error);
		editor.ExecuteCommand("_Undo");
		WF.Clipboard.SetText("Alpha 1\n\tBeta 2");
		Pump();
		using(var ready=new ManualResetEventSlim()) {
			var holder=Task.Run(delegate {
				for(int i=0;!OpenClipboard(IntPtr.Zero);i++) {
					Require(i<30,"hold external clipboard");
					Thread.Sleep(20);
				}
				try { ready.Set(); Thread.Sleep(250); }
				finally { CloseClipboard(); }
			});
			try {
				Require(ready.Wait(3000),"external paste contention");
				editor.ExecuteCommand("_Paste");
			}
			finally { holder.Wait(); }
		}
		Require(document.Bookmarks.Count==1 && document.Bookmarks[0].ChildNodes.Count==1,"external paste "+_Error);
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty && first.IsDirty,"separate undo");
		first.ExecuteCommand("_Undo");
		Require(!first.IsDirty,"first undo");
		Console.WriteLine("PASS full search, replace, page linkage, system clipboard snapshot, external paste");
	}
	sealed class RepairDialogs : ExtractPageTests, IDialogService {
		internal int Questions;
		internal bool Done;
		bool IDialogService.ConfirmYesNo(string message) {
			Require(message.Contains("broken.pdf"),"repair path");
			Questions++;
			return true;
		}
		void IDialogService.ShowInfo(string message) { Done=message.Contains(".bak"); }
	}
	static void Repair() {
		var path=Sample("broken.pdf","broken",12);
		var bytes=File.ReadAllBytes(path);
		int pos=System.Text.Encoding.ASCII.GetString(bytes).LastIndexOf("startxref",StringComparison.Ordinal);
		Require(pos>0,"xref");
		File.WriteAllBytes(path,bytes.Take(pos).ToArray());
		File.WriteAllText(path+".repair","keep");
		File.WriteAllText(path+".bak","keep");
		var hash=Hash(path);
		var dialogs=new RepairDialogs();
		Dialogs.Current=dialogs;
		try { Open(path); }
		finally { Dialogs.Current=new SaveDocumentTests(); }
		Require(dialogs.Done && dialogs.Questions==2 && Hash(path)!=hash,"repair consent and commit");
		Require(File.ReadAllText(path+".repair")=="keep" && File.ReadAllText(path+".bak")=="keep" &&
			Hash(Directory.GetFiles(".","broken.pdf.*.bak").Single())==hash,"backup and neighbors");
		using(var reader=new PdfReader(path)) Require(!reader.IsRebuilt() && reader.NumberOfPages==12,"repaired PDF");
		Console.WriteLine("PASS repair, unique backup, original .repair and .bak preserved");
	}
	static void ResourceTest() {
		var source=Sample("resources.pdf","image",2);
		var hash=Hash(source);
		Open(source);
		Pin(1,50,50);
		editor.ExecuteCommand("_PageProperties");
		var tool=(Window)Field(editor,"_pageForm");
		((TabControl)tool.FindName("_MainTab")).SelectedIndex=3;
		var grid=(DataGrid)tool.FindName("_ImagesBox");
		Require(grid.Items.Count==1,"one resource");
		var button=new Button { DataContext=grid.Items[0] };
		var png=Path.GetFullPath("resource.png");
		Choose(null,()=>Call(tool,"Extract",button,null));
		Require(tool.IsVisible && !File.Exists(png),"cancel image");
		Choose(png,()=>Call(tool,"Extract",button,null));
		Require(tool.IsVisible && _Error==null && Hash(source)==hash,"extract resource");
		using(var image=D.Image.FromFile(png))Require(image.Width==1 && image.Height==1,"image dimensions");
		((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>editor.IsDisposed);
		Require(!tool.IsVisible && Field(editor,"_pageForm")==null,"close with properties");
		Console.WriteLine("PASS page image cancel, extract, close and release");
	}
	static void FileCommands() {
		Open(Sample("edit.pdf","Edit",12));
		var original=document.OuterXml;
		foreach(var command in new[]{"_Open","_ImportBookmark","_SaveAsInfoFile"})
			Choose(null,()=>editor.ExecuteCommand(command));
		Require(editor==Page() && !editor.IsDirty && document.OuterXml==original,"cancel file dialogs");
		Edit(editor,"TestXML");
		var xml=Path.GetFullPath("edit.xml");
		Choose(xml,()=>editor.ExecuteCommand("_SaveButton"));
		Require(editor.DocumentPath==xml && !editor.IsDirty,"save alias");
		var second=Sample("import.pdf","Import",12);
		editor.ExecuteCommand("_SelectNone");
		Choose(second,()=>editor.ExecuteCommand("_ImportBookmark"));
		Until(()=>!editor.IsBusy);
		Require(editor.IsDirty && document.Bookmarks.Count==6 && editor.DocumentPath==xml,"PDF import");
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty && document.Bookmarks.Count==3,"undo PDF import");
		var text=Path.GetFullPath("drop.txt");
		File.WriteAllText(text,"#版本=1.0\n#缩进标记=\t\nDropped 2\n",System.Text.Encoding.UTF8);
		var data=new DataObject(DataFormats.FileDrop,new[]{text,xml});
		var ctor=typeof(DragEventArgs).GetConstructors(Instance).Single();
		var drop=(DragEventArgs)ctor.Invoke(new object[]{data,DragDropKeyStates.None,DragDropEffects.Copy,editor,new Point()});
		drop.RoutedEvent=DragDrop.PreviewDropEvent;
		var tabs=(ComboBox)Window.FindName("_Documents");
		int before=tabs.Items.Count;
		editor.RaiseEvent(drop);
		Require(drop.Handled && tabs.Items.Count==before+1 && Page()==editor && _Error==null,"TXT and duplicate XML drop");
		var dropped=(EditorPage)((ComboBoxItem)tabs.Items[before]).Tag;
		Require(dropped.DocumentPath==text && ((BookmarkElement)Call(Field(dropped,"_BookmarkBox"),"GetBookmark",0)).Title=="Dropped","TXT content");
		Console.WriteLine("PASS SaveButton XML, PDF import and undo, TXT/XML drop");
	}
	static string Rotated() {
		var path=Path.GetFullPath("crop.pdf");
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(400,600));
		var writer=PdfWriter.GetInstance(doc,File.Create("base.pdf"));
		doc.Open();
		for(int i=0;i<4;i++) {
			doc.NewPage();
			writer.DirectContent.Rectangle(90,140,20,20);
			writer.DirectContent.Fill();
		}
		doc.Close();
		using(var pdf=new PdfReader("base.pdf"))
		using(var stamp=new PdfStamper(pdf,File.Create(path))) {
			for(int i=1;i<=4;i++) {
				pdf.GetPageN(i).Put(PdfName.ROTATE,new PdfNumber((i-1)*90));
				pdf.GetPageN(i).Put(PdfName.CROPBOX,new PdfRectangle(40,50,360,550));
			}
		}
		return path;
	}
	static void Coordinates() {
		Open(Rotated());
		int[] xs={60,100,260,400},ys={400,60,100,260};
		for(int i=0;i<4;i++) {
			Set(viewer,"CurrentPageNumber",i+1);
			Pump();
			var bitmap=(D.Bitmap)Call(viewer,"GetPageImage",i+1);
			var factor=bitmap.Width/(double)(i%2==0?320:500);
			Pin(i+1,(int)Math.Round(xs[i]*factor),(int)Math.Round(ys[i]*factor));
			editor.ExecuteCommand("_BookmarkHere");
			var form=(Window)Field(editor,"_insertForm");
			Require(form.IsVisible,"insert form");
			((TextBox)form.FindName("_TitleBox")).Text="Mark"+i;
			Press(form,"_OkButton");
			editor.FinishEditing();
			var item=(BookmarkElement)document.Bookmarks[i];
			using(var page=((MuPDF.Document)Prop(viewer,"Document")).LoadPage(i))
				Console.WriteLine("page {0}: bound={1} crop={2} rotation={3} dest={4},{5}",i+1,page.Bound,page.CropBox,page.Rotation,item.Left,item.Top);
		}
		var saved=Path.GetFullPath("positions.pdf");
		Save(editor,saved);
		Open(saved);
		Require(document.Bookmarks.Count==4,"reopen marks");
		foreach(BookmarkElement mark in document.Bookmarks) {
			Require(Math.Abs(mark.Left-100)<1 && Math.Abs(mark.Top-150)<1,"raw PDF XYZ "+mark.OuterXml);
			var display=Call(viewer,"ToDisplay",mark);
			Require(Math.Abs((float)Field(display,"PageX")-xs[mark.Page-1])<1 &&
				Math.Abs((float)Field(display,"PageY")-(mark.Page%2==1?500:320)+ys[mark.Page-1])<1,"inverse display coordinates");
		}
		Console.WriteLine("PASS cropped page XYZ, four rotations, save and reopen");
	}
	static string Scanned() {
		var path=Path.GetFullPath("scan.pdf");
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(600,400));
		var writer=PdfWriter.GetInstance(doc,File.Create(path));
		doc.Open();
		using(var bmp=new D.Bitmap(1200,800))
		using(var g=D.Graphics.FromImage(bmp))
		using(var font=new D.Font("Microsoft YaHei",56,D.GraphicsUnit.Pixel))
		using(var bytes=new MemoryStream()) {
			g.Clear(D.Color.White);
			g.DrawString("简体中文测试 2026",font,D.Brushes.Black,60,70);
			g.DrawString("EXAMPLE 789",font,D.Brushes.Black,60,300);
			bmp.Save(bytes,D.Imaging.ImageFormat.Png);
			var image=iTextSharp.text.Image.GetInstance(bytes.ToArray());
			image.SetAbsolutePosition(0,0);
			image.ScaleAbsolute(600,400);
			writer.DirectContent.AddImage(image);
		}
		doc.NewPage();
		doc.Add(new iTextSharp.text.Paragraph("NATIVE TEXT"));
		doc.Close();
		return path;
	}
	static void OcrBookmarks() {
		var source=Scanned();
		var hash=Hash(source);
		Open(source);
		var rapid=(MenuItem)((MenuItem)Field(editor,"OcrMenu")).Items[1];
		Require(rapid.IsEnabled,"RapidOCR required");
		rapid.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
		editor.ExecuteCommand("_InsertWithOcrOnly");
		var b=(D.Bitmap)Call(viewer,"GetPageImage",1);
		int x=b.Width/6,y=b.Height/8,second=(int)(b.Height*0.4);
		var before=Directory.GetDirectories(Path.GetTempPath(),"PDFPatcher-*");
		Pin(1,x,y);
		editor.ExecuteCommand("_BookmarkHere");
		Require(editor.IsBusy && (bool)Prop(Window,"IsTaskBusy"),"async OCR bookmark");
		Until(()=>!editor.IsBusy);
		var form=(Window)Field(editor,"_insertForm");
		Require(form!=null && form.IsVisible && _Error==null,"OCR title "+_Error);
		var box=(TextBox)form.FindName("_TitleBox");
		Require(box.Text.Contains("2026") && !box.Text.Contains("789"),"first line");
		var lines=Field(editor,"_lines");
		form.Hide();
		var origin=(D.Point)Call(viewer,"GetVirtualImageOffset",1);
		Set(viewer,"SelectionRegion",new D.RectangleF(origin.X+x,origin.Y+second,20,15));
		Pin(1,x,second);
		editor.ExecuteCommand("_BookmarkHere");
		Require(!editor.IsBusy && lines!=null && Field(editor,"_lines")==lines && form.IsVisible &&
			box.Text.Contains("789") && !box.Text.Contains("2026"),"cached second line");
		Press(form,"_OkButton");
		Require(editor.IsDirty && document.Bookmarks.Count==1 && ((BookmarkElement)document.Bookmarks[0]).Title.Contains("789"),"insert OCR title");
		editor.ExecuteCommand("_Undo");
		Require(!editor.IsDirty && document.Bookmarks.Count==0,"undo OCR bookmark");
		Set(viewer,"SelectionRegion",D.RectangleF.Empty);
		Set(viewer,"CurrentPageNumber",2);
		Pump();
		Pin(2,10,10);
		editor.ExecuteCommand("_BookmarkHere");
		Require(editor.IsBusy,"new page OCR request");
		Call(editor,"CancelOcr");
		Until(()=>!editor.IsBusy);
		Require(!form.IsVisible && Field(editor,"_lines")==null && !editor.IsDirty && document.Bookmarks.Count==0 && _Error==null,"cancelled result");
		Require(Hash(source)==hash && !Directory.GetDirectories(Path.GetTempPath(),"PDFPatcher-*").Except(before).Any(),"source and cleanup");
		Console.WriteLine("PASS RapidOCR bookmark, undo, cached selection, cancellation, original and cleanup");
	}
	static void Recognize(bool partialRun=false) {
		Open(Scanned());
		var menu=(MenuItem)Field(editor,"OcrMenu");
		var rapid=(MenuItem)menu.Items[1];
		Require(!(bool)Prop(viewer,"CanOcr") && !((MenuItem)menu.Items[3]).IsEnabled,"no MODI");
		if(partialRun || !Directory.Exists("OCR")) {
			Require(!rapid.IsEnabled,"absent component disabled");
			Console.WriteLine("PASS missing engines disabled");
			return;
		}
		Require(rapid.IsEnabled,"component");
		rapid.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
		var size=((D.Bitmap)Call(viewer,"GetPageImage",1)).Size;
		var before=Directory.GetDirectories(Path.GetTempPath(),"PDFPatcher-*");
		int x=size.Width/6,y=size.Height/8;
		Pin(1,x,y);
		WF.Clipboard.SetText("before");
		editor.ExecuteCommand("_OcrPage");
		Require(editor.IsBusy && (bool)Prop(Window,"IsTaskBusy"),"async recognition");
		editor.ExecuteCommand("_OcrPage");
		Pump();
		Require(editor.IsBusy,"UI active during inference");
		Until(()=>!editor.IsBusy);
		var text=WF.Clipboard.GetText();
		Require(text.Contains("2026") && text.Contains("789") && _Error==null,"whole page");
		Require(!Directory.GetDirectories(Path.GetTempPath(),"PDFPatcher-*").Except(before).Any(),"session workspace released");
		var lines=Field(editor,"_lines");
		editor.ExecuteCommand("_CopyLine");
		Require(!editor.IsBusy && Field(editor,"_lines")==lines && WF.Clipboard.GetText().Contains("2026") && !WF.Clipboard.GetText().Contains("789"),"line cache");
		var origin=(D.Point)Call(viewer,"GetVirtualImageOffset",1);
		Set(viewer,"SelectionRegion",new D.RectangleF(origin.X+x,origin.Y+size.Height*0.4f,20,15));
		editor.ExecuteCommand("_CopySelection");
		Pump();
		var selectionText=WF.Clipboard.GetText();
		Require(selectionText.Contains("789") && !selectionText.Contains("2026"),"selection intersection "+_Error);
		Set(viewer,"SelectionRegion",D.RectangleF.Empty);
		editor.ExecuteCommand("_InsertWithOcrOnly");
		editor.ExecuteCommand("_BookmarkHere");
		var form=(Window)Field(editor,"_insertForm");
		Require(form.IsVisible && ((TextBox)form.FindName("_TitleBox")).Text.Contains("2026"),"OCR title");
		form.Hide();
		editor.ExecuteCommand("_InsertWithOcrOnly");
		Set(viewer,"CurrentPageNumber",2);
		Pump();
		origin=(D.Point)Call(viewer,"GetVirtualImageOffset",2);
		Set(viewer,"SelectionRegion",new D.RectangleF(origin.X,origin.Y,size.Width,size.Height/2));
		editor.ExecuteCommand("_CopySelection");
		Pump();
		Require(!editor.IsBusy && WF.Clipboard.GetText().Contains("NATIVE"),"native priority "+_Error);
		Pin(2,10,10);
		Window.Activate();
		((Button)Window.FindName("_OpenFileButton")).Focus();
		Until(()=>Window.IsActive);
		editor.ExecuteCommand("_OcrPage");
		Require(editor.IsBusy,"Esc OCR request");
		ToolKey(Window,WF.Keys.Escape);
		Until(()=>!editor.IsBusy);
		Require(WF.Clipboard.GetText().Contains("NATIVE") && _Error==null,"Esc OCR result");
		Console.WriteLine("PASS Esc during RapidOCR");
		editor.ExecuteCommand("_OcrPage");
		Require(editor.IsBusy,"new request");
		Set(viewer,"LiteralZoom","120%");
		Until(()=>!editor.IsBusy);
		Require(WF.Clipboard.GetText().Contains("NATIVE") && _Error==null,"stale zoom");
		Pin(2,20,20);
		editor.ExecuteCommand("_OcrPage");
		Require(editor.IsBusy,"switch request");
		var tabs=(ComboBox)Window.FindName("_Documents");
		int index=tabs.SelectedIndex;
		tabs.SelectedIndex=0;
		Until(()=>!editor.IsBusy);
		Require(Page()!=editor && WF.Clipboard.GetText().Contains("NATIVE"),"stale document");
		tabs.SelectedIndex=index;
		Pump();
		Pin(2,20,20);
		editor.ExecuteCommand("_OcrPage");
		Require(editor.IsBusy,"close request");
		wait=false;
		((Button)Window.FindName("_CloseDocument")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(()=>editor.IsDisposed);
		Require(!editor.IsBusy && _Error==null && WF.Clipboard.GetText().Contains("NATIVE"),"cancel close");
		Console.WriteLine("PASS real RapidOCR page, line, intersection, bookmark, native priority, cache, zoom, switch, close");
	}
	static void MetadataSave() {
		var source=Sample("metadata.pdf","original",3);
		var hash=Hash(source);
		Open(source);
		Input(()=>editor.ExecuteCommand("_Properties"),delegate(Window w) {
			var fields=(System.Collections.Generic.Dictionary<string,TextBox>)Field(w,"_boxes");
			Require(fields["作者"].Text=="original","source author");
			fields["作者"].Text="changed";
			Press(w,"_OkButton");
		},"DocumentInfoDialog");
		var importer=(PDFPatcher.ImporterOptions)typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext").GetProperty("Importer").GetValue(null,null);
		importer.ImportDocProperties=false;
		Save(editor,source,true,true,inPlace:true);
		Require(Hash(source)==hash && Prompt==null && _Error.Contains("文档属性"),"metadata conflict");
		importer.ImportDocProperties=true;
		Save(editor,source,true,inPlace:true);
		using(var pdf=new PdfReader(source))Require(pdf.Info["Author"]=="changed","metadata save");
		editor.ExecuteCommand("_Undo");
		Require(editor.IsDirty && document.InfoNode.Author=="original","metadata restore");
		Save(editor,source,true,inPlace:true);
		using(var pdf=new PdfReader(source))Require(pdf.Info["Author"]=="original","metadata undo save");
		Console.WriteLine("PASS metadata conflict, in-place, undo and save again");
	}
	static void WithClipboard() {
		var original=WF.Clipboard.GetDataObject();
		var backup=new WF.DataObject();
		if(original!=null) foreach(var format in original.GetFormats(false)) {
			Require(new[]{"UnicodeText","Text","Locale","OEMText","Chromium internal source URL"}.Contains(format),"use isolated test clipboard");
			var value=original.GetData(format,false);
			if(value!=null) backup.SetData(format,false,value);
		}
		try {
			SearchAndCopy(false);
			Recognize();
		}
		finally {
			Pump();
			if(original==null) WF.Clipboard.Clear();
			else WF.Clipboard.SetDataObject(backup,true,50,100);
		}
	}
	protected static void Integration(Window window,bool partialRun,bool ocrBookmarks) {
		Window=window;
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
		Dialogs.Current=new SaveDocumentTests();
		if(ocrBookmarks) {
			Console.WriteLine("PARTIAL: OCR bookmarks only, no clipboard or mouse input");
			OcrBookmarks();
			Window.Close();
			return;
		}
		Repair();
		Open(Sample("book.pdf","book",12));
		BookmarkTheme();
		// 交互桌面拖放与带离线组件的异步识别分轮执行。
		if(partialRun) Console.WriteLine("PARTIAL: skipping desktop mouse input");
		else if(!Directory.Exists("OCR")) MouseTest();
		CommandsTest(partialRun);
		if(partialRun) {
			Console.WriteLine("PARTIAL: skipping clipboard and OCR selection");
			SearchAndCopy(true);
			Recognize(true);
		}
		else WithClipboard();
		ResourceTest();
		FileCommands();
		Coordinates();
		MetadataSave();
		MergeDialogs();
		Window.Close();
	}
}
