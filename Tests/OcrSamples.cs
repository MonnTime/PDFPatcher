using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;

class OcrSamples {
	static void Draw(string folder,string name,string[] rows) {
		bool a4=name=="a4";
		using(var bmp=new Bitmap(a4?2480:1400,a4?3508:360,PixelFormat.Format32bppArgb)) {
			bmp.SetResolution(a4?300:96,a4?300:96);
			using(var g=Graphics.FromImage(bmp))
			using(var font=new Font("Microsoft YaHei",44,FontStyle.Regular,GraphicsUnit.Pixel)) {
				g.Clear(Color.White);
				g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
				if(name=="tilt") {
					g.TranslateTransform(bmp.Width/2,bmp.Height/2);
					g.RotateTransform(5);
					g.TranslateTransform(-bmp.Width/2,-bmp.Height/2);
				}
				for(int i=0;i<rows.Length;i++) g.DrawString(rows[i],font,Brushes.Black,60,60+90*i);
			}
			if(name=="turn")bmp.RotateFlip(RotateFlipType.Rotate90FlipNone);
			bmp.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
			File.WriteAllText(Path.Combine(folder,name+".gt.txt"),String.Join("\n",rows));
		}
	}
	static void Main(string[] args) {
		string folder=Directory.CreateDirectory(Path.Combine(args[0],"line")).FullName;
		var mix=new[]{"第 12 页 PDF Patcher 版本 2.0","日期 2026-12-30 金额 1,234.56 元","订单号 AB-2026-0189 合计 99.80 元"};
		Draw(folder,"zh",new[]{"第一章 文字识别与书签编辑","第二节 扫描文件的图像处理","简体中文测试 日期和金额"});
		Draw(folder,"en",new[]{"Chapter 1 Text recognition","The quick brown fox jumps over the lazy dog.","Invoice No. AB-2026-0189"});
		foreach(string name in new[]{"mix","tilt","turn"})Draw(folder,name,mix);
		Draw(folder,"blank",new string[0]);
		Draw(folder,"a4",Enumerable.Range(0,36).Select(i=>mix[i%3]).ToArray());
	}
}
