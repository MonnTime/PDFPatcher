using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PDFPatcher;
using PDFPatcher.Common;
using iTextSharp.text.pdf;
using MuPDF.Extensions;

class OcrIntegrationTests {
	static Assembly App = typeof(OcrOptions).Assembly;
	static Type Worker = App.GetType("PDFPatcher.Processor.Worker");
	static Type Engine = App.GetType("PDFPatcher.Services.Ocr.OcrEngine");
	const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
	static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
	static void Export(string[] files,string target,bool raw,bool color,string range=null) {
		var method=Worker.GetMethod("Ocr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(OcrOptions),typeof(bool),Engine},null);
		var options=new OcrOptions{OutputOriginalOcrResult=raw,PreserveColor=color,PageRanges=range};
		method.Invoke(null,new object[]{files,target,options,true,Enum.Parse(Engine,"Rapid")});
	}
	static void Import(string[] files,string xml,string target) {
		var method=Worker.GetMethod("ImportOcr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(string),typeof(bool)},null);
		method.Invoke(null,new object[]{files,xml,target,true});
	}
	static void Create(string png,string path) {
		var image=iTextSharp.text.Image.GetInstance(Path.GetFullPath(png));
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(image.Width/2,image.Height/2));
		var writer=PdfWriter.GetInstance(doc,File.Open(path,FileMode.CreateNew));
		doc.Open();
		writer.DirectContent.AddImage(image,image.Width/2,0,0,image.Height/2,0,0);
		doc.Close();
	}
	static void SelectedPages() {
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(700,180));
		var writer=PdfWriter.GetInstance(doc,File.Open("pages.pdf",FileMode.CreateNew));
		var image=iTextSharp.text.Image.GetInstance(Path.GetFullPath("single.png"));
		doc.Open();
		writer.DirectContent.AddImage(image,700,0,0,180,0,0);
		doc.NewPage();
		doc.Add(new iTextSharp.text.Paragraph("Only native text"));
		doc.NewPage();
		writer.DirectContent.AddImage(image,700,0,0,180,0,0);
		doc.Close();
		var source=File.ReadAllBytes("pages.pdf");
		var files=new[]{"pages.pdf"};
		try {
			Export(files,"empty.xml",true,true,"2");
			throw new Exception("native page exported");
		}
		catch(TargetInvocationException ex) {
			Require(ex.InnerException is InvalidDataException && !File.Exists("empty.xml"),ex.ToString());
		}
		Export(files,"pages.xml",true,true,"1,3");
		var xml=File.ReadAllBytes("pages.xml");
		Require(XElement.Load("pages.xml").Descendants("识别结果").Select(p=>(int)p.Attribute("页码")).SequenceEqual(new[]{1,3}),"range");
		Import(files,"pages.xml","selected.pdf");
		using(var input=new PdfReader("pages.pdf"))
		using(var output=new PdfReader("selected.pdf")) {
			Require(output.NumberOfPages==3 && !output.IsRebuilt() && input.GetPageContent(2).SequenceEqual(output.GetPageContent(2)),"native page");
			foreach(int p in new[]{1,3})Require(System.Text.Encoding.ASCII.GetString(output.GetPageContent(p)).Contains("3 Tr"),"missing OCR");
		}
		Require(source.SequenceEqual(File.ReadAllBytes("pages.pdf")) && xml.SequenceEqual(File.ReadAllBytes("pages.xml")),"changed inputs");
		Console.WriteLine("PASS real range 1,3, unchanged native page and no-image refusal");
	}
	static int Distance(string a,string b) {
		var last=Enumerable.Range(0,b.Length+1).ToArray();
		for(int i=1;i<=a.Length;i++) {
			var next=new int[b.Length+1];
			next[0]=i;
			for(int j=1;j<=b.Length;j++) {
				next[j]=Math.Min(last[j-1]+(a[i-1]==b[j-1]?0:1),Math.Min(next[j-1],last[j])+1);
			}
			last=next;
		}
		return last[b.Length];
	}
	static bool Overlap(float[] a,float[] b) {
		float intersection=Math.Max(0,Math.Min(a[2],b[2])-Math.Max(a[0],b[0]))*Math.Max(0,Math.Min(a[3],b[3])-Math.Max(a[1],b[1]));
		return intersection/((a[2]-a[0])*(a[3]-a[1])+(b[2]-b[0])*(b[3]-b[1])-intersection)>=.70;
	}
	static void Samples(string root) {
		string opt=Path.Combine(root,"opt");
		var templates=Directory.GetFiles(Path.Combine(opt,"q1280"),"*.xml").Where(f=>Path.GetFileNameWithoutExtension(f).Length>3)
			.Concat(Directory.GetFiles(Path.Combine(opt,"unseen"),"*.xml")).OrderBy(f=>f).ToArray();
		Require(templates.Length==52,"template count");
		Directory.CreateDirectory("output");
		var files=templates.Select(f=>Path.GetFileNameWithoutExtension(f)+".pdf").ToArray();
		foreach(var file in files) {
			string dir=file.StartsWith("new")?Path.Combine(opt,"samples"):Path.Combine(root,"extra");
			Create(Path.Combine(dir,Path.ChangeExtension(file,".png")),file);
		}
		Export(files,"results.xml",true,true);
		Import(files,"results.xml","output");
		int fields=0,rows=0,matched=0,exact=0,positions=0;
		var scores=new Dictionary<string,int[]>();
		foreach(var template in templates) {
			var name=Path.GetFileNameWithoutExtension(template);
			var group=Regex.Replace(name,@"\d+$","");
			if(!scores.ContainsKey(group))scores[group]=new int[5];
			var counts=scores[group];
			var original=File.ReadAllLines(Path.Combine(group=="new"?Path.Combine(opt,"samples"):Path.Combine(root,"extra"),name+".gt.txt"));
			var lines=XElement.Load(name+".xml").Descendants("内容").ToArray();
			int i=0;
			using(var doc=MuPDF.Document.Open(Path.GetFullPath(Path.Combine("output",name+".pdf"))))
			using(var page=doc.LoadPage(0)) {
				var tp=page.TextPage;
				var bounds=new List<float[]>();
				foreach(var block in tp) if(block.Type!=MuPDF.BlockType.Image) foreach(var row in block) {
					var b=row.Bound;
					bounds.Add(new float[]{b.X0*2,b.Y0*2,b.X1*2,b.Y1*2});
				}
				foreach(var line in XElement.Load(template).Descendants("内容")) {
					var truth=line.Attribute("truth").Value.Split(' ').Select(float.Parse).ToArray();
					var y=(truth[1]+truth[3])/4;
					if(bounds.Count==original.Length && Overlap(truth,bounds[i]))positions++;
					var drawn=original[i];
					string expected=lines[i++].Attribute("文本").Value;
					var clean=Regex.Replace(drawn,@"\s","");
					counts[0]+=Distance(clean,Regex.Replace(expected,@"\s",""));
					counts[1]+=clean.Length;
					counts[2]+=Distance(drawn,expected);
					counts[3]+=drawn.Length;
					if(drawn!=expected)counts[4]++;
					var row=tp.GetSelectionText(new MuPDF.Point(1,y),new MuPDF.Point((float)line.Parent.Attribute("宽")/2-1,y));
					rows++;
					if(row==expected) matched++;
					else Console.WriteLine("row mismatch {0} {1}",name,i);
					foreach(var field in line.Elements("field")) {
						fields++;
						var actual=tp.GetSelectionText(new MuPDF.Point((float)field.Attribute("x")/2,y),new MuPDF.Point((float)field.Attribute("r")/2,y));
						if(actual==field.Attribute("value").Value) exact++;
						else Console.WriteLine("field mismatch {0} {1}",name,i);
					}
				}
				Require(lines.Length==i,"line count "+name);
			}
		}
		foreach(var score in scores) {
			var n=score.Value;
			Console.WriteLine("{0} CER {1}/{2} incl-space {3}/{4}, changed lines {5}",score.Key,n[0],n[1],n[2],n[3],n[4]);
			Require(n[0]<=(score.Key=="mix"?.03:.02)*n[1],"CER");
		}
		Console.WriteLine("PDF roundtrip: rows {0}/{1}, fields {2}/{3}, IoU >= 0.70: {4}/{1}",matched,rows,exact,fields,positions);
		Require(matched==244 && rows==244 && exact==156 && fields==156 && positions>=rows*.95,"selection");
		var other=Directory.GetFiles(Path.Combine(root,"line"),"*.png")
			.Concat(Directory.GetFiles(Path.Combine(root,"extra"),"*.png").Where(f=>!files.Contains(Path.ChangeExtension(Path.GetFileName(f),".pdf")))).ToArray();
		Require(other.Length==31,"additional samples");
		foreach(var png in other) {
			string name=Path.GetFileNameWithoutExtension(png);
			Create(png,name+".pdf");
			var one=new[]{name+".pdf"};
			try {
				Export(one,name+".xml",true,true);
				Require(name!="ctrl03" && name!="blank","unexpected output "+name);
				try {
					Import(one,name+".xml","output/"+name+".pdf");
					Console.WriteLine("import "+name);
				}
				catch(TargetInvocationException ex) {
					if(!(ex.InnerException is InvalidDataException)) throw;
					Console.WriteLine("write rejected "+name+" "+ex.InnerException.Message);
					Require(!File.Exists("output/"+name+".pdf"),"unsafe output");
				}
			}
			catch(TargetInvocationException ex) {
				if(!(ex.InnerException is InvalidDataException)) throw;
				Console.WriteLine("export rejected "+name+" "+ex.InnerException.Message);
				Require(!File.Exists(name+".xml"),"unsafe XML");
			}
		}
	}
	[STAThread]
	static int Main(string[] args) {
		try {
			Dialogs.Current=new OcrWritebackTests();
			using(var bmp=new System.Drawing.Bitmap(1400,360))
			using(var g=System.Drawing.Graphics.FromImage(bmp))
			using(var font=new System.Drawing.Font("Microsoft YaHei",48,System.Drawing.GraphicsUnit.Pixel)) {
				g.Clear(System.Drawing.Color.White);
				g.DrawString("简体中文测试 2026",font,System.Drawing.Brushes.Black,60,60);
				bmp.Save("single.png",System.Drawing.Imaging.ImageFormat.Png);
			}
			Create("single.png","single.pdf");
			var one=new[]{"single.pdf"};
			Export(one,"single.xml",true,true);
			Export(one,"single.txt",false,false);
			Export(one,"",false,true);
			var text=XElement.Load("single.xml").Descendants("内容").Single().Attribute("文本").Value;
			Require(text.Replace(" ","")=="简体中文测试2026" && File.ReadAllText("single.txt").Contains("2026"),"exports");
			Import(one,"single.xml","search.pdf");
			Console.WriteLine("PASS real PDF analysis, TXT, XML and import");
			SelectedPages();
			if(args.Length>0 && args[0].Length>0) Samples(args[0]);
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
	}
}
