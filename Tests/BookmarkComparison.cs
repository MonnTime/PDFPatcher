using System;
using System.IO;
using System.Reflection;
using iTextSharp.text;
using iTextSharp.text.pdf;
using PDFPatcher;
using PDFPatcher.Model;

class BookmarkComparison {
	[STAThread]
	static void Main() {
		var input=Path.GetFullPath("标题 A.pdf");
		using(var doc=new Document()) {
			PdfWriter.GetInstance(doc,File.Open(input,FileMode.CreateNew));
			doc.Open();
			var titles=new[]{"Chapter","Section","123","Hidden","Appendix","Final"};
			var sizes=new[]{24,18,18,18,24,16};
			for(int i=0;i<titles.Length;i++) {
				doc.NewPage();
				doc.Add(new Paragraph(titles[i],FontFactory.GetFont("Helvetica",sizes[i])));
				doc.Add(new Paragraph("body",FontFactory.GetFont("Helvetica",10)));
			}
		}
		var worker=typeof(AutoBookmarkOptions).Assembly.GetType("PDFPatcher.Processor.Worker");
		var create=worker.GetMethod("CreateBookmark",BindingFlags.NonPublic|BindingFlags.Static);
		var o=new AutoBookmarkOptions{CreateBookmarkForFirstPage=false,ExportTextCoordinates=true};
		foreach(var name in new[]{"default.xml","high.xml","first-line.xml","filter.xml","old.txt"}) {
			o.FirstLineAsTitle=name=="first-line.xml";
			o.TitleThreshold=name=="high.xml" || o.FirstLineAsTitle?20:13;
			if(name=="filter.xml") {
				o.IgnoreNumericTitle=true;
				o.IgnorePatterns.Add(new MatchPattern("^Hidd",false,false,true));
				o.LevelAdjustment.Add(new AutoBookmarkOptions.LevelAdjustmentOption{
					Condition=new AutoBookmarkCondition.TextSizeCondition{MinSize=16,MaxSize=16},AdjustmentLevel=0});
			}
			string output=Path.GetFullPath("baseline/"+name);
			create.Invoke(null,new object[]{input,output,o});
			var xml=new PdfInfoXmlDocument();
			xml.Load(output);
			Console.WriteLine("Baseline "+name+" bookmarks="+xml.GetElementsByTagName("书签").Count);
		}
	}
}
