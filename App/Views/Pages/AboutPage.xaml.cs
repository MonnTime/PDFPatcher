using System;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Documents;
using PDFPatcher.Common;
using PDFPatcher.Views.Dialogs;

namespace PDFPatcher.Views.Pages;

public partial class AboutPage : UserControl
{
	internal AboutPage(Action check) {
		InitializeComponent();
		var assembly = typeof(App).Assembly;
		_Product.Text = $"{Constants.AppName}  {ProductInfo.Version}";
		_Author.Text = $"{assembly.GetCustomAttribute<AssemblyCopyrightAttribute>().Copyright}　作者电邮：{assembly.GetCustomAttribute<AssemblyCompanyAttribute>().Company}";
		_CheckUpdate.Click += (_, _) => check();
		Link(_Links, "程序主页", Constants.AppHomePage);
		Link(_Links, "GitHub 源码", Constants.AppRepository);
		Link(_Links, "Gitee 源码", Constants.AppRepository2);
		Link(_Credits, "iTextSharp", "http://itextsharp.sourceforge.net");
		Link(_Credits, "MuPDF", "http://mupdf.com");
		Link(_Credits, "FreeImage", "http://freeimage.sourceforge.net");
		Link(_Credits, "JBIG2 解码 · Artifex", "http://artifex.com/");
		Link(_Credits, "JBIG2 编码 · Adam Langley", "https://github.com/agl/jbig2enc");
		Link(_Credits, "ObjectListView · Phillip Piper", "http://objectlistview.sourceforge.net");
		Link(_Credits, "HTML Renderer · ArthurHub", "https://github.com/ArthurHub/HTML-Renderer");
		Link(_Credits, "标签页 · The Man from U.N.C.L.E.", "https://www.codeproject.com/Articles/91387/Painting-Your-Own-Tabs-Second-Edition-2");
		Link(_Credits, "图标 · Yusuke Kamiyamane", "http://p.yusukekamiyamane.com");
		Link(_Credits, "Cyotek ImageBox", "http://www.cyotek.com/");
		Link(_Credits, "图像量化 · 武筱林", "http://www.ece.mcmaster.ca/~xwu/cq.c");
		Link(_Credits, "ModernWpf", "https://github.com/Kinnara/ModernWpf");
	}

	static void Link(TextBlock text, string label, string url) {
		var link = new Hyperlink(new Run(label)) { ToolTip = url };
		link.Click += (_, _) => UpdateDialog.Open(url);
		text.Inlines.Add(link);
		text.Inlines.Add("　");
	}
}
