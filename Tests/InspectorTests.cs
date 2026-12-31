using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;

class InspectorTests : SaveDocumentTests {
	[STAThread]
	static int Main() { return RunInspector(); }
}

partial class SaveDocumentTests {
	static readonly Type XmlExport=typeof(App).Assembly.GetType("PDFPatcher.Services.InspectorXmlExport",true);
	static object Selection(object pdf,params object[] nodes) {
		return Activator.CreateInstance(XmlExport,Instance,null,new object[]{pdf,nodes.Cast<DocumentObject>().ToArray()},null);
	}
	static void Reject(Action action,string test) {
		try { action(); }
		catch(TargetInvocationException ex) {
			if(ex.InnerException is IOException || ex.InnerException is InvalidOperationException || ex.InnerException is InvalidDataException)return;
			throw;
		}
		throw new Exception("Accepted "+test);
	}
	static void InspectXml(DocumentInspectorControl page,int count) {
		var file=Sample("结构 & "+count+".pdf","测试<&>",count);
		var hash=Hash(file);
		page.ExecuteCommand("OpenFile",file);
		Until(()=>!page.IsBusy);
		var pdf=Field(page,"_pdf");
		var roots=(DocumentObject[])Field(pdf,"_rootObjects");
		var last=roots[roots.Length-2];
		var end=Child(last,"第"+count+"页");
		Require(roots.Length==(count==302?6:3),"root count");
		Func<object,string,string,Func<bool>,bool> save=(plan,path,version,current)=>
			(bool)XmlExport.GetMethod("Save",Instance).Invoke(plan,new object[]{page,version,path,current});
		Action<string,bool,string,object[]> check=(name,trailer,pages,nodes)=>{
			string target=Path.GetFullPath(name+count+".xml");
			var plan=Selection(pdf,nodes);
			var resolved=(DocumentObject[])XmlExport.GetMethod("Resolve",Instance).Invoke(plan,new[]{pdf});
			Require(resolved.Cast<object>().SequenceEqual(nodes),"resolve "+name);
			Require(save(plan,target,hash,()=>true),"save "+name);
			var doc=new XmlDocument();
			doc.Load(target);
			var root=doc.DocumentElement;
			Require(root.Name=="PDF信息" && root.GetAttribute("页数")==count.ToString()
				&& root.GetNamespaceOfPrefix("pdf")=="pdf:ContentXml" && (root.SelectSingleNode("Trailer/文档编录")!=null)==trailer
				&& doc.OuterXml.Contains("结构 &amp; ") && File.ReadAllText(target).Contains("encoding=\"utf-8\""),name+" root");
			var items=root.SelectNodes("页面").Cast<XmlElement>().ToArray();
			Require(String.Join(",",items.Select(x=>x.GetAttribute("页码")))==pages,name+" pages");
			foreach(var item in items) {
				Require(item.HasAttribute("资源编号") && item["MediaBox"]!=null && item.SelectSingleNode("命令//*[@文本='PAGE "+item.GetAttribute("页码")+"']")!=null,name+" content");
			}
			Console.WriteLine("PASS "+name+" "+items.Length+" page(s)");
		};
		if(count==302) check("overlap",false,"301,302",new[]{end,last});
		else if(count==301) check("all",false,String.Join(",",Enumerable.Range(1,count)),new[]{last});
		else {
			var first=Child(last,"第1页");
			check("first",false,"1",new[]{first});
			check("last",false,"12",new[]{end});
			check("many",false,"1,5,12",new[]{end,Child(last,"第5页"),first});
			check("trailer",true,"",new[]{roots[0]});
			check("mixed",true,"1",new[]{first,roots[0]});
			Reject(()=>Selection(pdf),"empty");
			Reject(()=>Selection(pdf,first,roots.Last()),"mixed unsupported");
			var plan=Selection(pdf,first);
			var target=Path.GetFullPath("old.xml");
			File.WriteAllText(target,"OLD");
			Reject(()=>save(plan,file,hash,()=>true),"overwrite source");
			Reply=false;
			Prompt=null;
			Require(!save(plan,target,hash,()=>true) && Prompt!=null,"decline");
			Reply=true;
			Prompt=null;
			Reject(()=>save(plan,target,"outdated",()=>true),"version");
			Prompt=null;
			int visits=0;
			Reject(()=>save(plan,target,hash,()=>++visits<3),"selection changed");
			Prompt=null;
			using(File.OpenRead(target))Reject(()=>save(plan,target,hash,()=>true),"locked");
			Require(File.ReadAllText(target)=="OLD" && !Directory.GetFiles(".",".pdfpatcher-*").Any(),"protected");
			Prompt=null;
			Require(save(plan,target,hash,()=>true) && Prompt!=null,"replace");
			Prompt=null;
		}
		Require(!page.IsDirty && Hash(file)==hash,"source unchanged");
	}
	protected static int RunInspector() {
		var app=new App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate {
			try {
				Dialogs.Current=new SaveDocumentTests();
				Window=app.MainWindow;
				((ListBox)Window.FindName("_Navigation")).SelectedIndex=10;
				Until(()=>true);
				var page=(DocumentInspectorControl)Page();
				var settings=(ExporterOptions)typeof(App).Assembly.GetType("PDFPatcher.AppContext").GetProperty("Exporter").GetValue(null,null);
				settings.Encoding="GB18030";
				settings.ExtractImages=settings.ExportBinaryStream=true;
				var dirs=Directory.GetDirectories(".");
				foreach(var count in new[]{12,301,302}) InspectXml(page,count);
				Require(settings.Encoding=="GB18030" && settings.ExtractImages && settings.ExportBinaryStream
					&& !Directory.GetDirectories(".").Except(dirs).Any(),"global settings and sidecars");
				Console.WriteLine("PASS XML protection and options");
				Window.Close();
			}
			catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
		}));
		return app.Run();
	}
}
