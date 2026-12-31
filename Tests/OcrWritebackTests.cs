using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using PDFPatcher.Common;
using iTextSharp.text.pdf;

[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
class OcrWritebackTests : IDialogService {
	static Action Confirm;
	public void ShowError(string message) { throw new Exception(message); }
	public void ShowError(string message, Exception ex) { throw new Exception(message, ex); }
	public void ShowInfo(string message) {}
	public bool ConfirmYesNo(string message) { if (Confirm != null) Confirm(); return true; }
	public bool ConfirmOkCancel(string message) { throw new Exception(message); }
	public bool TryGetPassword(string filePath,out string password) { throw new Exception("Unexpected password prompt"); }
	public bool? ConfirmYesNoCancel(string message) { throw new Exception(message); }
	const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
	static Assembly App = typeof(PDFPatcher.OcrOptions).Assembly;
	static Type Worker = App.GetType("PDFPatcher.Processor.Worker");
	const string Xml = "<PDF信息><识别结果 页码=\"1\"><图片 宽=\"800\" 高=\"240\" 矩阵=\"400 0 0 120 0 0\"><内容 文本=\"测试\" 左=\"40\" 上=\"40\" 右=\"136\" 下=\"88\" /></图片></识别结果></PDF信息>";

	static void Create() {
		using (var bmp = new System.Drawing.Bitmap(800,240))
		using (var g = System.Drawing.Graphics.FromImage(bmp))
		using (var font = new System.Drawing.Font("SimHei",48,System.Drawing.GraphicsUnit.Pixel)) {
			g.Clear(System.Drawing.Color.White);
			g.DrawString("测试",font,System.Drawing.Brushes.Black,34,34);
			bmp.Save("pic.png",System.Drawing.Imaging.ImageFormat.Png);
		}
		var doc = new iTextSharp.text.Document(new iTextSharp.text.Rectangle(400,120));
		var writer = PdfWriter.GetInstance(doc, File.Create("a.pdf"));
		doc.Open();
		writer.DirectContent.AddImage(iTextSharp.text.Image.GetInstance(Path.GetFullPath("pic.png")),400,0,0,120,0,0);
		doc.NewPage();
		writer.DirectContent.MoveTo(1,1);
		writer.DirectContent.LineTo(20,20);
		writer.DirectContent.Stroke();
		doc.Close();
		File.Copy("a.pdf","b.pdf");
		File.WriteAllText("a.xml", Xml);
	}
	static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
	static void Run(string[] files, string xml, string output) {
		var method = Worker.GetMethod("ImportOcr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(string),typeof(bool)},null);
		try { method.Invoke(null,new object[]{files,xml,output,true}); }
		catch(TargetInvocationException ex) { throw ex.InnerException; }
	}
	static void Reject(Action test) {
		try { test(); }
		catch(IOException) { return; }
		catch(InvalidDataException) { return; }
		catch(XmlException) { return; }
		catch(OperationCanceledException) { return; }
		throw new Exception("unexpected success");
	}
	static void Mode(string name) {
		var field = App.GetType("PDFPatcher.Common.FileHelper").GetField("__OverwriteMode",Static);
		field.SetValue(null,Enum.Parse(field.FieldType,name));
	}
	static void Compound() {
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(800,800));
		var writer=PdfWriter.GetInstance(doc,File.Create("book.pdf"));
		doc.Open();
		var image=iTextSharp.text.Image.GetInstance(Path.GetFullPath("pic.png"));
		new PdfOutline(writer.RootOutline,new PdfDestination(PdfDestination.FIT),"Keep chapter");
		doc.Add(new iTextSharp.text.Paragraph("Native PDF label"));
		writer.DirectContent.AddImage(image,400,0,0,120,15,400);
		var field=new TextField(writer,new iTextSharp.text.Rectangle(50,600,250,630),"Entry");
		field.Text="Keep value";
		writer.AddAnnotation(field.GetTextField());
		doc.NewPage();
		writer.DirectContent.AddImage(image,0,400,-120,0,300,150);
		doc.NewPage();
		writer.DirectContent.AddImage(image,400,30,0,120,15,400);
		doc.NewPage();
		writer.DirectContent.AddImage(image,400,0,0,120,15,400);
		writer.DirectContent.AddImage(image,400,0,0,120,55,150);
		doc.NewPage();
		doc.Add(new iTextSharp.text.Paragraph("Untouched"));
		doc.NewPage();
		writer.DirectContent.AddImage(image,400,0,0,120,15,400);
		writer.DirectContent.AddImage(image,400,0,0,120,15,150);
		doc.Close();
		var result=Xml.Replace("400 0 0 120 0 0","400 0 0 120 15 400");
		var tag=result.Substring(result.IndexOf("<图片"),result.IndexOf("</识别结果>")-result.IndexOf("<图片"));
		var page2="<识别结果 页码=\"2\">"+tag.Replace("400 0 0 120 15 400","0 400 -120 0 300 150")+"</识别结果>";
		var page3="<识别结果 页码=\"3\">"+tag.Replace("400 0 0 120 15 400","400 30 0 120 15 400")+"</识别结果>";
		var page4="<识别结果 页码=\"4\">"+tag+tag.Replace("15 400","55 150")+"</识别结果>";
		File.WriteAllText("book.xml",result.Replace("</PDF信息>",page2+page3+page4+"</PDF信息>"));
		var original=File.ReadAllBytes("book.pdf");
		Run(new[]{"book.pdf"},"book.xml","book-out.pdf");
		Run(new[]{"book-out.pdf"},"book.xml","book-again.pdf");
		foreach(var path in new[]{"book-out.pdf","book-again.pdf"}) {
			using(var pdf=new PdfReader(path))
			using(var input=new PdfReader("book.pdf")) {
				Require(pdf.NumberOfPages==6 && !pdf.IsRebuilt(),"compound structure");
				Require(pdf.AcroFields.GetField("Entry")=="Keep value","form value");
				Require(pdf.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST).GetAsString(PdfName.TITLE).ToUnicodeString()=="Keep chapter","outline");
				Require(Encoding.ASCII.GetString(pdf.GetPageContent(1)).Contains("Native PDF label"),"native label");
				Require(input.GetPageContent(5).SequenceEqual(pdf.GetPageContent(5)),"unselected page");
			}
		}
		File.WriteAllText("partial.xml","<PDF信息><识别结果 页码=\"4\">"+tag+"</识别结果></PDF信息>");
		Reject(delegate{Run(new[]{"book.pdf"},"partial.xml","partial.pdf");});
		File.WriteAllText("ambiguous.xml","<PDF信息>"+page4.Replace("页码=\"4\"","页码=\"6\"").Replace("55 150","15 150")+"</PDF信息>");
		Reject(delegate{Run(new[]{"book.pdf"},"ambiguous.xml","partial.pdf");});
		Require(!File.Exists("partial.pdf") && original.SequenceEqual(File.ReadAllBytes("book.pdf")),"partial write");
		Console.WriteLine("PASS forms, outline, native text, rotation, skew, repeated image, unselected page and repeat");
	}

	static void Clipping() {
		Directory.CreateDirectory("clip-out");
		File.WriteAllText("clip-out/clip.pdf","keep");
		File.WriteAllText("clip.xml",Xml);
		foreach(var mode in new[]{"W","W*","crop","tiles","gap","form","restored","offset"}) {
			var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(420,350));
			var writer=PdfWriter.GetInstance(doc,File.Create("clip.pdf"));
			if(mode=="crop" || mode=="offset")
				writer.CropBoxSize=new iTextSharp.text.Rectangle(mode=="crop"?200:10,10,415,340);
			doc.Open();
			var canvas=writer.DirectContent;
			var image=iTextSharp.text.Image.GetInstance(Path.GetFullPath("pic.png"));
			if(mode=="W" || mode=="W*" || mode=="restored") {
				canvas.SaveState();
				canvas.Rectangle(200,0,200,120);
				if(mode=="W*")canvas.EoClip();else canvas.Clip();
				canvas.NewPath();
				if(mode=="restored")canvas.RestoreState();
			}
			if(mode=="form") {
				var template=canvas.CreateTemplate(400,120);
				template.BoundingBox=new iTextSharp.text.Rectangle(200,0,400,120);
				template.AddImage(image,400,0,0,120,0,0);
				canvas.AddTemplate(template,0,0);
			}
			else if(mode=="offset")canvas.AddImage(image,400,0,0,120,10,10);
			else canvas.AddImage(image,400,0,0,120,0,0);
			if(mode=="W" || mode=="W*")canvas.RestoreState();
			if(mode=="tiles" || mode=="gap")canvas.AddImage(image,400,0,0,120,0,mode=="tiles"?120:180);
			doc.Close();
			if(mode=="offset" || mode=="restored") {
				File.WriteAllText("clip.xml",mode=="offset"?Xml.Replace("120 0 0","120 10 10"):Xml);
				Run(new[]{"clip.pdf"},"clip.xml",mode+".pdf");
				Require(File.Exists(mode+".pdf"),mode);
				continue;
			}
			var source=File.ReadAllBytes("clip.pdf");
			try {
				Run(new[]{"a.pdf","clip.pdf"},"a.xml","clip-out");
				throw new Exception("unsafe writeback: "+mode);
			}
			catch(InvalidDataException ex) {
				Require(ex.Message.Contains("裁切") || ex.Message.Contains("分片"),mode+": "+ex.Message);
			}
			Require(!File.Exists("clip-out/a.pdf") && File.ReadAllText("clip-out/clip.pdf")=="keep"
				&& source.SequenceEqual(File.ReadAllBytes("clip.pdf")) && File.ReadAllText("clip.xml")==Xml,mode);
		}
		Console.WriteLine("PASS clipping, form, tiles, gap, restored graphics state and offset crop");
	}

	static void Overlay(PdfWriter writer,string mode) {
		var c=writer.DirectContent;
		if(mode=="tiny") {
			var white=iTextSharp.text.Image.GetInstance(2,2,1,8,new byte[]{255,255,255,255});
			c.AddImage(white,400,0,0,120,0,0);
		}
		if(mode=="nested") {
			c.SaveState();
			c.ConcatCTM(0.5f,0,0,0.5f,-200,0);
			c.AddImage(iTextSharp.text.Image.GetInstance(Path.GetFullPath("pic.png")),800,0,0,240,410,0);
			c.RestoreState();
		}
		if(mode=="text" || mode=="invisible" || mode=="restoreText") {
			if(mode=="restoreText")c.SetLiteral("q BT 3 Tr ET Q\n");
			c.BeginText();
			c.SetFontAndSize(BaseFont.CreateFont(),650);
			if(mode=="invisible")c.SetTextRenderingMode(3);
			if(mode=="text")c.SetTextRenderingMode(0);
			c.SetGrayFill(1);
			c.SetTextMatrix(-50,0);
			c.ShowText("I");
			c.EndText();
		}
		if(mode=="annotation" || mode=="outside") {
			int x=mode=="outside"?410:0;
			var note=PdfAnnotation.CreateSquareCircle(writer,new iTextSharp.text.Rectangle(x,0,x+400,120),"",true);
			var ap=PdfAppearance.CreateAppearance(writer,400,120);
			ap.SetGrayFill(1);
			ap.Rectangle(0,0,400,120);
			ap.Fill();
			note.SetAppearance(PdfAnnotation.APPEARANCE_NORMAL,ap);
			writer.AddAnnotation(note);
		}
	}

	static void Visibility() {
		Directory.CreateDirectory("visibility-out");
		File.WriteAllText("visibility-out/image.pdf","keep");
		File.WriteAllText("image.xml",Xml);
		using(var bmp=new System.Drawing.Bitmap("pic.png")) {
			bmp.SetPixel(799,239,System.Drawing.Color.Transparent);
			bmp.Save("soft.png",System.Drawing.Imaging.ImageFormat.Png);
		}
		foreach(var mode in new[]{"alpha","layer","cover","soft","restored","background","opaque","ended",
			"tiny","nested","text","invisible","restoreText","annotation","outside"}) {
			var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(mode=="outside"?820:400,120));
			var writer=PdfWriter.GetInstance(doc,File.Create("image.pdf"));
			doc.Open();
			var c=writer.DirectContent;
			var image=iTextSharp.text.Image.GetInstance(Path.GetFullPath(mode=="soft"?"soft.png":"pic.png"));
			c.SaveState();
			if(mode=="alpha" || mode=="restored" || mode=="opaque")
				c.SetGState(new PdfGState{FillOpacity=mode=="opaque"?1:0});
			if(mode=="restored") {c.RestoreState();c.SaveState();}
			if(mode=="layer" || mode=="ended") {
				c.BeginLayer(new PdfLayer("Hidden",writer){On=false});
				c.BeginMarkedContentSequence(new PdfName("Span"));
				c.EndMarkedContentSequence();
				if(mode=="ended")c.EndLayer();
			}
			if(mode=="background"){c.SetGrayFill(1);c.Rectangle(0,0,400,120);c.Fill();}
			c.AddImage(image,400,0,0,120,0,0);
			if(mode=="layer")c.EndLayer();
			if(mode=="cover"){c.SetGrayFill(1);c.Rectangle(0,0,400,120);c.Fill();}
			Overlay(writer,mode);
			c.RestoreState();
			doc.Close();
			if(mode=="restored" || mode=="background" || mode=="opaque" || mode=="ended"
				|| mode=="invisible" || mode=="outside") {
				Run(new[]{"image.pdf"},"image.xml","visible-"+mode+".pdf");
				Require(File.Exists("visible-"+mode+".pdf"),mode);
				continue;
			}
			var source=File.ReadAllBytes("image.pdf");
			try {
				Run(new[]{"a.pdf","image.pdf"},"a.xml","visibility-out");
				throw new Exception("unsafe writeback: "+mode);
			}
			catch(InvalidDataException ex) {
				string reason=mode=="layer"?"图层":mode=="alpha" || mode=="soft"?"透明度":"遮挡";
				Require(ex.Message.Contains(reason),mode+": "+ex.Message);
			}
			Require(!File.Exists("visibility-out/a.pdf") && File.ReadAllText("visibility-out/image.pdf")=="keep"
				&& source.SequenceEqual(File.ReadAllBytes("image.pdf")) && File.ReadAllText("image.xml")==Xml,mode);
		}
		Console.WriteLine("PASS transparency, optional content, paths, mask, images, text, annotations and visible controls");
	}

	static void Encrypted() {
		var doc=new iTextSharp.text.Document();
		var writer=PdfWriter.GetInstance(doc,File.Create("encrypted.pdf"));
		writer.SetEncryption(null,Encoding.UTF8.GetBytes("temporary-owner"),PdfWriter.ALLOW_PRINTING,PdfWriter.STANDARD_ENCRYPTION_128);
		doc.Open();
		writer.DirectContent.AddImage(iTextSharp.text.Image.GetInstance(Path.GetFullPath("pic.png")),400,0,0,120,0,0);
		doc.Close();
		var before=File.ReadAllBytes("encrypted.pdf");
		Reject(delegate{Run(new[]{"encrypted.pdf"},"a.xml","old.pdf");});
		Require(File.ReadAllText("old.pdf")=="keep" && before.SequenceEqual(File.ReadAllBytes("encrypted.pdf")),"encrypted");
		Console.WriteLine("PASS encrypted PDF refusal");
	}
	[STAThread]
	static int Main() {
		try {
			Dialogs.Current = new OcrWritebackTests();
			Create();
			Mode("Overwrite");
			var options = new PDFPatcher.OcrOptions();
			var export = Worker.GetMethod("Ocr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(PDFPatcher.OcrOptions),typeof(bool)},null);
			File.WriteAllText("keep.xml","keep");
			foreach(string range in new[]{"0","3","1-3","-3","1,1","1,-2","1,,2","abc","1;bad","1-2,2"}) {
				options.PageRanges = range;
				try {
					export.Invoke(null,new object[]{new[]{"a.pdf"},"keep",options,true});
					throw new Exception("bad range accepted");
				}
				catch(TargetInvocationException ex) { Require(ex.InnerException is ArgumentException,ex.ToString()); }
			}
			if (Type.GetTypeFromProgID("MODI.Document")==null) {
				options.PageRanges = "2-1";
				try {
					export.Invoke(null,new object[]{new[]{"a.pdf"},"keep",options,true});
					throw new Exception("missing engine accepted");
				}
				catch(TargetInvocationException ex) { Require(ex.InnerException is InvalidOperationException,ex.ToString()); }
			}
			Require(File.ReadAllText("keep.xml")=="keep","export target");
			var source = File.ReadAllBytes("a.pdf");
			var one = new[]{"a.pdf"};
			var both = new[]{"a.pdf","b.pdf"};
			Run(one,"a.xml","first.pdf");
			using (var pdf = new PdfReader("first.pdf")) {
				var content = Encoding.ASCII.GetString(pdf.GetPageContent(1));
				Require(pdf.NumberOfPages==2 && content.Contains("3 Tr") && content.Contains(" Tj"), "missing OCR");
			}
			Run(new[]{"first.pdf"},"a.xml","again.pdf");
			var good = File.ReadAllBytes("first.pdf");
			File.WriteAllText("old.pdf","keep");
			Encrypted();
			Clipping();
			Visibility();
			Compound();
			File.WriteAllText("existing-local.txt","<PDF信息/>");
			foreach(var bad in new[]{Xml.Replace("矩阵","丢失"),Xml.Replace("400 0 0","400 0 1 0"),
				Xml.Replace("400 0 0","0 0 0"),Xml.Replace("400 0 0","NaN 0 0"),Xml.Replace("400 0 0","399 0 0"),
				Xml.Replace("800","799"),Xml.Replace("测试","𠮷"),Xml.Replace("测试"," "),
				Xml.Replace("136","40"),Xml.Replace("136","801"),Xml.Replace("页码=\"1\"","页码=\"3\""),
				Xml.Replace("文本=","方向=\"纵向\" 文本="),Xml.Replace("</PDF信息>","")+Xml.Replace("<PDF信息>",""),
				"<PDF信息/>","<PDF信息><识别结果 页码=\"1\"/></PDF信息>","<!DOCTYPE PDF信息>"+Xml,
				"<!DOCTYPE PDF信息 [<!ENTITY ext SYSTEM \"existing-local.txt\">]>"+Xml.Replace("</PDF信息>","&ext;</PDF信息>"),"<bad"}) {
				File.WriteAllText("b.xml",bad);
				Reject(delegate{Run(new[]{"first.pdf"},"b.xml","old.pdf");});
				Require(File.ReadAllText("old.pdf")=="keep" && File.ReadAllText("b.xml")==bad,"changed old target or xml");
			}
			Directory.CreateDirectory("out");
			Reject(delegate{Run(both,"a.xml","out");});
			Require(!Directory.GetFiles("out").Any(),"partial invalid batch");
			File.WriteAllText("b.xml",Xml);
			Reject(delegate{Run(both,"a.xml","old.pdf");});
			Reject(delegate{Run(both,"a.xml",Directory.GetCurrentDirectory());});
			Reject(delegate{Run(new[]{"a.pdf","a.pdf"},"a.xml","out");});
			Reject(delegate{Run(one,"a.xml","a.pdf");});
			Confirm = delegate { File.AppendAllText("b.xml"," "); };
			Reject(delegate{Run(one,"b.xml","old.pdf");});
			Confirm = delegate { throw new OperationCanceledException(); };
			Reject(delegate {Run(one,"a.xml","old.pdf");});
			Confirm = null;
			File.WriteAllText("b.xml",Xml.Replace("测试","改变"));
			Reject(delegate {Run(new[]{"first.pdf"},"b.xml","old.pdf");});
			File.WriteAllText("b.xml",Xml);
			Mode("Skip");
			Run(one,"a.xml","old.pdf");
			Require(File.ReadAllText("old.pdf")=="keep","skip");
			Mode("Overwrite");
			using (File.Open("old.pdf",FileMode.Open,FileAccess.Read,FileShare.Read)) {
				Reject(delegate { Run(one,"a.xml","old.pdf"); });
			}
			Require(File.ReadAllText("old.pdf")=="keep","lock");
			Run(one,"a.xml","old.pdf");
			Directory.CreateDirectory("locked");
			File.WriteAllText("locked/b.pdf","keep");
			using(File.Open("locked/b.pdf",FileMode.Open,FileAccess.Read,FileShare.Read)) {
				Reject(delegate {Run(both,"a.xml","locked");});
			}
			Require(File.Exists("locked/a.pdf") && File.ReadAllText("locked/b.pdf")=="keep","second failure");
			Run(both,"a.xml","out");
			Require(Directory.GetFiles("out","*.pdf").Length==2 && !Directory.GetDirectories(".",".ocr-*").Any(),"staging");
			Require(source.SequenceEqual(File.ReadAllBytes("a.pdf")) && good.SequenceEqual(File.ReadAllBytes("first.pdf")) && File.ReadAllText("a.xml")==Xml,"sources");
			Console.WriteLine("PASS OCR XML validation, repeat, batch, input hashes, staging, skip, lock and retry");
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}
