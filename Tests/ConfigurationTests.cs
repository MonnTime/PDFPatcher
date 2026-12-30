using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using PDFPatcher.Common;
using WF = System.Windows.Forms;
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
		var recent = Json.Serialize(settings["最近使用的文档"]);
		Require(recent.Contains("B.pdf"),"Missing history");
		settings["检查更新间隔"] = 37;
		settings["窗口设置"] = Json.Deserialize<Map>("{\"左\":64,\"上\":48,\"宽\":1100,\"高\":720,\"状态\":0}");
		File.WriteAllText(Config,Json.Serialize(settings));
		foreach (var mode in new[]{"normal","normal","maximize","max","max"}) {
			StartConfig(mode);
			Paths("blocked","multiR");
			Require((int)Settings()["检查更新间隔"]==37 && Json.Serialize(Settings()["最近使用的文档"])==recent,mode);
		}
		var before = Hash(Config);
		File.SetAttributes(Config, FileAttributes.ReadOnly);
		try { StartConfig("readonly"); Require(Hash(Config)==before,"Read only"); }
		finally { File.SetAttributes(Config, FileAttributes.Normal); }
		using(File.Open(Config, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) StartConfig("locked");
		Require(Hash(Config)==before,"Locked");
		File.WriteAllText(Config,"{\"保存程序设置\":false,\"检查更新间隔\":77}");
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
	static WF.Control Box(string name) { return (WF.Control)Field(Page(),name); }
	static void SwitchImage(int index) {
		((ListBox)Window.FindName("_Navigation")).SelectedIndex=index;
		Until(delegate { return true; });
	}
	static void Restored(string e, string r) {
		foreach (int i in new[]{5,6}) {
			SwitchImage(i);
			if(i==5) Require(Box("_TargetBox").Text==Path.GetFullPath(e) && Box("_ExtractPageRangeBox").Text=="","Reload extract");
			else {
				var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
				Require(((ComboBox)page.FindName("_Target")).Text==Path.GetFullPath(r) && ((TextBox)page.FindName("_Range")).Text=="","Reload render");
			}
		}
	}
	static void Images(string mode, bool render) {
		SwitchImage(render?6:5);
		bool cancel=mode=="cancel", failure=mode=="failure";
		string b=Path.GetFullPath("B.pdf"), c=Path.GetFullPath("C.pdf");
		var files=mode=="multi" || cancel ? new[]{b,c}:new[]{b};
		string target=Path.GetFullPath(failure?(render?"bad.pdf":"blocked"):mode+(render?"R":"E"));
		_Error=null;
		if(render) {
			var page=(FrameworkElement)((ContentControl)Window.FindName("_ContentHost")).Content;
			var picker=page.FindName("_Source");
			picker.GetType().GetMethod("SelectFiles",Instance).Invoke(picker,new object[]{files});
			((CheckBox)page.FindName("_Auto")).SetCurrentValue(CheckBox.IsCheckedProperty,false);
			((ComboBox)page.FindName("_Target")).Text=target;
			((TextBox)page.FindName("_Range")).Text="1";
			((Button)page.FindName("_Render")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		}
		else {
			var picker=Box("_SourceFileControl");
			picker.GetType().GetMethod("SelectFiles",Instance).Invoke(picker,new object[]{files});
			((WF.CheckBox)Box("_AutoOutputDirBox")).Checked=false;
			if(failure) File.WriteAllText(target,"old");
			Box("_TargetBox").Text=target;
			Box("_ExtractPageRangeBox").Text=mode=="single"?"1-2":"2";
			((WF.Button)Box("_ExtractButton")).PerformClick();
		}
		if(cancel) ((Button)Window.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Until(delegate { return !(bool)Prop(Field(Window,"_LegacyMainForm"),"IsTaskBusy"); });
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
				switch(mode) {
					case "broken": Require(_Error!=null && _Error.Contains(".bak"),"Missing warning"); break;
					case "locked": Require(_Error!=null && _Error.Contains("不会覆盖"),"Missing lock warning"); break;
					case "disabled": case "readonly": Window.Left=200; break;
					case "maximize": Window.WindowState=WindowState.Maximized; break;
					case "normal": case "max":
						if(mode=="normal") Require(Window.Left==64 && Window.Top==48 && Window.Width==1100 && Window.Height==720,"Geometry");
						else Require(Window.WindowState==WindowState.Maximized,"Maximized");
						break;
					case "restart": Restored("blocked","multiR"); break;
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
