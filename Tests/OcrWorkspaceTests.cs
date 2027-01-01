using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using iTextSharp.text.pdf;
using PDFPatcher;

class OcrWorkspaceTests {
	const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
	static Type TypeOf(string name) { return typeof(OcrOptions).Assembly.GetType("PDFPatcher." + name, true); }
	static void Require(bool ok, string name) { if (!ok) throw new Exception(name); }

	static void CheckImageSize(int width, int height, bool nested, bool allowed) {
		var doc = new iTextSharp.text.Document(new iTextSharp.text.Rectangle(595.2f,841.92f));
		var writer = PdfWriter.GetInstance(doc, File.Create("size.pdf"));
		doc.Open();
		var image = iTextSharp.text.Image.GetInstance(width,height,1,1,new byte[((width+7)/8)*height]);
		var canvas = writer.DirectContent;
		if (nested) {
			var form = canvas.CreateTemplate(595.2f,841.92f);
			form.AddImage(image,595.2f,0,0,841.92f,0,0);
			canvas.AddTemplate(form,0,0);
		}
		else canvas.AddImage(image,595.2f,0,0,841.92f,0,0);
		doc.Close();
		var type = TypeOf("Services.Ocr.OcrWorkspace");
		using (var pdf = new PdfReader("size.pdf")) {
			var resources = pdf.GetPageN(1).GetAsDict(PdfName.RESOURCES);
			try {
				type.GetMethod("CheckImages",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{resources,0});
				Require(allowed,"oversized stream passed preflight: "+width+"x"+height);
			}
			catch (TargetInvocationException ex) {
				Require(!allowed && ex.InnerException is InvalidDataException
					&& ex.InnerException.Message.Contains(width+"×"+height),ex.ToString());
			}
			if (allowed) return;
			using (var workspace = (IDisposable)Activator.CreateInstance(type,true)) {
				try {
					type.GetMethod("Extract",Hidden).Invoke(workspace,new object[]{pdf,1,true});
					throw new Exception("oversized image extracted");
				}
				catch (TargetInvocationException ex) {
					Require(ex.InnerException is InvalidDataException && ex.InnerException.Message.Contains(width+"×"+height),ex.ToString());
				}
				var folder = (string)type.GetProperty("Folder",Hidden).GetValue(workspace,null);
				Require(Directory.GetFileSystemEntries(folder).Length==0,"image created before rejection");
			}
		}
	}

	[STAThread]
	static int Main() {
		try {
			var path = Path.GetFullPath("测试 临时");
			if (path.Length < 160) path = path.PadRight(160, 'x');
			var temp = Directory.CreateDirectory(path).FullName;
			Environment.SetEnvironmentVariable("TEMP", temp);
			Environment.SetEnvironmentVariable("TMP", temp);
			Require(Path.GetTempPath().TrimEnd('\\') == temp, "temporary directory");
			var sentinel = Path.Combine(temp, "ocr-unrelated.tif");
			var options = new OcrOptions { SaveOcredImagePath = Path.GetFullPath("keep.tif") };
			File.WriteAllText(sentinel, "other");
			File.WriteAllText(options.SaveOcredImagePath, "keep");
			var type = TypeOf("Services.Ocr.OcrWorkspace");
			var first = (IDisposable)Activator.CreateInstance(type, true);
			var second = (IDisposable)Activator.CreateInstance(type, true);
			var create = type.GetMethod("NewTiff", Hidden);
			var a = (string)create.Invoke(first, null);
			var other = (string)create.Invoke(first, null);
			var b = (string)create.Invoke(second, null);
			Require(a.Length < 260 && other.Length < 260 && a != other, "deep TEMP and unique TIFF names");
			Require(Path.GetDirectoryName(a) != Path.GetDirectoryName(b), "separate folders");
			File.WriteAllText(a, "a");
			File.WriteAllText(other, "other");
			Require(File.ReadAllText(a) == "a" && File.ReadAllText(other) == "other", "multiple TIFFs");
			File.WriteAllText(b, "b");
			var foreign = Path.Combine(Path.GetDirectoryName(a), "ocr-foreign.tif");
			File.WriteAllText(foreign, "foreign");
			first.Dispose();
			Require(!File.Exists(a) && !File.Exists(other) && File.ReadAllText(b) == "b" && File.ReadAllText(foreign) == "foreign", "ownership");
			Console.WriteLine("PASS TEMP length "+temp.Length+", TIFF length "+a.Length+", ownership and cleanup");
			File.Delete(foreign);
			Directory.Delete(Path.GetDirectoryName(a));
			second.Dispose();
			foreach (var nested in new[]{false,true}) {
				CheckImageSize(1240,1754,nested,true);
				CheckImageSize(2480,3508,nested,true);
				CheckImageSize(10000,2000,nested,true);
				CheckImageSize(4960,7016,nested,false);
				CheckImageSize(10001,100,nested,false);
			}
			Console.WriteLine("PASS direct and Form image limits before extraction");

			var doc = new iTextSharp.text.Document();
			PdfWriter.GetInstance(doc, File.Create("sample.pdf"));
			doc.Open();
			doc.Add(new iTextSharp.text.Paragraph("No images"));
			doc.Close();
			var processor = TypeOf("Processor.OcrProcessor");
			var direction = TypeOf("Model.TextLine").GetProperty("DefaultDirection", BindingFlags.NonPublic | BindingFlags.Static);
			var before = direction.GetValue(null, null);
			options.WritingDirection = (PDFPatcher.Model.WritingDirection)((int)before == 1 ? 2 : 1);
			using (var reader = new PdfReader("sample.pdf")) {
				var instance = Activator.CreateInstance(processor, reader, options);
				processor.GetMethod("PerformOcr", Hidden).Invoke(instance, null);
			}
			Require(before.Equals(direction.GetValue(null, null)), "direction");
			if (Type.GetTypeFromProgID("MODI.Document") == null) {
				using (var bmp = new Bitmap(512, 512)) {
					try {
						processor.GetMethod("OcrBitmap", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { bmp, options });
						throw new Exception("missing MODI");
					}
					catch (TargetInvocationException ex) {
						Require(ex.InnerException.StackTrace.Contains("ModiOcr.Ocr"), ex.ToString());
					}
				}
			}
			Require(File.ReadAllText(sentinel) == "other" && File.ReadAllText(options.SaveOcredImagePath) == "keep", "sentinels");
			Require(Directory.GetFileSystemEntries(temp).Length == 1, "leftovers");
			Console.WriteLine("OCR workspace isolation, cleanup, direction and sentinel checks passed");
			return 0;
		}
		catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}
