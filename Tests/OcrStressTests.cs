using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml.Linq;
using iTextSharp.text.pdf;
using PDFPatcher;
using PDFPatcher.Common;

// 同批多份单页 PDF；按正式目标出现时间测每份提交间隔，包括首份的整批预检。
class OcrStressTests {
	const BindingFlags Static=BindingFlags.Static|BindingFlags.NonPublic;
	static Assembly App=typeof(OcrOptions).Assembly;
	static Type Worker=App.GetType("PDFPatcher.Processor.Worker");
	static Type Engine=App.GetType("PDFPatcher.Services.Ocr.OcrEngine");
	static Process Host=Process.GetCurrentProcess();
	static int Count;
	static string[] Sources;
	static long[] Export,Import;
	static long[] Peak,ChildPeak,Total;
	static int[] Handles,ChildHandles;
	static int Index;
	static volatile bool Done;
	static Exception MonitorFailure;
	[System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
	static extern bool QueryFullProcessImageName(IntPtr process,int flags,System.Text.StringBuilder name,ref int length);

	static void Observe() {
		try {
			string python=Path.GetFullPath(@"OCR\RapidOCR\1\runtime\python.exe");
			Process child=null;
			try {
				int tick=0;
				while(!Done) {
					int i=Math.Min(Volatile.Read(ref Index),Count-1);
					Host.Refresh();
					long memory=Host.WorkingSet64;
					Peak[i]=Math.Max(Peak[i],memory);
					Handles[i]=Math.Max(Handles[i],Host.HandleCount);
					if(child==null && tick++%10==0) {
						foreach(var p in Process.GetProcessesByName("python")) {
							try {
								int length=1024;
								var name=new System.Text.StringBuilder(length);
								if(QueryFullProcessImageName(p.Handle,0,name,ref length) && String.Equals(name.ToString(),python,StringComparison.OrdinalIgnoreCase)) { child=p; break; }
							}
							catch(System.ComponentModel.Win32Exception) {}
							catch(InvalidOperationException) {}
							finally { if(child!=p) p.Dispose(); }
						}
					}
					if(child!=null && !child.HasExited) {
						try {
							child.Refresh();
							long size=child.WorkingSet64;
							ChildPeak[i]=Math.Max(ChildPeak[i],size);
							ChildHandles[i]=Math.Max(ChildHandles[i],child.HandleCount);
							memory+=size;
						}
						catch(InvalidOperationException) {}
					}
					Total[i]=Math.Max(Total[i],memory);
					Thread.Sleep(25);
				}
				if(child!=null && !child.HasExited) throw new Exception("worker still alive");
			}
			finally { if(child!=null) child.Dispose(); }
		}
		catch(Exception ex) {MonitorFailure=ex;}
	}

	static Stopwatch Clock=new Stopwatch();
	static long Previous;
	static long[] Times;
	static void OnMessage<T>(T category,string message) {
		if(category.ToString()!="OutputFile") return;
		long now=Clock.ElapsedMilliseconds;
		Times[Index]=now-Previous;
		Previous=now;
		Interlocked.Increment(ref Index);
	}
	static void Measure(MethodInfo method,object[] args,long[] times) {
		var field=App.GetType("PDFPatcher.Tracker").GetField("MessageObserver",Static);
		var handler=typeof(OcrStressTests).GetMethod("OnMessage",Static).MakeGenericMethod(field.FieldType.GetGenericArguments()[0]);
		field.SetValue(null,Delegate.CreateDelegate(field.FieldType,handler));
		Index=0; Previous=0; Times=times;
		Clock.Restart();
		try {method.Invoke(null,args);}
		finally {field.SetValue(null,null);}
		if(Index!=Count) throw new Exception("missing commits "+Index);
		times[Count-1]+=Clock.ElapsedMilliseconds-Previous;
	}

	static void Batch(int batch, StreamWriter log) {
		var folder=Directory.CreateDirectory("batch"+batch).FullName;
		var target=Directory.CreateDirectory(Path.Combine(folder,"out")).FullName;
		var xml=Path.Combine(folder,"1.xml");
		Export=new long[Count];Import=new long[Count];Peak=new long[Count];ChildPeak=new long[Count];Total=new long[Count];
		Handles=new int[Count];ChildHandles=new int[Count];
		Index=0;Done=false;
		var monitor=new Thread(Observe);
		monitor.Start();
		try {
			Measure(Worker.GetMethod("Ocr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(OcrOptions),typeof(bool),Engine},null),
				new object[]{Sources,xml,new OcrOptions { OutputOriginalOcrResult=true, PreserveColor=true },true,Enum.Parse(Engine,"Rapid")},Export);
			Measure(Worker.GetMethod("ImportOcr",Static,null,new Type[]{typeof(string[]),typeof(string),typeof(string),typeof(bool)},null),
				new object[]{Sources,xml,target,true},Import);
		}
		finally {Done=true;monitor.Join();}
		if(MonitorFailure!=null)throw MonitorFailure;
		if(ChildPeak.Max()==0)throw new Exception("worker memory unavailable");
		for(int i=0;i<Count;i++) {
			var file=Path.GetFileName(Sources[i]);
			var lines=XElement.Load(Path.Combine(folder,Path.ChangeExtension(file,".xml"))).Descendants("内容").Count();
			using(var pdf=new PdfReader(Path.Combine(target,file))) {
				if(lines==0 || pdf.NumberOfPages!=1 || pdf.IsRebuilt())throw new Exception("output "+file);
			}
			log.WriteLine(String.Join(",",batch,i+1,Export[i],Import[i],Export[i]+Import[i],lines,Peak[i],ChildPeak[i],Total[i],Handles[i],ChildHandles[i]));
		}
		log.Flush();
		Console.WriteLine("batch {0} export={1}ms import={2}ms host={3} child={4} combined={5}",batch,Export.Sum(),Import.Sum(),Peak.Max(),ChildPeak.Max(),Total.Max());
	}

	[STAThread]
	static int Main(string[] args) {
		Console.OutputEncoding=System.Text.Encoding.UTF8;
		try {
			Dialogs.Current=new OcrWritebackTests();
			Count=Int32.Parse(args[1]);
			var image=iTextSharp.text.Image.GetInstance(args[0]);
			if(image.Width!=2480 || image.Height!=3508)throw new Exception("expected A4 300 dpi");
			var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(595.2f,841.92f));
			var writer=PdfWriter.GetInstance(doc,File.Create("base.pdf"));
			doc.Open();
			writer.DirectContent.AddImage(image,595.2f,0,0,841.92f,0,0);
			doc.Close();
			Sources=Enumerable.Range(1,Count).Select(i=>Path.GetFullPath(i+".pdf")).ToArray();
			foreach(var source in Sources)File.Copy("base.pdf",source);
			using(var log=new StreamWriter(File.Open(args[2],FileMode.CreateNew))) {
				log.WriteLine("batch,page,export_ms,import_ms,total_ms,lines,host_bytes,worker_bytes,combined_bytes,host_handles,worker_handles");
				for(int i=1;i<=3;i++) Batch(i,log);
			}
			return 0;
		}
		catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
	}
}
