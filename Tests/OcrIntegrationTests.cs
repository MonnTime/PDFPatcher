using System;
using System.IO;
using System.Linq;
using System.Reflection;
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
	static void Export(string[] files,string target,bool raw,bool color) {
		var method=Worker.GetMethod("Ocr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(OcrOptions),typeof(bool),Engine},null);
		var options=new OcrOptions{OutputOriginalOcrResult=raw,PreserveColor=color};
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
		int fields=0,rows=0,matched=0,exact=0;
		foreach(var template in templates) {
			var name=Path.GetFileNameWithoutExtension(template);
			var lines=XElement.Load(name+".xml").Descendants("内容").ToArray();
			int i=0;
			using(var doc=MuPDF.Document.Open(Path.GetFullPath(Path.Combine("output",name+".pdf"))))
			using(var page=doc.LoadPage(0)) {
				var tp=page.TextPage;
				foreach(var line in XElement.Load(template).Descendants("内容")) {
					var truth=line.Attribute("truth").Value.Split(' ').Select(float.Parse).ToArray();
					var y=(truth[1]+truth[3])/4;
					string expected=lines[i++].Attribute("文本").Value;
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
		Console.WriteLine("PDF roundtrip: rows {0}/{1}, fields {2}/{3}",matched,rows,exact,fields);
		Require(matched==244 && rows==244 && exact==156 && fields==156,"selection");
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
			if(args.Length>0 && args[0].Length>0) Samples(args[0]);
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
	}
}
