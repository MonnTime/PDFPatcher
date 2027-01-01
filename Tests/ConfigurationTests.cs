using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using ModernWpf;
using FontIcon=ModernWpf.Controls.FontIcon;
using System.Web.Script.Serialization;
using PDFPatcher.Common;
using Map = System.Collections.Generic.Dictionary<string, object>;

class ConfigurationTests : SaveDocumentTests {
	[STAThread]
	static int Main(string[] args) {
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		if (args.Length != 0) return RunConfig(args[0]);
		try { CheckConfig(); return 0; }
		catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}

partial class SaveDocumentTests {
	const string Config = "AppConfig.json";
	[System.Runtime.InteropServices.DllImport("user32.dll")]
	static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
	static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
	static Map Settings() { return Json.Deserialize<Map>(File.ReadAllText(Config)); }
	static void StartConfig(string mode) {
		using (var p = Process.Start(new ProcessStartInfo("ConfigurationTests.exe", mode) { UseShellExecute = false })) {
			if (!p.WaitForExit(35000)) { p.Kill(); throw new Exception("Timeout " + mode); }
			Require(p.ExitCode == 0, mode);
		}
	}
	static void Paths(string extract, string render) {
		var json = Settings();
		foreach (var key in new[] {"导出图像设置","转为图片设置"}) {
			var item = (Map)json[key];
			string path = (string)item["导出路径"];
			Require(path == Path.GetFullPath(key == "导出图像设置" ? extract : render), key + ": " + path);
			Require(!item.ContainsKey("PageRange") && !item.ContainsKey("ExtractPageRange"), "Range persisted");
		}
	}
	protected static void CheckConfig() {
		Sample("B.pdf","B",2);
		File.Copy("B.pdf","C.pdf");
		string hash = Hash("B.pdf");
		StartConfig("single");
		Paths("singleE","singleR");
		StartConfig("multi");
		Paths("multiE","multiR");
		StartConfig("cancel");
		Paths("cancelE","multiR");
		StartConfig("failure");
		Paths("blocked","multiR");
		StartConfig("restart");
		Paths("blocked","multiR");
		Require(Hash("B.pdf")==hash && Hash("C.pdf")==hash,"Source changed");
		var settings = Settings();
		Require(!settings.ContainsKey("界面主题"),"legacy system default");
		File.Copy(Config,"legacy.json");
		StartConfig("theme");
		Require((string)Settings()["界面主题"]=="深色","save dark");
		StartConfig("dark");
		Require((string)Settings()["界面主题"]=="浅色","save light");
		StartConfig("light");
		Require(!Settings().ContainsKey("界面主题"),"save system");
		StartConfig("system");
		Paths("blocked","multiR");
		Console.WriteLine("PASS theme preview, cancel, import, restart and reader isolation");
		var toolbar=(Map)settings["工具栏设置"];
		var buttons=((System.Collections.IEnumerable)toolbar["Buttons"]).Cast<Map>().ToArray();
		Require(buttons.Length==12,"default toolbar");
		foreach(var list in new[]{new Map[0],new[]{buttons[0],new Map{{"ID","missing"}}},buttons}) {
			toolbar["Buttons"]=list;
			File.WriteAllText(Config,Json.Serialize(settings));
			StartConfig(list.Length==0?"empty":list.Length==2?"invalid":"all");
		}
		((Map)buttons[0])["ID"]="BookmarkEditor";
		toolbar["Buttons"]=buttons.Take(2).ToArray();
		File.WriteAllText(Config,Json.Serialize(settings));
		StartConfig("toolbar");
		StartConfig("toolbarRestart");
		settings=Settings();
		toolbar=(Map)settings["工具栏设置"];
		buttons=((System.Collections.IEnumerable)toolbar["Buttons"]).Cast<Map>().ToArray();
		Require(buttons.Length==12 && (string)((Map)buttons[0])["ID"]=="Patcher" && (string)((Map)buttons[1])["ID"]=="Editor"
			&& (string)((Map)buttons[0])["按钮名称"]=="自定文字" && !(bool)((Map)buttons[1])["显示按钮"],"toolbar JSON");
		var recent = Json.Serialize(settings["最近使用的文档"]);
		Require(recent.Contains("B.pdf"),"Missing history");
		settings["检查更新间隔"] = 37;
		var ocr=(Map)settings["文本识别设置"];
		ocr["识别语言"]=1033;
		ocr["识别前保留图像颜色"]=true;
		ocr["导出原始识别结果"]=true;
		var oldKeys=ocr.Count;
		settings["窗口设置"] = Json.Deserialize<Map>("{\"左\":64,\"上\":48,\"宽\":1100,\"高\":720,\"状态\":0}");
		File.WriteAllText(Config,Json.Serialize(settings));
		foreach (var mode in new[]{"normal","normal","maximize","max","max"}) {
			StartConfig(mode);
			Paths("blocked","multiR");
			Require((int)Settings()["检查更新间隔"]==37 && Json.Serialize(Settings()["最近使用的文档"])==recent,mode);
			var saved=(Map)Settings()["文本识别设置"];
			Require(saved.Count==oldKeys && (int)saved["识别语言"]==1033 && (bool)saved["识别前保留图像颜色"]
				&& (bool)saved["导出原始识别结果"] && !saved.ContainsKey("PageRanges"),"OCR options");
		}
		foreach(int state in new[]{0,1,2}) {
			var bounds=(Map)settings["窗口设置"];
			bounds["状态"]=state;
			File.WriteAllText(Config,Json.Serialize(settings));
			StartConfig("geometry"+state);
			CheckBounds(Settings(),state==2);
			StartConfig(state==2?"restartMax":"restartNormal");
		}
		foreach(int left in new[]{3000,-50000,2147483647}) {
			var bounds=(Map)settings["窗口设置"];
			bounds["左"]=left;
			bounds["状态"]=0;
			File.WriteAllText(Config,Json.Serialize(settings));
			StartConfig("visible");
			StartConfig("visible");
		}
		var before = Hash(Config);
		File.SetAttributes(Config, FileAttributes.ReadOnly);
		try { StartConfig("readonly"); Require(Hash(Config)==before,"Read only"); }
		finally { File.SetAttributes(Config, FileAttributes.Normal); }
		using(File.Open(Config, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) StartConfig("locked");
		Require(Hash(Config)==before,"Locked");
		File.WriteAllText(Config,"{\"保存程序设置\":false,\"检查更新间隔\":77,\"界面主题\":\"深色\"}");
		before = Hash(Config);
		StartConfig("disabled");
		Require(Hash(Config)==before,"Disabled");
		foreach (var broken in new[]{"{\"保存程序设置\":true,", "null", "", "{}", "{\"保存程序设置\":true}garbage"}) {
			File.WriteAllText(Config,broken);
			before = Hash(Config);
			StartConfig("broken");
			var backups = Directory.GetFiles(".",Config+".*.bak");
			Require(backups.Length==1 && Hash(backups[0])==before,"Backup");
			File.Delete(backups[0]);
			Require((bool)Settings()["保存程序设置"], "Recovery");
		}
		Console.WriteLine("PASS configuration");
	}
	static void CheckBounds(Map data,bool max) {
		var b=(Map)data["窗口设置"];
		Require((string)b["状态"]==(max?"Maximized":"Normal") && (int)b["左"]==64 && (int)b["上"]==48
			&& (int)b["宽"]==1100 && (int)b["高"]==720,Json.Serialize(b));
	}
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out FullBounds r);
	struct FullBounds { public int Left,Top,Right,Bottom; }
	static FullBounds Bounds() {
		FullBounds result;
		Require(GetWindowRect(new System.Windows.Interop.WindowInteropHelper(Window).Handle,out result),"bounds");
		return result;
	}
	static void FullScreenChecks() {
		var initial=Window.WindowState;
		var before=Bounds();
		var topmost=Window.Topmost;
		var exit=(Button)Window.FindName("_ExitFullScreen");
		var nav=(ListBox)Window.FindName("_Navigation");
		var toolbar=(ScrollViewer)Window.FindName("_ToolbarHost");
		var visible=toolbar.IsVisible;
		var status=(FrameworkElement)Window.FindName("_StatusBar");
		var log=(FrameworkElement)Window.FindName("_LogPanel");
		if(!log.IsVisible) ConfigClick(Window,"_LogToggleButton");
		var keyTarget=(Button)Window.FindName("_CloseDocument");
		Window.Activate();
		Require(keyTarget.Focus(),"initial focus");
		Action<Key> key=k=>{
			var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(Window),0,k){RoutedEvent=Keyboard.KeyDownEvent};
			((UIElement)Keyboard.FocusedElement).RaiseEvent(e);
			Require(e.Handled,"key "+k);
			Until(()=>true);
		};
		foreach(int pass in new[]{0,1,2}) {
			key(Key.F11);
			var r=Bounds();
			var screen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(Window).Handle).Bounds;
			Console.WriteLine("Fullscreen {0} {1},{2},{3},{4} screen={5}",initial,r.Left,r.Top,r.Right,r.Bottom,screen);
			Require(r.Left==screen.Left && r.Top==screen.Top && r.Right==screen.Right && r.Bottom==screen.Bottom,"screen boundary");
			Require(exit.IsVisible && !status.IsVisible && !nav.IsVisible && !toolbar.IsVisible && !log.IsVisible && Window.Topmost && keyTarget.IsKeyboardFocused,"fullscreen UI");
			if(pass<2) key(pass==0?Key.Escape:Key.F11);
			else { exit.Focus(); ConfigClick(Window,"_ExitFullScreen"); Until(()=>true); }
			Require(!exit.IsVisible && status.IsVisible && nav.IsVisible && log.IsVisible && toolbar.IsVisible==visible && Window.Topmost==topmost
				&& Window.WindowState==initial && before.Equals(Bounds()) && keyTarget.IsKeyboardFocused,"restore "+initial+" "+pass);
		}
		Console.WriteLine("PASS fullscreen geometry, focus and three exits "+initial);
	}
	static void ExportRetry() {
		Require(Window.Title=="PDF 补丁丁 ["+ProductVersion+"]","product title");
		CheckProduct(new PDFPatcher.Model.PdfInfoXmlDocument());
		var old=new System.Xml.XmlDocument();
		old.LoadXml("<PDF信息 程序版本='0.2.1'/>");
		var verify=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.Processor.Worker").GetMethod("VerifyInfoDocument",
			System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
		foreach(var answer in new[]{false,true}) {
			Reply=answer;
			Prompt=null;
			Require((bool)verify.Invoke(null,new object[]{old})==answer && Prompt.Contains(ProductVersion)
				&& Prompt.Contains("0.2.1"),"old format confirmation");
		}
		var file=Path.GetFullPath("retry.json");
		File.WriteAllText(file,"original");
		Action export=()=>SettingsCommand("_SaveOptions");
		var before=Hash(Config);
		Choose(null,export);
		Reply=false;
		Prompt=_Error=null;
		Choose(file,export);
		Require(Prompt!=null && _Error==null && File.ReadAllText(file)=="original","reject overwrite");
		FileStream locked=null;
		try {
			Confirm=delegate {
				locked=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None);
				return true;
			};
			Choose(file,export);
			Require(locked!=null && _Error!=null,"locked overwrite");
		}
		finally { if(locked!=null) locked.Dispose(); Confirm=null; }
		Require(File.ReadAllText(file)=="original" && Hash(Config)==before,"preserve failed output");
		Reply=true;
		Prompt=_Error=null;
		Choose(file,export);
		Require(_Error==null && Prompt!=null && Hash(Config)==before,"retry overwrite");
		CheckBounds(Json.Deserialize<Map>(File.ReadAllText(file)),false);
		Window.Left=124;
		Choose(file,()=>SettingsCommand("_RestoreOptions"));
		Require(_Error==null && Window.Left==124,"import moved window");
		Window.Left=64;
		Window.WindowState=WindowState.Minimized;
		var snapshot=(PDFPatcher.WindowStatus)Window.GetType().GetMethod("CaptureWindow",Instance).Invoke(Window,null);
		Require(snapshot.State.ToString()=="Normal" && snapshot.Left==64 && snapshot.Top==48
			&& snapshot.Width==1100 && snapshot.Height==720,"minimized snapshot");
		Window.WindowState=WindowState.Normal;
	}
	static void SettingsCommand(string command) {
		Window.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Window,new object[]{command});
	}
	static void ConfigClick(Window w,string name) {
		((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
	}
	static void ConfigDialog(Action show,Action<Window> edit) {
		bool seen=false;
		Exception error=null;
		Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Window.OwnedWindows.Cast<Window>().Single();
			seen=true;
			try { edit(w); }
			catch(Exception ex){error=ex;}
			finally { if(w.IsVisible)w.Close(); }
		}));
		show();
		if(error!=null)throw error;
		Require(seen,"settings dialog");
	}
	static double Luminance(Brush brush,Color background) {
		var c=((SolidColorBrush)brush).Color;
		Func<byte,byte,double> channel=delegate(byte v,byte b) {
			double s=(v*c.A+b*(255-c.A))/65025.0;
			return s<=0.04045?s/12.92:Math.Pow((s+0.055)/1.055,2.4);
		};
		return .2126*channel(c.R,background.R)+.7152*channel(c.G,background.G)+.0722*channel(c.B,background.B);
	}
	static double Contrast(Brush ink,Brush paper,string name) {
		var b=Luminance(paper,Colors.White);
		var f=Luminance(ink,((SolidColorBrush)paper).Color);
		var ratio=(Math.Max(f,b)+.05)/(Math.Min(f,b)+.05);
		Require(ratio>=4.5,name+" "+ink+" on "+paper+" "+ratio);
		return ratio;
	}
	static void ThemeTest(string mode) {
		var manager=ThemeManager.Current;
		ApplicationTheme? initial=mode=="dark"?ApplicationTheme.Dark:mode=="light"?ApplicationTheme.Light:(ApplicationTheme?)null;
		Require(manager.ApplicationTheme==initial && (!initial.HasValue || manager.ActualApplicationTheme==initial),"startup "+mode);
		Action show=()=>SettingsCommand("_AppOptions");
		if(mode=="disabled" || mode=="system") return;
		var system=manager.ActualApplicationTheme;
		if(mode=="dark" || mode=="light") {
			ConfigDialog(show,delegate(Window w) {
				var box=(ComboBox)w.FindName("_ThemeBox");
				Require(box.SelectedIndex==(mode=="dark"?2:1),"restore selection");
				if(mode=="dark") box.SelectedIndex=1;
				else ConfigClick(w,"_Reset");
				ConfigClick(w,"_OkButton");
			});
			Require(manager.ApplicationTheme==(mode=="dark"?ApplicationTheme.Light:(ApplicationTheme?)null),"apply "+mode);
			return;
		}
		var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
		var reader=page.FindName("_ViewerBox");
		var tint=System.Drawing.Color.FromArgb(204,255,204);
		reader.GetType().GetProperty("InvertColor").SetValue(reader,true,null);
		reader.GetType().GetProperty("TintColor").SetValue(reader,tint,null);
		var tree=(TreeView)((FrameworkElement)page.FindName("_BookmarkBox")).FindName("Tree");
		ConfigClick(Window,"_LogToggleButton");
		var log=(FrameworkElement)Window.FindName("_Log");
		var list=(ListBox)log.FindName("_List");
		var append=log.GetType().GetMethod("Append",Instance);
		foreach(var name in new[]{"Message","Error","Alert","InputFile","OutputFile"})
			append.Invoke(log,new object[]{Enum.Parse(append.GetParameters()[0].ParameterType,name),name});
		ConfigDialog(show,delegate(Window w) {
			var box=(ComboBox)w.FindName("_ThemeBox");
			foreach(int index in new[]{2,1,2}) {
				box.SelectedIndex=index;
				w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
				Require(manager.ActualApplicationTheme==(index==2?ApplicationTheme.Dark:ApplicationTheme.Light),"preview");
				Require((Luminance(Window.Background,Colors.White)<.5)==(index==2) && (Luminance(w.Background,Colors.White)<.5)==(index==2),"window backgrounds "+index+" "+Window.Background+" "+w.Background);
				var min=new[]{Contrast(w.Foreground,w.Background,"dialog"),Contrast(Window.Foreground,Window.Background,"shell"),
					Contrast(tree.Foreground,Window.Background,"tree"),Contrast(((ListBox)Window.FindName("_Navigation")).Foreground,Window.Background,"navigation"),
					list.Items.Cast<TextBlock>().Min(line=>Contrast(line.Foreground,Window.Background,line.Text))}.Min();
				Console.WriteLine("PASS "+manager.ActualApplicationTheme+" "+w.Background+" minimum contrast "+min.ToString("F2"));
			}
		});
		Require(manager.ApplicationTheme==null && manager.ActualApplicationTheme==system && (bool)Prop(reader,"InvertColor") && tint.Equals(Prop(reader,"TintColor")),"cancel or reader");
		Action dark=()=>ConfigDialog(show,delegate(Window w) {
			((ComboBox)w.FindName("_ThemeBox")).SelectedIndex=2;
			ConfigClick(w,"_OkButton");
		});
		dark();
		Require(manager.ApplicationTheme==ApplicationTheme.Dark,"confirm dark");
		var export=Path.GetFullPath("dark.json");
		Choose(export,()=>SettingsCommand("_SaveOptions"));
		Require((string)Json.Deserialize<Map>(File.ReadAllText(export))["界面主题"]=="深色","export dark");
		Choose(Path.GetFullPath("legacy.json"),()=>SettingsCommand("_RestoreOptions"));
		Require(manager.ApplicationTheme==null,"old import");
		Choose(export,()=>SettingsCommand("_RestoreOptions"));
		Require(manager.ApplicationTheme==ApplicationTheme.Dark,"import dark");
	}
	static void Toolbar(bool restart) {
		var bar=(StackPanel)Window.FindName("_GeneralToolbar");
		var host=(ScrollViewer)Window.FindName("_ToolbarHost");
		if(restart) {
			Require(!host.IsVisible && bar.Children.Count==1,"hidden restart");
			SettingsCommand("_ShowGeneralToolbar");
			var b=(Button)bar.Children[0];
			Require(host.IsVisible && b.Tag.ToString()=="Patcher" && System.Windows.Automation.AutomationProperties.GetName(b)=="自定文字"
				&& ((StackPanel)b.Content).Children.Count==1,"toolbar display");
			ConfigClick(Window,"_Settings");
			var menu=((Button)Window.FindName("_Settings")).ContextMenu;
			Require(menu.IsOpen,"settings menu");
			Until(()=>menu.IsVisible);
			menu.IsOpen=false;
			Until(()=>!menu.IsVisible && !menu.IsKeyboardFocusWithin);
			b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			Require(Page().GetType().Name=="PatcherPage","toolbar command");
			Console.WriteLine("PASS toolbar restart, visibility, text and command");
			return;
		}
		Require(bar.Children.Count==2 && ((Button)bar.Children[0]).Tag.ToString()=="Editor","legacy ID");
		Action customize=()=>SettingsCommand("_CustomizeToolbar");
		ConfigDialog(customize,w=>ConfigClick(w,"_Reset"));
		Require(bar.Children.Count==2,"toolbar cancel");
		ConfigDialog(customize,delegate(Window w) {
			var grid=(DataGrid)w.FindName("_Items");
			Require(grid.Items.Count==12,"missing buttons");
			grid.SelectedIndex=1;
			ConfigClick(w,"_Up");
			var option=(PDFPatcher.ToolbarOptions.ButtonOption)Prop(grid.Items[0],"Option");
			Require(option.ID=="Patcher","move");
			option.DisplayName="自定文字";
			option.ShowText=false;
			((PDFPatcher.ToolbarOptions.ButtonOption)Prop(grid.Items[1],"Option")).Visible=false;
			((CheckBox)w.FindName("_Show")).IsChecked=false;
			ConfigClick(w,"_OkButton");
		});
		Require(!host.IsVisible && bar.Children.Count==1,"toolbar applied");
		var path=Path.GetFullPath("export.json");
		Choose(path,()=>SettingsCommand("_SaveOptions"));
		Require(File.Exists(path) && !Json.Deserialize<Map>(File.ReadAllText(path)).ContainsKey("最近使用的文档"),"export "+_Error);
		SettingsCommand("_ShowGeneralToolbar");
		Choose(path,()=>SettingsCommand("_RestoreOptions"));
		Require(!host.IsVisible && _Error==null,"import "+_Error);
		Action app=()=>SettingsCommand("_AppOptions");
		ConfigDialog(app,delegate(Window w) {
			((RadioButton)w.FindName("_LoadPartialFileBox")).IsChecked=true;
			((ComboBox)w.FindName("_FontNameEncodingBox")).SelectedIndex=1;
			ConfigClick(w,"_OkButton");
		});
		ConfigDialog(app,w=>ConfigClick(w,"_Reset"));
		ConfigDialog(app,delegate(Window w) {
			Require(((RadioButton)w.FindName("_LoadPartialFileBox")).IsChecked==true
				&& ((ComboBox)w.FindName("_FontNameEncodingBox")).SelectedIndex==1,"app options cancel");
			ConfigClick(w,"_Reset");
			ConfigClick(w,"_OkButton");
		});
		var type=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.Views.Dialogs.UpdateDialog");
		foreach(var index in new[]{0,1,2,3,-1}) {
			var w=(Window)Activator.CreateInstance(type,true);
			w.Owner=Window;
			var result=type.GetMethod("SetResult",Instance);
			result.Invoke(w,new object[]{"离线","file:///unused"});
			Require(!((Button)w.FindName("_DownloadButton")).IsEnabled,"local URL");
			result.Invoke(w,new object[]{"发现新版本","https://example.invalid/"});
			Require(((Button)w.FindName("_DownloadButton")).IsEnabled,"web URL");
			ConfigDialog(()=>w.ShowDialog(),delegate(Window dialog) {
				((ComboBox)dialog.FindName("_Interval")).SelectedIndex=Math.Max(0,index);
				if(index>=0)ConfigClick(dialog,"_OkButton");
			});
			var context=typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.AppContext");
			Require((int)context.GetProperty("CheckUpdateInterval").GetValue(null,null)==(index<0?int.MaxValue:new[]{7,14,30,int.MaxValue}[index]),"interval");
		}
		Console.WriteLine("PASS legacy toolbar, JSON export/import, app reset/cancel and offline update dialog");
	}
	static void AllButtons(string mode) {
		var bar=(StackPanel)Window.FindName("_GeneralToolbar");
		if(mode!="all") {
			Require(mode=="empty"?bar.Children.Count>0:bar.Children.Count==1 && ((Button)bar.Children[0]).Tag.ToString()=="Editor",mode);
			return;
		}
		ConfigDialog(()=>SettingsCommand("_CustomizeToolbar"),delegate(Window w) {
			var grid=(DataGrid)w.FindName("_Items");
			DragToolbarRow(w,grid);
			foreach(var row in grid.Items)((PDFPatcher.ToolbarOptions.ButtonOption)Prop(row,"Option")).Visible=true;
			ConfigClick(w,"_OkButton");
		});
		var navigation=(ListBox)Window.FindName("_Navigation");
		Require(bar.Children.Count==12,"all buttons");
		navigation.SelectedIndex=0;
		CheckIcons(navigation,bar);
		foreach(Button button in bar.Children) {
			Action click=()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			if(button.Tag.ToString()=="Options") ConfigDialog(click,w=>Require(w.GetType().Name=="AppOptionsDialog","options dispatch"));
			else {
				click();
				Require(Prop(navigation.SelectedItem,"Function").Equals(button.Tag) && Page()!=null,"dispatch "+button.Tag);
			}
		}
		Console.WriteLine("PASS all 12 toolbar buttons");
	}
	static System.Collections.Generic.IEnumerable<FontIcon> Icons(DependencyObject parent) {
		for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
			var child=VisualTreeHelper.GetChild(parent,i);
			var icon=child as FontIcon;
			if(icon!=null) yield return icon;
			else foreach(var nested in Icons(child)) yield return nested;
		}
	}
	static void CheckIcons(ListBox navigation,StackPanel bar) {
		var manager=ThemeManager.Current;
		var original=manager.ApplicationTheme;
		var folder=Environment.GetEnvironmentVariable("PDFPATCHER_ICON_PROOFS");
		try {
			foreach(var theme in new[]{ApplicationTheme.Light,ApplicationTheme.Dark}) {
				manager.ApplicationTheme=theme;
				Window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
				var nav=Icons(navigation).ToArray();
				var tools=Icons(bar).ToArray();
				var page=Icons((FrameworkElement)Page()).ToArray();
				Require(nav.Length==13 && tools.Length==12 && page.Length==2,"icon count "+nav.Length+"/"+tools.Length+"/"+page.Length);
				var icons=nav.Concat(tools).Concat(page).ToArray();
				Require(icons.Select(i=>i.Glyph).Distinct().Count()==16,"distinct symbols");
				var proof=new DrawingVisual();
				using(var dc=proof.RenderOpen()) {
					dc.DrawRectangle(Window.Background,null,new Rect(0,0,768,192));
					for(int n=0;n<icons.Length;n++) {
						var icon=icons[n];
						GlyphTypeface face;
						ushort glyph;
						Require(new Typeface(icon.FontFamily,icon.FontStyle,icon.FontWeight,FontStretches.Normal).TryGetGlyphTypeface(out face),"icon font");
						Require(icon.IsVisible && icon.Glyph.Length==1 && face.CharacterToGlyphMap.TryGetValue(icon.Glyph[0],out glyph) && glyph!=0,"missing "+icon.FontFamily+" "+icon.Glyph);
						if(n==0) Console.WriteLine("Icon font "+face.FontUri);
						Require(icon.ActualWidth<=icon.ActualHeight*1.5,"stretched icon "+icon.Glyph);
						Contrast(icon.Foreground,Window.Background,"icon "+icon.Glyph);
						var bitmap=new RenderTargetBitmap((int)Math.Ceiling(icon.ActualWidth*2),(int)Math.Ceiling(icon.ActualHeight*2),192,192,PixelFormats.Pbgra32);
						// 将控件在父容器中的绘制区域平移到取样原点。
						var bounds=VisualTreeHelper.GetDescendantBounds(icon);
						var visual=new DrawingVisual();
						using(var draw=visual.RenderOpen()) draw.DrawRectangle(new VisualBrush(icon),null,bounds);
						bitmap.Render(visual);
						var pixels=new uint[bitmap.PixelWidth*bitmap.PixelHeight];
						bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
						Require(pixels.Count(p=>p>=0x80000000)>8,"empty icon "+n+" "+((int)icon.Glyph[0]).ToString("X")+" "+bounds+" "+icon.RenderSize+" "+pixels.Max().ToString("X"));
						dc.DrawImage(bitmap,new Rect(n%12*64+8,n/12*64+8,48,48));
					}
				}
				if(!String.IsNullOrEmpty(folder)) {
					var sheet=new RenderTargetBitmap(768,192,96,96,PixelFormats.Pbgra32);
					sheet.Render(proof);
					var png=new PngBitmapEncoder();
					png.Frames.Add(BitmapFrame.Create(sheet));
					using(var file=File.Open(Path.Combine(folder,theme+".png"),FileMode.CreateNew)) png.Save(file);
				}
				Console.WriteLine("PASS icons "+theme+" "+nav[0].FontFamily+" 13+12+2");
			}
		}
		finally { manager.ApplicationTheme=original; }
	}
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr handle,int mode);
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern void mouse_event(int flags,int x,int y,int data,IntPtr extra);
	static void DragToolbarRow(Window w,DataGrid grid) {
		w.Topmost=true;
		w.Activate();
		grid.UpdateLayout();
		var first=grid.Items[0];
		var start=grid.Columns[0].GetCellContent(first).PointToScreen(new Point(10,8));
		var end=grid.Columns[0].GetCellContent(grid.Items[2]).PointToScreen(new Point(10,4));
		var handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;
		var cursor=System.Windows.Forms.Cursor.Position;
		try {
			var task=System.Threading.Tasks.Task.Run(delegate {
				var point=new System.Drawing.Point((int)start.X,(int)start.Y);
				System.Threading.Thread.Sleep(300);
				Require(GetAncestor(WindowFromPoint(point),2)==handle && GetAncestor(WindowFromPoint(new System.Drawing.Point((int)end.X,(int)end.Y)),2)==handle,"toolbar obscured");
				System.Windows.Forms.Cursor.Position=point;
				System.Threading.Thread.Sleep(150);
				mouse_event(2,0,0,0,IntPtr.Zero);
				try {
					for(int i=1;i<=20;i++) {
						System.Threading.Thread.Sleep(30);
						System.Windows.Forms.Cursor.Position=new System.Drawing.Point(point.X,point.Y+(int)((end.Y-start.Y)*i/20));
					}
				}
				finally { mouse_event(4,0,0,0,IntPtr.Zero); }
			});
			Until(()=>task.IsCompleted);
			task.Wait();
			Until(()=>grid.Items[1]==first);
			Console.WriteLine("PASS toolbar mouse drag");
		}
		finally { System.Windows.Forms.Cursor.Position=cursor; }
	}
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint command);
	static void Folders() {
		var folder=Directory.CreateDirectory("目录 选择").FullName;
		var owner=new System.Windows.Interop.WindowInteropHelper(Window).Handle;
		foreach(int page in new[]{5,6}) {
			var view=SwitchImage(page);
			var target=(ComboBox)view.FindName("_Target");
			var previous=target.Text;
			foreach(bool accept in new[]{false,true}) {
				target.Text=Path.Combine(folder,"file.pdf");
				bool owned=false;
				int ticks=0;
				using(var timer=new System.Windows.Forms.Timer{Interval=250}) {
					timer.Tick+=delegate {
						EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr h,IntPtr p) {
							if(Class(h)!="#32770" || !IsWindowVisible(h))return true;
							owned=GetWindow(h,4)==owner;
							PostMessage(h,0x111,(IntPtr)(accept && ++ticks<5?1:2),p);
							return false;
						},IntPtr.Zero);
					};
					timer.Start();
					view.GetType().GetMethod("Browse_Click",Instance).Invoke(view,new object[]{null,null});
				}
				Require(owned && target.Text==(accept?folder:Path.Combine(folder,"file.pdf")),"folder "+page+" "+accept+" "+target.Text);
			}
			target.Text=previous;
		}
		Console.WriteLine("PASS folder owner, cancel and confirm for extract/render");
	}
	static FrameworkElement SwitchImage(int index) {
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=index;
		Until(delegate { return true; });
		return (FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
	}
	static void Restored(string e, string r) {
		foreach (int i in new[]{5,6}) {
			var page=SwitchImage(i);
			Require(((ComboBox)page.FindName("_Target")).Text==Path.GetFullPath(i==5?e:r)
				&& ((TextBox)page.FindName("_Range")).Text=="","Reload "+i);
		}
	}
	static void Images(string mode, bool render) {
		var page=SwitchImage(render?6:5);
		bool cancel=mode=="cancel", failure=mode=="failure";
		string b=Path.GetFullPath("B.pdf"), c=Path.GetFullPath("C.pdf");
		var files=mode=="multi" || cancel ? new[]{b,c}:new[]{b};
		string target=Path.GetFullPath(failure?(render?"bad.pdf":"blocked"):mode+(render?"R":"E"));
		_Error=null;
		if(failure && !render) File.WriteAllText(target,"old");
		var picker=page.FindName("_Source");
		picker.GetType().GetMethod("SelectFiles",Instance).Invoke(picker,new object[]{files});
		((CheckBox)page.FindName("_Auto")).SetCurrentValue(CheckBox.IsCheckedProperty,false);
		((ComboBox)page.FindName("_Target")).Text=target;
		((TextBox)page.FindName("_Range")).Text=render?"1":mode=="single"?"1-2":"2";
		((Button)page.FindName(render?"_Render":"_Extract")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		if(cancel) ((Button)Window.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(delegate { return !(bool)Prop(Window,"IsTaskBusy"); });
		string status=((TextBlock)Window.FindName("_StatusText")).Text;
		Console.WriteLine(mode+" "+render+" "+status);
		Require(status.StartsWith(cancel?"已取消":failure?"失败":"成功"),status);
		if(failure) Require(_Error!=null && File.ReadAllText("blocked")=="old","Failure");
		else if(!cancel) foreach(var file in files) {
			string dir=files.Length==1?target:Path.Combine(target,Path.GetFileNameWithoutExtension(file));
			var outputs=Directory.GetFiles(dir);
			Require(outputs.Length==(!render && mode=="single"?2:1),dir);
			foreach(var image in outputs) using(var bmp=System.Drawing.Image.FromFile(image)) Require(bmp.Width>0,image);
		}
	}
	protected static int RunConfig(string mode) {
		Dialogs.Current=new SaveDocumentTests();
		var app=new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Window=app.MainWindow;
				((ListBox)Window.FindName("_Navigation")).SelectedIndex=8;
				switch(mode) {
					case "empty": case "invalid": case "all": AllButtons(mode); break;
					case "visible":
						var area=SystemParameters.WorkArea;
						Require(MonitorFromWindow(new System.Windows.Interop.WindowInteropHelper(Window).Handle,0)!=IntPtr.Zero,"no monitor");
						Require(area.Contains(new Rect(Window.Left,Window.Top,Window.Width,Window.Height)),"Off screen "+Window.RestoreBounds);
						break;
					case "restartMax": case "restartNormal":
						Require(Window.WindowState==(mode=="restartMax"?WindowState.Maximized:WindowState.Normal)
							&& ((ListBox)Window.FindName("_Navigation")).IsVisible && ((FrameworkElement)Window.FindName("_StatusBar")).IsVisible
							&& !Window.Topmost && Window.RestoreBounds==new Rect(64,48,1100,720),"restart "+mode+" "+Window.RestoreBounds);
						break;
					case "geometry0": case "geometry1": case "geometry2":
						bool max=mode=="geometry2";
						Require(Window.WindowState==(max?WindowState.Maximized:WindowState.Normal),"startup "+mode);
						if(mode=="geometry0") ExportRetry();
						FullScreenChecks();
						foreach(string phase in new[]{"start","full"}) {
							if(phase=="full") Window.GetType().GetMethod("ToggleFullScreen",Instance).Invoke(Window,null);
							var file=Path.GetFullPath(mode+phase+".json");
							Choose(file,()=>SettingsCommand("_SaveOptions"));
							var data=Json.Deserialize<Map>(File.ReadAllText(file));
							CheckBounds(data,max);
							Require(!data.ContainsKey("最近使用的文档") || data["最近使用的文档"]==null,"export history");
						}
						break;
					case "toolbar": case "toolbarRestart": Toolbar(mode=="toolbarRestart"); break;
					case "broken": Require(_Error!=null && _Error.Contains(".bak"),"Missing warning"); break;
					case "locked": Require(_Error!=null && _Error.Contains("不会覆盖"),"Missing lock warning"); break;
					case "theme": case "dark": case "light": case "system": ThemeTest(mode); break;
					case "disabled": ThemeTest(mode); Window.Left=200; break;
					case "readonly": Window.Left=200; break;
					case "maximize": Window.WindowState=WindowState.Maximized; break;
					case "normal": case "max":
						((ListBox)Window.FindName("_Navigation")).SelectedIndex=2;
						var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
						var engine=(ComboBox)page.FindName("_Engine");
						Require((int)((ComboBox)page.FindName("_Language")).SelectedValue==1033 && engine.SelectedIndex!=2
							&& ((CheckBox)page.FindName("_Mono")).IsChecked==false && ((CheckBox)page.FindName("_Raw")).IsChecked==true,"OCR restart");
						engine.SelectedIndex=2;
						if(mode=="normal") Require(Window.Left==64 && Window.Top==48 && Window.Width==1100 && Window.Height==720,"Geometry");
						else Require(Window.WindowState==WindowState.Maximized,"Maximized");
						break;
					case "restart": Restored("blocked","multiR"); Folders(); break;
					default:
						if(mode=="multi") Restored("singleE","singleR");
						if(mode=="cancel") Restored("multiE","multiR");
						if(mode=="failure") Restored("cancelE","multiR");
						Images(mode,false);
						Images(mode,true);
						break;
				}
				Window.Close();
			}
			catch(Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
		}));
		return app.Run();
	}
}
