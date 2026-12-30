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

	[STAThread]
	static int Main() {
		try {
			var temp = Directory.CreateDirectory(Path.GetFullPath("测试 临时")).FullName;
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
			var b = (string)create.Invoke(second, null);
			Require(Path.GetDirectoryName(a) != Path.GetDirectoryName(b), "separate folders");
			File.WriteAllText(a, "a");
			File.WriteAllText(b, "b");
			var foreign = Path.Combine(Path.GetDirectoryName(a), "ocr-foreign.tif");
			File.WriteAllText(foreign, "foreign");
			first.Dispose();
			Require(!File.Exists(a) && File.ReadAllText(b) == "b" && File.ReadAllText(foreign) == "foreign", "ownership");
			File.Delete(foreign);
			Directory.Delete(Path.GetDirectoryName(a));
			second.Dispose();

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
