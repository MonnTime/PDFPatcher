using System;
using System.IO;
using System.Reflection;
using System.Xml;
using iTextSharp.text;
using iTextSharp.text.pdf;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Model;

class InfoComparison {
	[STAThread]
	static void Main() {
		var file=Path.GetFullPath("A.pdf");
		using(var doc=new Document()) {
			var writer=PdfWriter.GetInstance(doc,File.Open(file,FileMode.CreateNew));
			doc.AddTitle("原标题");
			doc.AddAuthor("AuthorA");
			doc.Open();
			PdfOutline root=null;
			for(int i=1;i<=12;i++) {
				doc.NewPage();
				doc.Add(new Paragraph("Page "+i));
				if(i==1)root=new PdfOutline(writer.RootOutline,new PdfDestination(PdfDestination.FIT),"主页");
				if(i==5)new PdfOutline(root,new PdfDestination(PdfDestination.FIT),"Child");
			}
		}
		var assembly=typeof(ExporterOptions).Assembly;
		var worker=assembly.GetType("PDFPatcher.Processor.Worker");
		var flags=BindingFlags.Static|BindingFlags.NonPublic;
		var options=(ExporterOptions)assembly.GetType("PDFPatcher.AppContext").GetProperty("Exporter").GetValue(null,null);
		foreach(var encoding in new[]{"UTF-8","GB18030","UTF-16"}) {
			options.Encoding=encoding;
			foreach(var ext in new[]{".xml",".txt"}) {
				string target=Path.GetFullPath("baseline/"+encoding+ext);
				File.WriteAllText(target,"old");
				worker.GetMethod("ExportInfo",flags).Invoke(null,new object[]{new FilePath(file),new FilePath(target)});
				if(File.ReadAllText(target)=="old")throw new Exception("legacy export");
			}
		}
		var xml=new XmlDocument();
		var info=Path.GetFullPath("baseline/edit.xml");
		xml.Load("baseline/UTF-8.xml");
		((XmlElement)xml.SelectSingleNode("/PDF信息/文档信息")).SetAttribute("标题","ImportedTitle");
		xml.Save(info);
		var source=typeof(SourceItem).GetMethod("Create",flags,null,new[]{typeof(string)},null).Invoke(null,new object[]{file});
		var output=Path.GetFullPath("baseline/import.pdf");
		worker.GetMethod("PatchDocument",flags).Invoke(null,new object[]{source,new FilePath(output),info,new ImporterOptions(),new PatcherOptions(),true});
		using(var pdf=new PdfReader(output)) {
			if(pdf.NumberOfPages!=12 || pdf.Info["Title"]!="ImportedTitle")throw new Exception("legacy import");
			Console.WriteLine("PASS legacy 6 exports, ImportedTitle 12 pages");
		}
		var mixed=Path.GetFullPath("mixed.pdf");
		using(var doc=new Document(PageSize.A4)) {
			PdfWriter.GetInstance(doc,File.Open(mixed,FileMode.CreateNew));
			doc.Open();
			doc.Add(new Paragraph("A4"));
			doc.SetPageSize(PageSize.A5);
			doc.NewPage();
			doc.Add(new Paragraph("A5"));
		}
		var settings=Path.GetFullPath("baseline/mixed.xml");
		options.Encoding="UTF-8";
		worker.GetMethod("ExportInfo",flags).Invoke(null,new object[]{new FilePath(mixed),new FilePath(settings)});
		xml.Load(settings);
		Console.WriteLine("Legacy mixed "+xml.SelectSingleNode("/PDF信息/页面设置").OuterXml);
		source=typeof(SourceItem).GetMethod("Create",flags,null,new[]{typeof(string)},null).Invoke(null,new object[]{mixed});
		var patched=Path.GetFullPath("baseline/mixed.pdf");
		worker.GetMethod("PatchDocument",flags).Invoke(null,new object[]{source,new FilePath(patched),settings,new ImporterOptions(),new PatcherOptions(),true});
		using(var before=new PdfReader(mixed))
		using(var after=new PdfReader(patched)) {
			Console.WriteLine("Legacy last page {0} -> {1}",before.GetPageSize(2),after.GetPageSize(2));
		}
	}
}
