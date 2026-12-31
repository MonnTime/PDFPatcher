using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;
using iTextSharp.text.pdf;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Views.Controls;
using PDFPatcher.Views.Pages;

class InfoExchangeTests : ExtractPageTests, IDialogService {
	static Window Shell;
	static InfoExchangePage Page;
	static DataGrid Grid;
	static string Mode;
	static bool Asked;
	static bool LastPageWarning;
	static bool? InPlace;
	static T Setting<T>(string name) {
		return (T)typeof(App).Assembly.GetType("PDFPatcher.AppContext").GetProperty(name).GetValue(null,null);
	}
	static ExporterOptions Exporter { get { return Setting<ExporterOptions>("Exporter"); } }
	static ImporterOptions Importer { get { return Setting<ImporterOptions>("Importer"); } }
	bool IDialogService.ConfirmYesNo(string message) {
		if(message.Contains("末页")) { LastPageWarning=true;return false; }
		return true;
	}
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		if(message.StartsWith("是否覆盖目标文件？"))return base.ConfirmYesNoCancel(message);
		if(message.Contains("原始 PDF"))return InPlace;
		Require(message.Contains("任务尚未结束"),message);
		Asked=true;
		return Mode=="wait";
	}
	static void Click(object b) { ((Button)b).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
	static void Add(params string[] files) {
		Page.GetType().GetMethod("AddFiles",Instance).Invoke(Page,new object[]{files,null});
		var end=DateTime.UtcNow.AddSeconds(12);
		do {
			Shell.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
			Require(DateTime.UtcNow<end,"load timeout");
		} while(!Page.IsEnabled);
		Require(Grid.Items.Count==files.Length,"rows");
	}
	static void Setup(string info,string output) {
		((ComboBox)Page.FindName("_Info")).Text=info;
		((FilePickerBox)Page.FindName("_Target")).SetCurrentValue(FilePickerBox.TextProperty,output??"");
	}
	static string Run(string name,string info,string output=null,string state="成功",int count=1,int answer=0) {
		Setup(info,output);
		string log=Execute(name,false,answer,delegate {
			Shell.GetType().GetMethod("ExecutePageCommand",Instance).Invoke(Shell,new object[]{output==null?"_SaveBookmark":"_Action"});
			Require((bool)_Runner.GetType().GetProperty("IsBusy").GetValue(_Runner,null),"not started");
			Click(Page.FindName("_Export"));
			Click(Page.FindName("_Apply"));
		});
		var total=(ProgressBar)Shell.FindName("_TotalProgress");
		var status=((TextBlock)Shell.FindName("_StatusText")).Text;
		Require(status.StartsWith(state+"：") && log.Contains(status) && total.Value==count && total.Maximum==Grid.Items.Count,name+" "+log);
		if(count==0)Require(!log.Contains("成功导出") && !log.Contains("成功修改"),"false success");
		return log;
	}
	static void Edit(Action<Window> change,bool accept) {
		bool shown=false;
		Exception failure=null;
		Shell.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Shell.OwnedWindows.Cast<Window>().SingleOrDefault(x=>x.IsVisible);
			if(w==null)return;
			shown=true;
			try {
				change(w);
				if(accept)Click(w.FindName("_Accept"));
			}
			catch(Exception ex){failure=ex;}
			finally{if(w.IsVisible)w.Close();}
		}));
		Click(Page.FindName("_InfoOptions"));
		if(failure!=null)throw failure;
		Require(shown,"settings");
	}
	static PdfInfoXmlDocument Read(string path) {
		var doc=new PdfInfoXmlDocument();
		doc.Load(path);
		return doc;
	}
	static void Verify(string file,string title) {
		using(var pdf=new PdfReader(file))
		using(var old=new PdfReader("baseline/import.pdf")) {
			Require(pdf.Info["Title"]==title && pdf.NumberOfPages==12 && pdf.Info["Author"]=="AuthorA",file);
			for(int i=1;i<=12;i++)Require(pdf.GetPageContent(i).SequenceEqual(old.GetPageContent(i)),"page "+i);
			var root=pdf.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST);
			Require(root.GetAsString(PdfName.TITLE).ToUnicodeString()=="主页" &&
				root.GetAsDict(PdfName.FIRST).GetAsString(PdfName.TITLE).ToUnicodeString()=="Child","nested");
		}
	}
	static void PageSample(string name,params int[] styles) {
		var seed=Sample(name+"-seed.pdf","sample",styles.Length);
		using(var pdf=new PdfReader(seed))
		using(var stamp=new PdfStamper(pdf,File.Open(name+".pdf",FileMode.CreateNew))) {
			for(int i=0;i<styles.Length;i++) {
				var page=pdf.GetPageN(i+1);
				switch(styles[i]) {
					case 1: page.Put(PdfName.MEDIABOX,new PdfRectangle(0,0,420,595));break;
					case 2: page.Put(PdfName.ROTATE,new PdfNumber(90));break;
					case 3: page.Put(PdfName.CROPBOX,new PdfRectangle(12,16,500,730));break;
					case 4: page.Put(PdfName.TRIMBOX,new PdfRectangle(21,22,480,710));break;
					case 5: page.Put(PdfName.ARTBOX,new PdfRectangle(24,25,460,690));break;
					case 6: page.Put(PdfName.BLEEDBOX,new PdfRectangle(9,10,510,740));break;
				}
			}
		}
	}
	static void RoundTrip(string name,string ranges,string unit) {
		var source=Path.GetFullPath(name+".pdf");
		var hash=Hash(source);
		var xml=name+"-pages.xml";
		var output=name+"-roundtrip.pdf";
		Add(source);
		Exporter.UnitConverter.Unit=unit;
		Run("page export "+name,xml);
		var nodes=Read(xml).SelectNodes("/PDF信息/页面设置/页面").Cast<XmlElement>().ToArray();
		Require(String.Join(",",nodes.Select(n=>n.GetAttribute("页码范围")))==ranges,"ranges "+name);
		LastPageWarning=false;
		Run("page import "+name,xml,output);
		Require(!LastPageWarning && hash==Hash(source),"unexpected warning or source change");
		using(var before=new PdfReader(source))
		using(var after=new PdfReader(output)) {
			Require(before.NumberOfPages==after.NumberOfPages,"page count");
			for(int i=1;i<=before.NumberOfPages;i++) {
				Require(before.GetPageRotation(i)==after.GetPageRotation(i) &&
					before.GetPageContent(i).SequenceEqual(after.GetPageContent(i)),name+" rotation/content "+i);
				foreach(var key in new[]{"media","crop","art","bleed","trim"}) {
					var left=key=="media"?before.GetPageSize(i):key=="crop"?before.GetCropBox(i):before.GetBoxSize(i,key);
					var right=key=="media"?after.GetPageSize(i):key=="crop"?after.GetCropBox(i):after.GetBoxSize(i,key);
					if(left==null || right==null)Require(left==right,name+" missing "+key);
					else {
						float tolerance=unit=="点"?0.001f:0.04f;
						Require(Math.Abs(left.Left-right.Left)<tolerance && Math.Abs(left.Bottom-right.Bottom)<tolerance &&
							Math.Abs(left.Right-right.Right)<tolerance && Math.Abs(left.Top-right.Top)<tolerance,name+" "+key+" "+i);
					}
				}
			}
		}
	}
	static void CheckInvalidGroups() {
		var type=typeof(App).Assembly.GetType("PDFPatcher.Services.InfoExportBatch");
		var batch=Activator.CreateInstance(type,Instance,null,new object[]{Exporter,new string[0]},null);
		var verify=type.GetMethod("VerifyPageSettings",Instance);
		using(var pdf=new PdfReader("mixed.pdf")) {
			foreach(var test in new[]{"old","gap","overlap","missing","rotation","crop","empty"}) {
				var doc=Read(test=="old"?"baseline/mixed.xml":"mixed-pages.xml");
				var pages=doc.DocumentElement["页面设置"];
				var last=(XmlElement)pages.LastChild;
				switch(test) {
					case "gap":last.SetAttribute("页码范围","3");break;
					case "overlap":last.SetAttribute("页码范围","1-2");break;
					case "missing":pages.RemoveChild(last);break;
					case "rotation":last.SetAttribute("旋转角度","90");break;
					case "crop":last.SetAttribute("截取边框","1 2 3 4");break;
					case "empty":last.RemoveAttribute("页码范围");break;
				}
				try {verify.Invoke(batch,new object[]{pdf,doc,"mixed.pdf"});throw new Exception("accepted "+test);}
				catch(System.Reflection.TargetInvocationException ex){Require(ex.InnerException is InvalidDataException,ex.ToString());}
			}
		}
		Console.WriteLine("PASS 7 invalid page settings rejected");
	}
	static void CheckTextOperators() {
		var source=Path.GetFullPath("operators.pdf");
		const string commands="16 TL\n(AAA) Tj\n(BBB) '\n1 2 (CCC) \"\n[(DDD)] TJ\n(EEE) Tj\n";
		using(var doc=new iTextSharp.text.Document()) {
			var writer=PdfWriter.GetInstance(doc,File.Open(source,FileMode.CreateNew));
			doc.Open();
			var content=writer.DirectContent;
			content.BeginText();
			content.SetFontAndSize(BaseFont.CreateFont(BaseFont.HELVETICA,BaseFont.WINANSI,false),12);
			content.SetTextMatrix(60,720);
			content.SetLiteral(commands);
			content.EndText();
		}
		var hash=Hash(source);
		using(var pdf=new PdfReader(source))
		using(var w=XmlWriter.Create("selected.xml",new XmlWriterSettings { Encoding=new System.Text.UTF8Encoding(false) })) {
			Require(System.Text.Encoding.ASCII.GetString(pdf.GetPageContent(1)).Contains(commands),"source text operators");
			var type=typeof(App).Assembly.GetType("PDFPatcher.Processor.PdfContentExport");
			var export=Activator.CreateInstance(type,new ExporterOptions { ExtractPageDictionary=true,ExportContentOperators=true });
			w.WriteStartElement("PDF信息");
			w.WriteAttributeString("xmlns","pdf",null,"pdf:ContentXml");
			type.GetMethod("ExportPage",Instance,null,new[]{typeof(PdfReader),typeof(XmlWriter),typeof(int[])},null)
				.Invoke(export,new object[]{pdf,w,new[]{1}});
			w.WriteEndElement();
		}
		Add(source);
		Run("text operators","operators.xml");
		Require(hash==Hash(source),"operator sample changed");
		var failures=new System.Collections.Generic.List<string>();
		foreach(var path in new[]{"selected.xml","operators.xml"}) {
			var xml=new XmlDocument();
			xml.Load(path);
			var nodes=xml.SelectNodes("//页面/命令//*[@文本]").Cast<XmlElement>().ToArray();
			var sequence=String.Join(",",nodes.Select(n=>n.GetAttribute("name")+":"+n.GetAttribute("文本")));
			Console.WriteLine(path+" "+sequence);
			if(sequence!="Tj:AAA,':BBB,\":CCC,TJ:DDD,Tj:EEE") {
				failures.Add(path);
				continue;
			}
			var args=nodes[2].SelectNodes("参数/*").Cast<XmlElement>().ToArray();
			Require(args.Length==3 && args[0].GetAttribute("值")=="1" && args[1].GetAttribute("值")=="2"
				&& args[2].GetAttribute("值").Replace(" ","")=="434343",path+" spacing and bytes");
		}
		Require(failures.Count==0,"text operator order: "+String.Join(", ",failures));
		Console.WriteLine("PASS selected page and information exchange text operators, spacing, bytes and source hash");
	}
	static void Test() {
		string a=Path.GetFullPath("A.pdf"),b=Sample("B.pdf","B",2);
		string ha=Hash(a),hb=Hash(b);
		Shell.Width=820;
		Shell.Height=480;
		Add(a);
		Edit(delegate(Window w) {
			var tabs=(TabControl)w.FindName("_Tabs");
			for(int i=0;i<3;i++){tabs.SelectedIndex=i;w.UpdateLayout();}
			((ComboBox)w.FindName("_Encoding")).Text="bad-charset";
			Click(w.FindName("_Accept"));
			Require(_Error!=null && w.IsVisible,"invalid charset");
			_Error=null;
			((ComboBox)w.FindName("_Encoding")).Text="UTF-8";
		},true);
		Require(Exporter.Encoding=="UTF-8","options applied");
		Edit(delegate(Window w){ Click(w.FindName("_Reset")); },false);
		Require(Exporter.Encoding=="UTF-8","reset cancel");
		foreach(string encoding in new[]{"UTF-8","GB18030","UTF-16"}) {
			Exporter.Encoding=encoding;
			Run("xml "+encoding,encoding+".xml");
			CheckProduct(Read(encoding+".xml"));
			Require(Read(encoding+".xml").DocumentElement.InnerXml==Read("baseline/"+encoding+".xml").DocumentElement.InnerXml,"xml baseline");
			Run("txt "+encoding,encoding+".txt");
			Require(Hash(encoding+".txt")==Hash("baseline/"+encoding+".txt"),"txt baseline");
			var xml=Read(encoding+".xml");
			xml.InfoNode.Title="ImportedTitle";
			xml.Save(encoding+".xml");
			Run("import "+encoding,encoding+".xml","import-"+encoding+".pdf");
			Verify("import-"+encoding+".pdf","ImportedTitle");
			Run("text import "+encoding,encoding+".txt","text-"+encoding+".pdf");
			Verify("text-"+encoding+".pdf","原标题");
		}
		Exporter.Encoding="Big5";
		File.WriteAllText("old.xml","old");
		Run("Big5 refused","old.xml",null,"失败",0);
		Exporter.Encoding="UTF-8";
		Require(File.ReadAllText("old.xml")=="old","Big5 corrupted target");
		PageSample("single",0);
		PageSample("same",0,0,0,0);
		PageSample("groups",0,0,1,1,0,0);
		PageSample("changes",0,1,2,3,4,5,6);
		PageSample("rotate",0,0,0,2);
		PageSample("crop",0,0,0,3);
		RoundTrip("single","1","点");
		RoundTrip("same","1-4","毫米");
		RoundTrip("groups","1-2,3-4,5-6","厘米");
		RoundTrip("changes","1,2,3,4,5,6,7","点");
		RoundTrip("rotate","1-3,4","英寸");
		RoundTrip("crop","1-3,4","点");
		RoundTrip("mixed","1,2","厘米");
		CheckInvalidGroups();
		Exporter.ExtractPageSettings=false;
		Run("mixed metadata only","mixed.xml");
		Require(Read("mixed.xml").DocumentElement["页面设置"]==null,"mixed settings omitted");
		var mixedHash=Hash("mixed.pdf");
		Run("legacy mixed import warning","baseline/mixed.xml","mixed.pdf","已取消",0);
		Require(LastPageWarning && Hash("mixed.pdf")==mixedHash,"legacy mixed import");
		Importer.ImportPageSettings=false;
		Run("ignore legacy page settings","baseline/mixed.xml","mixed-safe.pdf");
		using(var mixed=new PdfReader("mixed-safe.pdf"))Require(mixed.GetPageSize(2).Width==420,"mixed dimensions");
		Importer.ImportPageSettings=true;
		Exporter.ExtractPageSettings=true;
		Add(a);
		Run("cannot export to PDF",a,null,"失败",0);
		Run("export skip","old.xml",null,"全部跳过",1,7);
		Run("export cancel","old.xml",null,"已取消",0,2);
		using(File.Open("old.xml",FileMode.Open,FileAccess.Read,FileShare.Read))Run("export locked","old.xml",null,"失败",0,6);
		Require(File.ReadAllText("old.xml")=="old","old xml");
		Run("export retry","old.xml",null,"成功",1,6);
		Run("import missing","missing.xml","guard.pdf","失败",0);
		File.WriteAllText("bad.xml","<!DOCTYPE PDF信息 [<!ENTITY x 'text'>]><PDF信息>&x;</PDF信息>");
		Run("DTD","bad.xml","guard.pdf","失败",0);
		File.WriteAllText("bad.xml","<PDF信息><识别结果/></PDF信息>");
		Run("OCR","bad.xml","guard.pdf","失败",0);
		File.WriteAllText("bad.txt","#版本=0.3.3\r\n#缩进标记=\r\nHeading 1");
		Run("empty indent","bad.txt","guard.pdf","失败",0);
		File.WriteAllText("bad.xml","<PDF信息><文档书签><书签 文本=\"bad\" 页码=\"20\"/></文档书签></PDF信息>");
		Run("bad destination","bad.xml","guard.pdf","失败",0);
		Require(!File.Exists("guard.pdf"),"invalid import output");
		File.WriteAllText("guard.pdf","old");
		Run("import skip","UTF-8.xml","guard.pdf","全部跳过",1,7);
		Run("import cancel","UTF-8.xml","guard.pdf","已取消",0,2);
		using(File.Open("guard.pdf",FileMode.Open,FileAccess.Read,FileShare.Read))Run("import locked","UTF-8.xml","guard.pdf","失败",0,6);
		Require(File.ReadAllText("guard.pdf")=="old","old pdf");
		Run("import retry","UTF-8.xml","guard.pdf","成功",1,6);
		Verify("guard.pdf","ImportedTitle");
		Add(a,b);
		Run("batch export","out/info.xml",null,"成功",2);
		Require(Read("out/A.xml").InfoNode.Title=="原标题" && Read("out/B.xml").InfoNode.Author=="B","batch");
		Run("batch text","text.txt",null,"成功",2);
		Require(File.Exists("text/A.txt") && File.Exists("text/B.txt"),"legacy relative paths");
		File.Copy("UTF-8.xml","A.xml");
		File.Copy("UTF-8.txt","A.txt");
		Run("missing second","out/info.xml","patch/<源文件名>.pdf","失败",0);
		Require(!Directory.Exists("patch"),"wrote first");
		File.Copy("text/B.txt","B.txt");
		Run("batch XML priority TXT fallback","","patch/<源文件名>.pdf","成功",2);
		Verify("patch/A.pdf","ImportedTitle");
		using(var pdf=new PdfReader("patch/B.pdf"))Require(pdf.NumberOfPages==2 && pdf.Info["Author"]=="B","B");
		using(File.Open("out/B.xml",FileMode.Open,FileAccess.Read,FileShare.Read))Run("partial batch export","out/info.xml",null,"部分失败",1,6);
		using(File.Open("patch/B.pdf",FileMode.Open,FileAccess.Read,FileShare.Read))Run("partial batch import","","patch/<源文件名>.pdf","部分失败",1,6);
		Add(a,a);
		Run("duplicate export","dup/info.xml",null,"失败",0);
		Run("duplicate import","","dup/<源文件名>.pdf","失败",0);
		Exporter.ExtractPageContent=true;
		Exporter.ExtractPageDictionary=true;
		Exporter.ExportContentOperators=true;
		Exporter.ExportDecodedText=true;
		CheckTextOperators();
		Add(b);
		Exporter.ExtractImages=true;
		Exporter.ExportBinaryStream=true;
		Exporter.ExtractPageRange="1-3";
		Run("invalid range","advanced.xml",null,"失败",0);
		Exporter.ExtractPageRange="1";
		Run("advanced files","advanced.xml");
		Require(Directory.GetFiles("advanced/图片文件").Length>0 && Directory.GetFiles("advanced/数据流").Length>0,"sidecars");
		Require(String.IsNullOrEmpty(Exporter.Images.OutputPath) && !File.ReadAllText("advanced.xml").Contains(".pdfpatcher-"),"stage leaked");
		var image=Directory.GetFiles("advanced/图片文件").First();
		File.WriteAllText(image,"old image");
		using(File.Open("advanced.xml",FileMode.Open,FileAccess.Read,FileShare.Read))Run("sidecar rollback","advanced.xml",null,"失败",0,6);
		Require(File.ReadAllText(image)=="old image","rollback");
		Run("sidecar retry","advanced.xml",null,"成功",1,6);
		Require(File.ReadAllText(image)!="old image","sidecar retry");
		Edit(delegate(Window w) {
			Click(w.FindName("_Reset"));
			((ComboBox)w.FindName("_Encoding")).Text="UTF-8";
			((RadioButton)w.FindName("_Keep")).IsChecked=true;
		},true);
		Require(!Exporter.ExtractPageContent && Importer.KeepPageLinks,"options reset");
		File.Copy(a,"copy.pdf");
		File.WriteAllText("copy.tmp","keep");
		Add(Path.GetFullPath("copy.pdf"));
		InPlace=false;
		Run("in place skip","UTF-8.xml","copy.pdf","全部跳过",1);
		InPlace=null;
		Run("in place cancel","UTF-8.xml","copy.pdf","已取消",0);
		Require(Hash("copy.pdf")==ha,"in-place guard");
		InPlace=true;
		Run("in place accept","UTF-8.xml","copy.pdf");
		Verify("copy.pdf","ImportedTitle");
		Require(File.ReadAllText("copy.tmp")=="keep" && Hash(a)==ha && Hash(b)==hb,"source protection");
	}
	[STAThread]
	static int Main(string[] args) {
		Mode=args.FirstOrDefault();
		var app=new App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new InfoExchangeTests();
				Shell=app.MainWindow;
				_Runner=Shell.GetType().GetField("_Runner",Instance).GetValue(Shell);
				((ListBox)Shell.FindName("_Navigation")).SelectedIndex=9;
				Page=(InfoExchangePage)((ContentControl)Shell.FindName("_ContentHost")).Content;
				Grid=(DataGrid)Page.FindName("_Files");
				if(Mode==null) Test();
				else {
					Require(Exporter.Encoding=="UTF-8" && Importer.KeepPageLinks,"restart");
					Add(Path.GetFullPath("A.pdf"));
					Setup(Mode+".xml",null);
					Click(Page.FindName("_Export"));
				}
				Shell.Close();
			}
			catch(Exception ex){ Console.Error.WriteLine(ex);app.Shutdown(1); }
		}));
		int code=app.Run();
		if(code==0 && Mode!=null) {
			Require(Asked && File.Exists(Mode+".xml")==(Mode=="wait") && !Directory.GetDirectories(".",".pdfpatcher-*").Any(),"close "+Mode);
			if(Mode=="wait")Require(Read("wait.xml").Bookmarks.Count==1,"wait output");
		}
		if(code==0)Console.WriteLine("PASS information exchange "+(Mode??"export and import"));
		return code;
	}
}
