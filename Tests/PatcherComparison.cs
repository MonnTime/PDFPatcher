// 在 05a05fa 的独立副本中加载旧 Worker，使用同一批测试输入比对页面成品。
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using iTextSharp.text.pdf;
using PDFPatcher;
using PDFPatcher.Common;
using PDFPatcher.Model;

class PatcherComparison {
	static void Require(bool ok,string message) { if (!ok) throw new Exception(message); }
	static string[] Bookmarks(PdfReader reader) {
		var titles=new System.Collections.Generic.List<string>();
		var root=reader.Catalog.GetAsDict(PdfName.OUTLINES);
		if(root!=null)for(var entry=root.GetAsDict(PdfName.FIRST);entry!=null;entry=entry.GetAsDict(PdfName.NEXT))
			titles.Add(entry.GetAsString(PdfName.TITLE).ToUnicodeString());
		return titles.ToArray();
	}
	static void Compare(string input,string file,bool remove) {
		var flags=BindingFlags.NonPublic|BindingFlags.Static;
		var source=typeof(SourceItem).GetMethod("Create",flags,null,new[]{typeof(string)},null).Invoke(null,new object[]{Path.GetFullPath(input)});
		var worker=typeof(PatcherOptions).Assembly.GetType("PDFPatcher.Processor.Worker",true);
		var target=Path.GetFullPath("baseline/old-"+file+".pdf");
		Require(!File.Exists(target),"existing baseline target");
		var ok=(bool)worker.GetMethod("PatchDocument",flags).Invoke(null,new object[]{
			source,new FilePath(target),null,new ImporterOptions(),new PatcherOptions{RemoveBookmarks=remove},true});
		Require(ok,"baseline generation");
		using(var old=new PdfReader(target))
		using(var actual=new PdfReader("out/"+file+".pdf")) {
			Require(!old.IsRebuilt() && !actual.IsRebuilt() && actual.NumberOfPages==old.NumberOfPages,file);
			foreach(string key in new[]{"Author","Title","Subject","Keywords","Creator","Producer","CreationDate"}) {
				string a,b;
				Require(old.Info.TryGetValue(key,out a)==actual.Info.TryGetValue(key,out b) && a==b,key);
			}
			Require(Bookmarks(old).SequenceEqual(Bookmarks(actual)),"bookmarks");
			Require(old.AcroFields.Fields.Count==actual.AcroFields.Fields.Count,"fields");
			foreach(string key in old.AcroFields.Fields.Keys) Require(old.AcroFields.GetField(key)==actual.AcroFields.GetField(key),key);
			for(int i=1;i<=old.NumberOfPages;i++) {
				Require(old.GetPageContent(i).SequenceEqual(actual.GetPageContent(i)),file+" page "+i);
				if(file!="image")continue;
				var left=old.GetPageN(i).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
				var right=actual.GetPageN(i).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
				Require(left.Size==right.Size && left.Size>0,"image count");
				foreach(var key in left.Keys) {
					var a=(PRStream)left.GetAsStream(key);
					var b=(PRStream)right.GetAsStream(key);
					Require(PdfReader.GetStreamBytesRaw(a).SequenceEqual(PdfReader.GetStreamBytesRaw(b)),"image");
				}
			}
			Console.WriteLine("PASS baseline "+file+" pages="+old.NumberOfPages);
		}
	}
	[STAThread]
	static int Main() {
		try {
			Compare("original.pdf","single",true);
			Compare("original.pdf","bookmarks",false);
			Compare("form.pdf","form",false);
			Compare("B.pdf","image",false);
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
	}
}
