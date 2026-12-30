using System;
using System.Collections;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

class OcrProtocolTests {
	static Assembly App = typeof(PDFPatcher.OcrOptions).Assembly;
	static Type Session = App.GetType("PDFPatcher.Services.Ocr.RapidOcrSession",true);
	static Type Protocol = App.GetType("PDFPatcher.Services.Ocr.OcrProtocol",true);
	const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
	const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
	static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
	static void Reject(Action action) {
		try { action(); }
		catch (TargetInvocationException ex) {
			if (ex.InnerException is IOException || ex.InnerException is InvalidDataException ||
				ex.InnerException is DecoderFallbackException || ex.InnerException is OperationCanceledException) return;
			throw;
		}
		throw new Exception("invalid response accepted");
	}
	static object Read(byte[] data) {
		return Protocol.GetMethod("Receive",Static).Invoke(null,new object[]{new MemoryStream(data),"J",1,"result"});
	}
	static IList Parse(string text) {
		var data = Encoding.UTF8.GetBytes(text);
		var stream = new MemoryStream();
		var w = new BinaryWriter(stream);
		w.Write(data.Length); w.Write(0); w.Write(data);
		var header = Read(stream.ToArray());
		return (IList)Protocol.GetMethod("Lines",Static).Invoke(null,new object[]{header,100,50});
	}
	static void Faults() {
		const string Good = "{\"v\":1,\"job\":\"J\",\"id\":1,\"type\":\"result\",\"width\":100,\"height\":50,\"status\":\"ok\",\"lines\":[{\"text\":\"中 1\",\"quad\":[1,2,50,2,50,24,1,24],\"direction\":\"horizontal\",\"score\":0.9}]}";
		Require(Parse(Good).Count==1,"valid response");
		foreach(var bad in new[]{Good.Replace("\"J\"","\"X\""),Good.Replace("\"id\":1","\"id\":2"),Good.Replace("\"v\":1","\"v\":2"),
			Good.Replace("0.9","1.1"),Good.Replace("中 1","  "),Good.Replace("50,24","150,24"),Good.Replace("1,2,50,2","1,2,1,2"),
			Good.Replace("horizontal","vertical"),Good.Replace("100","200"),Good.Replace("ok","empty"),Good+Good})
			Reject(delegate { Parse(bad); });
		foreach (var frame in new[]{new byte[]{},new byte[]{1,0,0},new byte[]{1,0,0,0,0,0,0,0},new byte[]{1,0,0,0,0,0,0,0,255},
			new byte[]{1,0,128,0,0,0,0,0},new byte[]{1,0,0,0,1,0,0,0,1}})
			Reject(delegate { Read(frame); });
		Reject(delegate { Protocol.GetMethod("CheckSize",Static).Invoke(null,new object[]{5000,5000}); });
		Console.WriteLine("PASS protocol frame and line validation");
	}
	static byte[] Image(bool blank) {
		using(var bmp = new Bitmap(1400,360))
		using(var g = Graphics.FromImage(bmp))
		using(var font = new Font("Microsoft YaHei",48,GraphicsUnit.Pixel))
		using(var stream = new MemoryStream()) {
			g.Clear(Color.White);
			if (!blank) g.DrawString("简体中文测试 2026",font,Brushes.Black,60,60);
			bmp.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
			return stream.ToArray();
		}
	}
	static IList Recognize(IDisposable session, byte[] data) {
		return (IList)Session.GetMethod("Recognize",Instance).Invoke(session,new object[]{data,1400,360,2052});
	}
	static IDisposable Start() { return (IDisposable)Activator.CreateInstance(Session,true); }
	static int Id(IDisposable s) { return (int)Session.GetProperty("ProcessId",Instance).GetValue(s,null); }
	// 仅测试宿主替换进程句柄；产品没有跳过包校验的启动参数。
	static void Fake(string mode) {
		var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,mode) {
			UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true
		};
		var session = (IDisposable)FormatterServices.GetUninitializedObject(Session);
		Session.GetField("_Job",Instance).SetValue(session,"J");
		Session.GetField("_WriteLock",Instance).SetValue(session,new object());
		Session.GetField("_Workspace",Instance).SetValue(session,Activator.CreateInstance(App.GetType("PDFPatcher.Services.Ocr.OcrWorkspace"),true));
		using (var child=Process.Start(start))
		using (var observer=Process.GetProcessById(child.Id)) {
			Session.GetField("_Child",Instance).SetValue(session,child);
			var clock=Stopwatch.StartNew();
			using (session) {
				try {
					Session.GetMethod("Exchange",Instance).Invoke(session,new object[]{"hello","ready",mode=="hang"?200:5000,null,0,0,0});
					throw new Exception("fake response accepted");
				}
				catch(TargetInvocationException ex) {
					if(mode=="hang") Require(ex.InnerException is TimeoutException,ex.ToString());
					else Require(ex.InnerException is IOException || ex.InnerException is InvalidDataException,ex.ToString());
				}
			}
			Require(observer.HasExited && clock.ElapsedMilliseconds<5000,"fake process cleanup");
		}
	}
	static void Real() {
		string root=Path.GetFullPath(@"OCR\RapidOCR\1");
		var worker=Path.Combine(root,"worker.py");
		var original=File.ReadAllBytes(worker);
		File.Delete(worker);
		Reject(delegate { Start(); });
		File.WriteAllText(worker,"invalid");
		Reject(delegate { Start(); });
		File.WriteAllBytes(worker,original);
		var extra=Path.Combine(root,"extra.py");
		File.WriteAllText(extra,"invalid");
		Reject(delegate { Start(); });
		File.Delete(extra);
		var data=Image(false);
		var clock=Stopwatch.StartNew();
		using(var session=Start()) {
			Console.WriteLine("ready {0}ms",clock.ElapsedMilliseconds);
			int pid=Id(session);
			var lines=Recognize(session,data);
			Require(lines.Count==1,"line count");
			string text=(string)lines[0].GetType().GetProperty("Text").GetValue(lines[0],null);
			Console.WriteLine(text);
			Require(text.Replace(" ","")=="简体中文测试2026","text mismatch");
			Require(Recognize(session,Image(true)).Count==0 && Id(session)==pid,"empty/reuse");
			using(var child=Process.GetProcessById(pid)) {
				child.Kill();
				child.WaitForExit();
				Reject(delegate { Recognize(session,data); });
			}
		}
		using(var session=Start())
		using(var child=Process.GetProcessById(Id(session))) {
			var abort=App.GetType("PDFPatcher.AppContext").GetProperty("Abort");
			var timer=Stopwatch.StartNew();
			using(var signal=new Timer(delegate { abort.SetValue(null,true,null); },null,5,Timeout.Infinite)) {
				Reject(delegate { Recognize(session,data); });
			}
			abort.SetValue(null,false,null);
			Require(child.HasExited && timer.ElapsedMilliseconds<5000,"cancel cleanup");
			Console.WriteLine("cancel {0}ms",timer.ElapsedMilliseconds);
		}
		using(var session=Start()) {
			Require(Recognize(session,data).Count==1,"retry");
			using(var child=Process.GetProcessById(Id(session))) {
				Require(child.Handle != IntPtr.Zero,"process handle");
				session.Dispose();
				Require(child.HasExited && child.ExitCode==0,"shutdown");
			}
		}
		Console.WriteLine("PASS real engine, integrity checks, crash, cancellation, retry and shutdown");
	}
	static int Main(string[] args) {
		if(args.Length>0 && args[0]!="real") {
			var r=new BinaryReader(Console.OpenStandardInput());
			var len=r.ReadInt32();
			r.ReadInt32();
			r.ReadBytes(len);
			if(args[0]=="hang") Thread.Sleep(15000);
			else {
				var w=new BinaryWriter(Console.OpenStandardOutput());
				w.Write(args[0]=="oversize"?Int32.MaxValue:500);
				w.Write(0);
				w.Flush();
			}
			return 0;
		}
		Console.OutputEncoding=Encoding.UTF8;
		try {
			Faults();
			foreach (var mode in new[]{"hang","oversize","truncated"}) Fake(mode);
			Console.WriteLine("PASS fake child timeout, oversize and truncated response cleanup");
			if(args.Length>0) Real();
			else Reject(delegate { Start(); });
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}
