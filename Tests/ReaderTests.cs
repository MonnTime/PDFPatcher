using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using D = System.Drawing;

class ReaderTests : ExtractPageTests {
	static readonly Type Reader = typeof(PDFPatcher.App).Assembly.GetType("PDFPatcher.Views.Editor.ViewerControl",true);
	static UserControl view;
	static Window window;
	static double dpi;
	[DllImport("user32.dll")] static extern int GetGuiResources(IntPtr h, int kind);
	static object Get(string name) { return Reader.GetProperty(name,Instance).GetValue(view,null); }
	static void Set(string name, object value) { Reader.GetProperty(name,Instance).SetValue(view,value,null); }
	static object Field(object obj, string name) { return obj.GetType().GetField(name,Instance).GetValue(obj); }
	static object Call(string name,params object[] args) {
		return Reader.InvokeMember(name,Instance|BindingFlags.InvokeMethod,null,view,args);
	}
	static void Pump() {
		var frame=new DispatcherFrame();
		view.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate { frame.Continue=false; }));
		Dispatcher.PushFrame(frame);
	}
	static Image Ready(int n) {
		var timer=Stopwatch.StartNew();
		do {
			Pump();
			var item=((IDictionary)Field(view,"_frames"))[n];
			if(item is TextBlock) throw new Exception(((TextBlock)item).Text);
			if(item is Image) {
				Require((int)Get("CurrentPageNumber")==n,"expected "+n+" actual "+Get("CurrentPageNumber"));
				return (Image)item;
			}
			System.Threading.Thread.Sleep(4);
		} while(timer.ElapsedMilliseconds<8000);
		throw new Exception("frame timeout "+n+" current="+Get("CurrentPageNumber")+" "+Get("ContentDirection")+" "+Get("LiteralZoom"));
	}
	static void Open(string path) {
		Set("Document",MuPDF.Document.Open(path));
		Ready(1);
	}
	static void Start() {
		view=(UserControl)Activator.CreateInstance(Reader);
		window=new Window { Content=view, Width=540, Height=520 };
		window.Show();
		Pump();
		dpi=VisualTreeHelper.GetDpi(view).DpiScaleX;
	}
	static void CloseReader() {
		((IDisposable)view).Dispose();
		window.Close();
		Pump();
		Require(Get("Document")==null && ((IDictionary)Field(view,"_frames")).Count==0,"close");
		view=null;
		window=null;
	}
	static object Check(int n,int w,int h,int percent,int fraction) {
		var o=(D.Point)Call("GetVirtualImageOffset",n);
		double z=percent*0.01*96*dpi/72;
		int x=o.X+(int)(w*z*fraction/4),y=o.Y+(int)(h*z*fraction/4);
		var pos=Call("TransposeVirtualImageToPagePosition",x,y);
		var q=(D.Point)Call("TransposePageToVirtualImage",pos);
		Require((int)Field(pos,"Page")==n && (bool)Field(pos,"IsInPage")
			&& Math.Abs((float)Field(pos,"PageX")-(x-o.X)/z)<0.01
			&& Math.Abs((float)Field(pos,"PageY")-(h-(y-o.Y)/z))<0.01
			&& Math.Abs(q.X-x)<=1 && Math.Abs(q.Y-y)<=1,"position "+n+" "+percent+" "+q);
		var client=(D.Point)Call("TransposeVirtualImageToClient",(float)x,(float)y);
		Require((D.Point)Call("PointToImage",client)==q,"client");
		return pos;
	}
	static void Layout(string path) {
		Open(path);
		using(var pdf=new PdfReader(path)) {
			Require(SimpleBookmark.GetBookmark(pdf).Count==3,"outlines");
			foreach(var cmd in new[]{"_ScrollVertical","_ScrollHorizontalLeftToRight","_ScrollHorizontal"}) {
				Call("ExecuteCommand",cmd);
				foreach(int percent in new[]{50,125,150,200}) {
					Set("LiteralZoom",percent+"%");
					foreach(int n in new[]{1,4,12}) {
						Set("CurrentPageNumber",n);
						var image=Ready(n);
						var source=(BitmapSource)image.Source;
						var size=pdf.GetPageSize(n);
						for(int i=1;i<=3;i++) Check(n,(int)size.Width,(int)size.Height,percent,i);
						Require(source.IsFrozen && Math.Abs(image.ActualWidth*dpi-source.PixelWidth)<1
							&& Math.Abs(image.ActualHeight*dpi-source.PixelHeight)<1
							&& Math.Abs(source.PixelWidth-size.Width*percent*0.01*96*dpi/72)<=1,"physical pixels");
						if(percent==150 && n==4) {
							var frame=new FormatConvertedBitmap(source,PixelFormats.Bgr24,null,0);
							byte[] row=new byte[frame.PixelWidth*3];
							int dark=0;
							for(int y=0;y<frame.PixelHeight/4;y++) {
								frame.CopyPixels(new Int32Rect(0,y,frame.PixelWidth,1),row,row.Length,0);
								for(int x=0;x<row.Length;x+=3) if(row[x]<50) dark++;
							}
							Require(dark>50,"150% text");
							Console.WriteLine(cmd+" 150% "+source.PixelWidth+"x"+source.PixelHeight+" dark="+dark);
							var pos=Check(n,(int)size.Width,(int)size.Height,percent,2);
							Call("ScrollToPosition",pos);
							Pump();
							var edge=Call("GetCurrentScrollPosition");
							Require((int)Field(edge,"Page")==n && Math.Abs((float)Field(edge,"PageY")-(float)Field(pos,"PageY"))<1
								&& Math.Abs((float)Field(edge,"PageX")-(float)Field(pos,"PageX"))<1,"bookmark");
						}
					}
				}
			}
		}
		Console.WriteLine("PASS 108 positions, 36 frames, dpi="+dpi);
		if (dpi<=1.5) {
			Set("LiteralZoom","400%");
			var large=(BitmapSource)Ready(12).Source;
			Console.WriteLine("PASS 400% "+large.PixelWidth+"x"+large.PixelHeight);
		}
	}
	static void Selection() {
		Call("ExecuteCommand","_ScrollVertical");
		Set("CurrentPageNumber",4);
		Set("LiteralZoom","125%");
		Ready(4);
		var o=(D.Point)Call("GetVirtualImageOffset",4);
		Set("SelectionRegion",new D.RectangleF(o.X,o.Y,340,210));
		var s=Call("GetSelection");
		var region=Call("GetSelectionPageRegion");
		var lines=(IList)Call("FindTextLines",region);
		Require(lines!=null && lines.Count>0,"native text");
		using(var b=(D.Bitmap)s.GetType().GetMethod("GetSelectedBitmap").Invoke(s,null)) {
			Require(b.Width==340 && b.Height==210,"crop");
		}
		var bmp=(D.Bitmap)Call("GetPageImage",4);
		bmp.Save("page.png",D.Imaging.ImageFormat.Png);
		using(var b=new D.Bitmap("page.png")) Require(b.Width==bmp.Width && b.Height==bmp.Height,"output");
		Set("LiteralZoom","150%");
		Ready(4);
		Require((int)Field(Call("GetSelection"),"Page")==4 && Math.Abs(((D.RectangleF)Get("SelectionRegion")).Width-408)<=1,"selection zoom");
		Call("ExecuteCommand","_ScrollHorizontal");
		Ready(4);
		Require((int)Field(Call("GetSelection"),"Page")==4,"selection RTL");
		Call("ExecuteCommand","_ScrollVertical");
		Ready(4);
		Set("GrayScale",true);
		Set("ShowTextBorders",true);
		Set("InvertColor",true);
		Ready(4);
		Require(((D.Bitmap)Call("GetPageImage",4)).GetPixel(1,1).R<10,"invert");
		Set("GrayScale",false);
		Set("InvertColor",false);
		Set("TintColor",D.Color.FromArgb(204,255,204));
		Ready(4);
		var c=((D.Bitmap)Call("GetPageImage",4)).GetPixel(1,1);
		Require(c.G>c.R,"tint");
		Set("TintColor",D.Color.Transparent);
		Set("ShowTextBorders",false);
		Set("FullPageScroll",true);
		view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(view),0,Key.PageDown) { RoutedEvent=Keyboard.PreviewKeyDownEvent });
		Ready(5);
		Require(!(bool)Get("CanOcr") && ((IList)Call("OcrPage",5,true)).Count==0,"no MODI");
		Console.WriteLine("PASS selection, native text, PNG, grayscale, text borders, invert, tint, PageDown, no MODI");
	}
	static string Rotated() {
		var file=Path.GetFullPath("crop.pdf");
		var doc=new iTextSharp.text.Document(new iTextSharp.text.Rectangle(400,600));
		var writer=PdfWriter.GetInstance(doc,File.Create("base.pdf"));
		doc.Open();
		for(int i=0;i<4;i++) {
			doc.NewPage();
			writer.DirectContent.Rectangle(90,140,20,20);
			writer.DirectContent.Fill();
		}
		doc.Close();
		using(var pdf=new PdfReader("base.pdf"))
		using(var stamp=new PdfStamper(pdf,File.Create(file))) {
			for(int i=1;i<=4;i++) {
				pdf.GetPageN(i).Put(PdfName.ROTATE,new PdfNumber((i-1)*90));
				pdf.GetPageN(i).Put(PdfName.CROPBOX,new PdfRectangle(40,50,360,550));
			}
		}
		return file;
	}
	static void Rotation() {
		Open(Rotated());
		Set("LiteralZoom","150%");
		int[] xs={60,100,260,400},ys={400,60,100,260};
		for(int i=0;i<4;i++) {
			Set("CurrentPageNumber",i+1);
			Ready(i+1);
			int w=i%2==0?320:500, h=820-w;
			Check(i+1,w,h,150,2);
			var b=(D.Bitmap)Call("GetPageImage",i+1);
			int x=(int)(xs[i]*dpi*2),y=(int)(ys[i]*dpi*2);
			Require(b.GetPixel(x,y).R<10 && b.GetPixel(5,5).R>240,"rotated mark "+i);
		}
		Console.WriteLine("PASS crop and 0/90/180/270 markers");
	}
	static void AnnotationsAndReplace(string b) {
		string file=Sample("form.pdf","forms",3);
		string before=Hash(file);
		Open(file);
		Set("LiteralZoom","100%");
		Ready(1);
		var bmp=(D.Bitmap)Call("GetPageImage",1);
		string shown=Pixels(bmp);
		Set("HideAnnotations",true);
		Ready(1);
		Require(Pixels((D.Bitmap)Call("GetPageImage",1))!=shown,"annotation visible");
		Set("HideAnnotations",false);
		bool failed=false;
		try { Call("ReplaceFile",new Action(delegate { throw new IOException("refused"); })); }
		catch(TargetInvocationException ex) { failed=ex.InnerException is IOException; }
		Ready(1);
		Require(failed && Hash(file)==before && Pixels((D.Bitmap)Call("GetPageImage",1))==shown,"reopen on failure");
		Call("ReplaceFile",new Action(delegate { File.Copy(b,"new.pdf"); File.Replace("new.pdf",file,null); }));
		Ready(1);
		Require((int)Get("TotalPageCount")==2 && Hash(file)==Hash(b),"reopen on success");
		Call("GetPageImage",1);
		Set("Document",null);
		Call("Invalidate");
		Pump();
		Require(((IDictionary)Field(view,"_frames")).Count==0,"detach after cached image");
		Console.WriteLine("PASS annotations, failed commit/reopen, replace 3->2");
	}
	static string Pixels(D.Bitmap bitmap) {
		using(var stream=new MemoryStream()) {
			bitmap.Save(stream,D.Imaging.ImageFormat.Png);
			using(var sha=System.Security.Cryptography.SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
		}
	}
	static int Gdi() {
		GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
		using(var p=Process.GetCurrentProcess()) {
			int count=GetGuiResources(p.Handle,0);
			Console.WriteLine("GDI="+count+" private MiB="+p.PrivateMemorySize64/1048576);
			return count;
		}
	}
	[STAThread] static int Main() {
		try {
			var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
			string a=Sample("A.pdf","A",12), b=Sample("B.pdf","B",2);
			string ha=Hash(a),hb=Hash(b);
			Start();
			Layout(a);
			Selection();
			Rotation();
			AnnotationsAndReplace(b);
			CloseReader();
			int initial=Gdi();
			for(int i=1;i<=20;i++) {
				Start();
				Open(a);
				Set("LiteralZoom","125%");
				Set("CurrentPageNumber",4);
				Ready(4);
				for(int j=1;j<=12;j++) {
					Set("LiteralZoom",j%2==0?"200%":"50%");
					Set("CurrentPageNumber",j);
				}
				Pump();
				Open(b);
				Require((int)Get("TotalPageCount")==2 && ((D.RectangleF)Get("SelectionRegion")).IsEmpty,"switch");
				Set("CurrentPageNumber",2);
				Pump();
				CloseReader();
				if(i%5==0) Require(Gdi()<=initial+10,"GDI growth");
			}
			Require(Hash(a)==ha && Hash(b)==hb,"input");
			Console.WriteLine("PASS 20 cycles");
			app.Shutdown();
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
	}
}
