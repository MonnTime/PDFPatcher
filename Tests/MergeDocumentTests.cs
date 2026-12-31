using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using iTextSharp.text.pdf;
using PDFPatcher.Common;
using PDFPatcher.Views.Pages;
using PDFPatcher.Views.Controls;
using PDFPatcher.Model;

class MergeDocumentTests : ExtractPageTests, IDialogService
{
	static string Mode;
	static bool Asked;
	bool IDialogService.ConfirmYesNo(string message) { return true; }
	bool? IDialogService.ConfirmYesNoCancel(string message) {
		if(message.StartsWith("是否覆盖目标文件？"))return base.ConfirmYesNoCancel(message);
		Require(message.Contains("任务尚未结束"),message);
		Asked=true;
		return Mode=="wait";
	}
	static MergerPage _Page;
	static DataGrid Grid { get { return (DataGrid)_Page.FindName("_Files"); } }
	static SourceItem Root { get { return (SourceItem)_Page.DataContext.GetType().GetProperty("Root",Instance).GetValue(_Page.DataContext,null); } }
	static void Command(string command, params string[] files) {
		_Page.GetType().GetMethod("ExecuteCommand",Instance).Invoke(_Page,new object[]{command,files});
	}
	static void Wait() {
		var deadline = DateTime.UtcNow.AddSeconds(15);
		do {
			Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
			Require(DateTime.UtcNow < deadline, "Add timeout");
		} while (!_Page.IsEnabled);
	}
	static SourceItem Item(string file) {
		return (SourceItem)typeof(SourceItem).GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static,
			null, new[] { typeof(string) }, null).Invoke(null, new object[] { Path.GetFullPath(file) });
	}
	static void SetItems(params SourceItem[] items) {
		var root = Root;
		root.Items.Clear();
		root.Items.AddRange(items);
		_Page.GetType().GetMethod("Refresh",Instance).Invoke(_Page,new object[]{new SourceItem[0]});
	}
	static string Merge(string name, string target, bool individual = false, bool error = false, int reply = 0, string info = "") {
		((CheckBox)_Page.FindName("_Individual")).IsChecked = individual;
		((ComboBox)_Page.FindName("_Info")).Text = info;
		((FilePickerBox)_Page.FindName("_Target")).Text = target;
		var log = Execute(name, error, reply, delegate { ((Button)_Page.FindName("_Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); });
		var expected = error ? (name=="partial" ? "部分失败" : "失败") : reply == 2 || name == "cancel writing" ? "已取消" : reply == 7 ? "全部跳过" : "成功";
		var status = ((TextBlock)Application.Current.MainWindow.FindName("_StatusText")).Text;
		Require(status.StartsWith(expected + "：") && log.Contains(status), name + ": " + status);
		return log;
	}
	static void Verify(string target, params string[] sources) {
		using (var pdf = new PdfReader(target)) {
			int index = 0;
			foreach (var file in sources) {
				using (var input = new PdfReader(file)) {
					for (int i = 1; i <= input.NumberOfPages; i++) {
						Require(input.GetPageContent(i).SequenceEqual(pdf.GetPageContent(++index)), target + " page " + index);
					}
				}
			}
			Require(index == pdf.NumberOfPages && !pdf.IsRebuilt(), target);
		}
	}
	static void CheckCrop(string file,int page,int left,int top,int right,int bottom,bool jpeg) {
		using(var pdf=new PdfReader(file)) {
			var images=pdf.GetPageResources(page).GetAsDict(PdfName.XOBJECT);
			var stream=(PRStream)images.GetAsStream(images.Keys.Single());
			int width=128-left-right,height=128-top-bottom;
			Require(stream.GetAsNumber(PdfName.WIDTH).IntValue==width && stream.GetAsNumber(PdfName.HEIGHT).IntValue==height,file+" dimensions");
			Require((jpeg?PdfName.DCTDECODE:PdfName.FLATEDECODE).Equals(stream.Get(PdfName.FILTER)),file+" encoding");
			if(jpeg)return;
			var pixels=PdfReader.GetStreamBytes(stream);
			Require(pixels.Length==width*height*3,file+" RGB");
			using(var raw=new FreeImageAPI.FreeImageBitmap("pic.jpg"))
			using(var src=raw.ToBitmap())
				for(int y=0;y<height;y++)for(int x=0;x<width;x++) {
					var color=src.GetPixel(left+x,top+y);
					int k=(y*width+x)*3;
					Require(pixels[k]==color.R && pixels[k+1]==color.G && pixels[k+2]==color.B,file+" pixel "+x+","+y+" expected "+color+" got "+pixels[k]);
				}
		}
	}
	static void Test() {
		string a = Sample("A.pdf", "B", 12), b = Sample("B.pdf", "C", 2);
		string ha = Hash(a), hb = Hash(b);
		Command("OpenFile", a, b);
		Wait();
		Merge("A+B into B", b, error: true);
		Merge("implicit extension", "./a", error: true);
		Require(Hash(a) == ha && Hash(b) == hb, "Collision");
		var log = Merge("S04", "out/merged");
		Verify("out/merged.pdf", a, b);
		using(var merged=new PdfReader("out/merged.pdf")) {
			Require(merged.Info["Creator"]=="PDFPatcher "+ProductVersion,"merge Creator");
			CheckProducer(merged);
		}
		Require(log.Contains("成功合并 14 页到：<<" + Path.GetFullPath("out/merged.pdf")), log);
		Merge("individual", "out/ignored.pdf", true);
		Verify("out/A.pdf.pdf", a);
		Verify("out/B.pdf.pdf", b);
		File.Copy(b, "old.pdf");
		Merge("decline", "old.pdf", reply: 7);
		Require(Hash("old.pdf") == hb, "Decline");
		Merge("cancel", "old.pdf", reply: 2);
		Require(Hash("old.pdf") == hb, "Cancel");
		using (File.Open("old.pdf", FileMode.Open, FileAccess.Read, FileShare.None)) {
			Merge("locked", "old.pdf", error: true);
		}
		Require(Hash("old.pdf") == hb, "Locked");
		Merge("overwrite", "old.pdf", reply: 6);
		Verify("old.pdf", a, b);
		var old = Hash("old.pdf");
		Merge("info conflict", "old.pdf", error: true, info: "old.pdf");
		Merge("missing info", "old.pdf", error: true, info: "missing.xml");
		Directory.CreateDirectory("group/sub");
		File.Copy(b, "group/sub/B.pdf");
		var group = Item("group");
		Require(group.HasSubItems && group.Items[0].HasSubItems, "Nested folder");
		SetItems(Item(a), group);
		Merge("nested collision", "group/sub/B.pdf", error: true);
		Require(Hash("group/sub/B.pdf") == hb, "Nested input");
		Merge("folder output", "groups/ignored.pdf", true);
		Verify("groups/group.pdf", b);
		Verify("groups/A.pdf.pdf", a);
		var parent = Item(a);
		parent.Items.Add(Item(b));
		SetItems(parent);
		Merge("child collision", b, error: true);
		Merge("grouped", "grouped.pdf");
		Verify("grouped.pdf", a, b);
		SetItems(Item(a), Item(a));
		Merge("repeated input", "twice.pdf");
		Verify("twice.pdf", a, a);
		Merge("duplicate outputs", "duplicates/unused.pdf", true, true);
		Require(!Directory.Exists("duplicates"), "Duplicate output");
		Directory.CreateDirectory("cross");
		File.Copy(b, "cross/B.pdf.pdf");
		SetItems(Item(a), Item(b), Item("cross/B.pdf.pdf"));
		Merge("later derived collision", "cross/ignored.pdf", true, true);
		Require(!File.Exists("cross/A.pdf.pdf") && Hash("cross/B.pdf.pdf") == hb, "Cross row");
		SetItems(Item(a), Item(b));
		Merge("later cancel", "cross/ignored.pdf", true, reply: 2);
		Verify("cross/A.pdf.pdf", a);
		Require(Hash("cross/B.pdf.pdf") == hb, "Later cancel");
		File.Copy(b, "removed.pdf");
		SetItems(Item(a), Item("removed.pdf"));
		File.Delete("removed.pdf");
		Merge("missing input", "missing/ignored.pdf", true, true);
		Require(!Directory.Exists("missing"), "Missing input");
		File.WriteAllText("bad.png", "invalid");
		SetItems(Item(a), Item("bad.png"));
		Merge("bad second image", "old.pdf", error: true, reply: 6);
		Require(Hash("old.pdf") == old, "Incomplete PDF replaced target");
		File.WriteAllText("bad.xml", "<invalid");
		SetItems(Item(a));
		Merge("invalid info", "old.pdf", error: true, info: "bad.xml");
		Require(Hash("old.pdf") == old, "Invalid info");
		SetItems(Item(Sample("long.pdf", "test", 500)));
		var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(3) };
		bool cancelled = false;
		timer.Tick += delegate {
			if (!Directory.GetDirectories(".", ".pdfpatcher-*").Any(d => File.Exists(Path.Combine(d, "merged.pdf")))) return;
			timer.Stop();
			cancelled = true;
			((Button)Application.Current.MainWindow.FindName("_CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		};
		timer.Start();
		log = Merge("cancel writing", "old.pdf", reply: 6);
		timer.Stop();
		Require(cancelled && log.Contains("已经取消操作") && Hash("old.pdf") == old, "Cancel writing");
		using (var bmp = new System.Drawing.Bitmap(128, 128)) {
			for(int y=0;y<128;y++)for(int x=0;x<128;x++) {
				int v=(x*9+y*17)%256;
				bmp.SetPixel(x,y,System.Drawing.Color.FromArgb(v,x*2,y*2));
			}
			bmp.Save("pic.jpg", System.Drawing.Imaging.ImageFormat.Jpeg);
		}
		var pic = Item("pic.jpg");
		var crop = pic.GetType().GetProperty("Cropping").GetValue(pic, null);
		crop.GetType().GetProperty("Left").SetValue(crop, 16, null);
		pic.Items.Add(Item(b));
		SetItems(pic);
		var hash = Hash("pic.jpg");
		Merge("cropped JPEG", "photo.pdf");
		Require(Hash("pic.jpg") == hash, "JPEG input");
		using (var pdf = new PdfReader("photo.pdf")) {
			Require(pdf.NumberOfPages == 3, "Image child");
			var images = pdf.GetPageResources(1).GetAsDict(PdfName.XOBJECT);
			Require(images.GetAsStream(images.Keys.First()).GetAsNumber(PdfName.WIDTH).IntValue == 112, "JPEG crop");
		}
		CheckCrop("photo.pdf",1,16,0,0,0,true);
		SetItems(pic);
		crop.GetType().GetProperty("Left").SetValue(crop,7,null);
		crop.GetType().GetProperty("Top").SetValue(crop,9,null);
		crop.GetType().GetProperty("Right").SetValue(crop,11,null);
		crop.GetType().GetProperty("Bottom").SetValue(crop,13,null);
		Merge("four edges","edges.pdf");
		CheckCrop("edges.pdf",1,7,9,11,13,false);
		crop.GetType().GetProperty("MinWidth").SetValue(crop,129,null);
		Merge("skip small JPEG","small.pdf");
		CheckCrop("small.pdf",1,0,0,0,0,true);
		crop.GetType().GetProperty("MinWidth").SetValue(crop,128,null);
		crop.GetType().GetProperty("Right").SetValue(crop,120,null);
		crop.GetType().GetProperty("Bottom").SetValue(crop,118,null);
		Merge("one pixel JPEG","pixel.pdf");
		CheckCrop("pixel.pdf",1,7,9,120,118,false);
		crop.GetType().GetProperty("Right").SetValue(crop,121,null);
		Merge("empty JPEG crop","old.pdf",error:true,reply:6);
		Require(Hash("old.pdf")==old && Hash("pic.jpg")==hash && !Directory.GetDirectories(".",".pdfpatcher-*").Any(),"crop failure protection");
		File.Copy("pic.jpg", "0001.jpg");
		var source = Item("photo.pdf");
		source.GetType().GetProperty("ImportImagesOnly").SetValue(source, true, null);
		SetItems(source);
		Merge("images only", "images.pdf");
		Require(Hash("0001.jpg") == hash, "Extraction side effect");
		using (var pdf = new PdfReader("images.pdf")) Require(pdf.NumberOfPages == 1, "Extracted image");
		CheckBookmarkImport();
		CheckPage(a,b);
		Require(Hash("pic.jpg")==hash && !Directory.GetDirectories(".",".pdfpatcher-*").Any(),"JPEG cleanup");
		Require(Hash(a) == ha && Hash(b) == hb, "Original PDFs");
		Console.WriteLine("PASS merge");
	}

	static void Edit(string command,Action<Window> change,bool accept) {
		Exception error=null;
		bool shown=false;
		Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
			var w=Application.Current.MainWindow.OwnedWindows.Cast<Window>().SingleOrDefault(x=>x.IsVisible);
			if(w==null)return;
			shown=true;
			try {
				change(w);
				if(accept) {
					((Button)w.FindName("_Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
					Require(!w.IsVisible,"Accept "+command);
				}
			}
			catch(Exception ex){error=ex;}
			finally{if(w.IsVisible)w.Close();}
		}));
		Command(command);
		if(error!=null)throw error;
		Require(shown,command);
	}
	static void LoadList(string file) {
		_Page.GetType().GetMethod("Load",Instance).Invoke(_Page,new object[]{new[]{Path.GetFullPath(file)},Root,0,true,true,null});
		Wait();
	}
	static PDFPatcher.MergerOptions Options {
		get { return (PDFPatcher.MergerOptions)typeof(SourceItem).Assembly.GetType("PDFPatcher.AppContext").GetProperty("Merger").GetValue(null,null); }
	}
	static void CheckPage(string a,string b) {
		SetItems();
		Command("OpenFile",b,a);
		Wait();
		Require(Root.Items[0].FileName=="A.pdf","sorted");
		Grid.SelectedIndex=1;
		Command("In");
		Require(Root.Items.Count==1 && Grid.Items.Count==2,"indent");
		Command("_CollapseAll");
		Require(Grid.Items.Count==1,"fold");
		Merge("folded","folded.pdf");
		Verify("folded.pdf",a,b);
		Command("_ExpandAll");
		Grid.SelectedIndex=1;
		Command("Out");
		Command("Up");
		Require(Root.Items[0].FileName=="B.pdf","out and up");
		Command("Reverse");
		Grid.SelectedIndex=0;
		var title=Root.Items[0].Bookmark.Title;
		Grid.CurrentCell=new DataGridCellInfo(Grid.Items[0],Grid.Columns[1]);
		Require(Grid.BeginEdit(),"Edit title");
		Grid.UpdateLayout();
		EditLines((TextBox)Grid.Columns[1].GetCellContent(Grid.Items[0]));
		Require(Root.Items[0].Bookmark.Title=="第一行\r\n第二行","merge multiline title");
		Root.Items[0].Bookmark.Title=title;
		Grid.CurrentCell=new DataGridCellInfo(Grid.Items[0],Grid.Columns[2]);
		Require(Grid.BeginEdit(),"Edit page range");
		((TextBox)Grid.Columns[2].GetCellContent(Grid.Items[0])).Text="3-5";
		Require(Grid.CommitEdit(DataGridEditingUnit.Cell,true) && Grid.CommitEdit(DataGridEditingUnit.Row,true)
			&& Root.Items[0].PageCount==3,"Grid range");
		Grid.CurrentCell=new DataGridCellInfo(Grid.Items[0],Grid.Columns[0]);
		Command("_BoldStyleButton");
		Edit("_SetPdfOptions",delegate(Window w) {
			var box=(TextBox)w.FindName("_Range");
			box.Text="13";
			((Button)w.FindName("_Accept")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			Require(w.IsVisible && _Error!=null,"Invalid range");
			_Error=null;
			box.Text="2-4";
		},true);
		Require(Root.Items[0].PageCount==3,"PDF options");
		Edit("_SetPdfOptions",w=>((TextBox)w.FindName("_Range")).Text="10-12",true);
		Require(Root.Items[0].PageCount==3,"Re-edit against full page count");
		Grid.SelectedIndex=1;
		Command("In");
		var type=typeof(SourceItem).Assembly.GetType("PDFPatcher.Services.MergeSourceList");
		var save=type.GetMethod("Save",BindingFlags.NonPublic|BindingFlags.Static);
		Directory.CreateDirectory("saved");
		save.Invoke(null,new object[]{Root.Items,Path.GetFullPath("saved/list.xml"),"",new string[0]});
		SetItems();
		LoadList("saved/list.xml");
		Require(Root.Items.Count==1 && Root.Items[0].Bookmark.IsBold && Root.Items[0].Items.Single().FileName=="B.pdf","list restore");
		Merge("loaded list","loaded.pdf");
		using(var input=new PdfReader(a))
		using(var output=new PdfReader("loaded.pdf")) {
			Require(output.NumberOfPages==5 && input.GetPageContent(10).SequenceEqual(output.GetPageContent(1)),"loaded pages");
		}
		LoadList("bad.xml");
		Require(_Error!=null && Grid.Items.Count==2,"failed list replaced tree");
		_Error=null;
		SetItems();
		Command("OpenFile",Path.GetFullPath("group"));
		Wait();
		Require(Grid.Items.Count==3,"folder recursion");
		Merge("folder via WPF","folder.pdf");
		Verify("folder.pdf",b);
		SetItems(Item(a),Item(b));
		Grid.SelectedIndex=0;
		Command("_InsertEmptyPage");
		Merge("insert blank","blank.pdf");
		using(var blank=new PdfReader("blank.pdf"))
		using(var last=new PdfReader(b)) {
			Require(blank.NumberOfPages==15 && blank.GetPageContent(14).SequenceEqual(last.GetPageContent(1)),"blank order");
		}
		File.WriteAllText("book.txt","#版本=1.0\n#标题=TextTitle\nFirst 1\nSecond 14\n",System.Text.Encoding.UTF8);
		var importer=(PDFPatcher.ImporterOptions)typeof(SourceItem).Assembly.GetType("PDFPatcher.AppContext").GetProperty("Importer").GetValue(null,null);
		importer.ImportBookmarks=true;
		Merge("text info","from-text.pdf",info:"book.txt");
		using(var txt=new PdfReader("from-text.pdf")) {
			Require(txt.Info["Title"]=="TextTitle","text title");
			var first=txt.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST);
			CheckEntry(txt,first,"First",1);
			CheckEntry(txt,first.GetAsDict(PdfName.NEXT),"Second",14);
		}
		importer.ImportBookmarks=false;
		SetItems(Item(a),Item(b));
		Directory.CreateDirectory("partial");
		File.Copy(a,"partial/B.pdf.pdf");
		using(File.Open("partial/B.pdf.pdf",FileMode.Open,FileAccess.Read,FileShare.Read))
			Merge("partial","partial/unused.pdf",true,true,6);
		var total=(ProgressBar)Application.Current.MainWindow.FindName("_TotalProgress");
		Require(total.Value==1 && total.Maximum==2 && Hash("partial/B.pdf.pdf")==Hash(a),"partial count/target");
		Verify("partial/A.pdf.pdf",a);
		Merge("partial retry","partial/unused.pdf",true,false,6);
		Verify("partial/B.pdf.pdf",b);
		File.WriteAllText("empty.txt","#版本=1.0\n#缩进标记=\nChapter 1\n",System.Text.Encoding.UTF8);
		File.WriteAllText("ocr.xml","<PDF信息><识别结果/></PDF信息>");
		var before=Hash("loaded.pdf");
		foreach(var file in new[]{"empty.txt","ocr.xml"})Merge("reject "+file,"loaded.pdf",error:true,info:file);
		Require(Hash("loaded.pdf")==before,"wrong info overwritten");
		SetItems(Item("pic.jpg"),Item("pic.jpg"));
		Grid.SelectAll();
		Edit("_SetCroppingOptions",delegate(Window w) {
			var left=w.FindName("_Left");
			left.GetType().GetProperty("Value").SetValue(left,12d,null);
		},true);
		var crop=Root.Items[0].GetType().GetProperty("Cropping").GetValue(Root.Items[0],null);
		Require((int)crop.GetType().GetProperty("Left").GetValue(crop,null)==12,"crop option");
		Merge("unaligned JPEG","loaded.pdf",reply:6);
		for(int i=1;i<=2;i++)CheckCrop("loaded.pdf",i,12,0,0,0,false);
		Edit("_SetCroppingOptions",delegate(Window w) {
			var left=w.FindName("_Left");
			left.GetType().GetProperty("Value").SetValue(left,16d,null);
		},true);
		Merge("multi crop","crop.pdf");
		using(var pdf=new PdfReader("crop.pdf"))for(int i=1;i<=2;i++) {
			var images=pdf.GetPageResources(i).GetAsDict(PdfName.XOBJECT);
			int width=images.GetAsStream(images.Keys.First()).GetAsNumber(PdfName.WIDTH).IntValue;
			Require(width==112,"crop "+i);
		}
		Edit("_Options",delegate(Window w) {
			var tabs=(TabControl)w.FindName("_Tabs");
			Require(tabs.Items.Count==5,"merge tabs");
			for(int i=0;i<5;i++){tabs.SelectedIndex=i;w.UpdateLayout();}
			var panel=(FrameworkElement)((TabItem)tabs.Items[0]).Content;
			var dpi=panel.FindName("_X");
			dpi.GetType().GetProperty("Value").SetValue(dpi,144d,null);
			((ComboBox)panel.FindName("_Folders")).SelectedIndex=2;
			((PDFPatcher.MergerOptions)panel.DataContext).ExtraEmptyPageForOddPdf=true;
		},true);
		Require(Options.DpiX==144 && Options.ExtraEmptyPageForOddPdf,"merge options");
		Edit("_Options",w=>((Button)w.FindName("_Reset")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),false);
		Require(Options.DpiX==144 && Options.ExtraEmptyPageForOddPdf,"reset cancel");
		SetItems(Item(Sample("odd.pdf","odd",1)));
		Merge("odd padding","even.pdf");
		using(var pdf=new PdfReader("even.pdf"))Require(pdf.NumberOfPages==2,"odd blank");
		Options.ExtraEmptyPageForOddPdf=false;
	}

	static void CheckBookmarkImport() {
		var context = typeof(SourceItem).Assembly.GetType("PDFPatcher.AppContext");
		var importer = (PDFPatcher.ImporterOptions)context.GetProperty("Importer").GetValue(null, null);
		var merger = (PDFPatcher.MergerOptions)context.GetProperty("Merger").GetValue(null, null);
		var labels = (System.Collections.Generic.List<PageLabel>)typeof(PDFPatcher.DocumentOptions)
			.GetProperty("PageLabels", Instance).GetValue(merger, null);
		var item = Item("chapters.pdf");
		var hash = Hash("chapters.pdf");
		item.GetType().GetProperty("PageRanges").SetValue(item, "2-4", null);
		SetItems(item);
		Require(importer.ImportBookmarks && merger.KeepBookmarks && labels.Count == 0, "Initial settings");
		labels.Add(new PageLabel { PageNumber = 1, StartPage = 7, Prefix = "Part-" });
		try {
			Merge("range and labels", "range.pdf");
			using (var baseline = new PdfReader("baseline/range.pdf"))
			using (var current = new PdfReader("range.pdf"))
			using (var input = new PdfReader("chapters.pdf")) {
				Require(current.NumberOfPages == 3 && PdfPageLabels.GetPageLabels(current)
					.SequenceEqual(new[]{"Part-7","Part-8","Part-9"}), "Labels");
				for (int i = 1; i <= 3; i++) {
					Require(current.GetPageContent(i).SequenceEqual(baseline.GetPageContent(i))
						&& current.GetPageContent(i).SequenceEqual(input.GetPageContent(i + 1)), "Range " + i);
				}
				foreach (var reader in new[]{baseline,current}) {
					var root = reader.Catalog.GetAsDict(PdfName.OUTLINES).GetAsDict(PdfName.FIRST);
					Require(root.GetAsString(PdfName.TITLE).ToUnicodeString() == "chapters", "Automatic bookmark");
					var child = root.GetAsDict(PdfName.FIRST);
					for (int i = 2; i <= 4; i++) {
						Require(child.GetAsString(PdfName.TITLE).ToUnicodeString() == "Chapter" + i, "Child " + i);
						child = child.GetAsDict(PdfName.NEXT);
					}
					Require(child == null, "Orphan bookmark");
				}
			}
			importer.ImportBookmarks = false;
			Merge("disabled bookmark import", "range.pdf", reply: 6);
			CheckResult("range.pdf", false, true, true, false);
			File.WriteAllText("external.xml", "<PDF信息><文档信息 标题=\"ImportedTitle\"/>"
				+ "<文档书签><书签 文本=\"External\" 页码=\"2\"/></文档书签>"
				+ "<页码样式><样式 实际页码=\"1\" 起始页码=\"3\" 页码前缀=\"Xml-\"/></页码样式></PDF信息>");
			var xmlHash = Hash("external.xml");
			var title = item.Bookmark;
			foreach (bool import in new[]{true,false})
			foreach (bool keep in new[]{true,false})
			foreach (bool list in new[]{true,false})
			foreach (bool external in new[]{true,false}) {
				importer.ImportBookmarks = import;
				merger.KeepBookmarks = keep;
				item.Bookmark = list ? title : null;
				var file = "merge-" + import + "-" + keep + "-" + list + "-" + external + ".pdf";
				Merge(file, file, info: external ? "external.xml" : "");
				CheckResult(file, import, keep, list, external);
				Require(importer.ImportBookmarks == import && merger.KeepBookmarks == keep, "Options changed");
			}
			item.Bookmark = title;
			Require(hash == Hash("chapters.pdf") && xmlHash == Hash("external.xml"), "Inputs changed");
		}
		finally {
			importer.ImportBookmarks = true;
			merger.KeepBookmarks = true;
			labels.Clear();
		}
		Merge("retry after enabling import", "retry.pdf");
		importer.ImportBookmarks = false;
	}

	static void CheckResult(string file, bool import, bool keep, bool list, bool external) {
		using (var pdf = new PdfReader(file))
		using (var input = new PdfReader("chapters.pdf")) {
			Require(!pdf.IsRebuilt() && pdf.NumberOfPages == 3, file);
			for (int i = 1; i <= 3; i++)
				Require(pdf.GetPageContent(i).SequenceEqual(input.GetPageContent(i+1)), file + " page " + i);
			if (external) Require(pdf.Info["Title"] == "ImportedTitle", file + " title");
			var labels = PdfPageLabels.GetPageLabels(pdf);
			Require(labels.SequenceEqual(external ? new[]{"Xml-3","Xml-4","Xml-5"} : new[]{"Part-7","Part-8","Part-9"}), file + " labels");
			var outlines = pdf.Catalog.GetAsDict(PdfName.OUTLINES);
			var entry = outlines == null ? null : outlines.GetAsDict(PdfName.FIRST);
			if (external && import) {
				CheckEntry(pdf, entry, "External", 2);
				Require(entry.Get(PdfName.NEXT) == null && entry.Get(PdfName.FIRST) == null, file + " external");
				return;
			}
			if (list) {
				CheckEntry(pdf, entry, "chapters", 1);
				Require(entry.Get(PdfName.NEXT) == null, file + " extra root");
				entry = entry.GetAsDict(PdfName.FIRST);
			}
			if (keep) {
				for (int i = 1; i <= 3; i++) {
					CheckEntry(pdf, entry, "Chapter" + (i+1), i);
					entry = entry.GetAsDict(PdfName.NEXT);
				}
			}
			Require(entry == null, file + " extra bookmark");
		}
	}

	static void CheckEntry(PdfReader pdf, PdfDictionary entry, string title, int page) {
		Require(entry != null && entry.GetAsString(PdfName.TITLE).ToUnicodeString() == title, title);
		var dest = entry.GetAsArray(PdfName.DEST) ?? entry.GetAsDict(PdfName.A).GetAsArray(PdfName.D);
		Require(dest.GetAsIndirectObject(0).Number == pdf.GetPageOrigRef(page).Number, title + " destination");
	}

	static void Restart() {
		var context = typeof(SourceItem).Assembly.GetType("PDFPatcher.AppContext");
		var importer = (PDFPatcher.ImporterOptions)context.GetProperty("Importer").GetValue(null, null);
		var merger = (PDFPatcher.MergerOptions)context.GetProperty("Merger").GetValue(null, null);
		Require(!importer.ImportBookmarks && merger.KeepBookmarks, "Restart settings");
		Require(merger.DpiX==144 && merger.SubFolder==PDFPatcher.MergerOptions.SubFolderPosition.Exclude,"Restart merger settings");
		var item = Item("chapters.pdf");
		item.GetType().GetProperty("PageRanges").SetValue(item, "2-4", null);
		SetItems(item);
		Merge("disabled after restart", "restart.pdf", info: "external.xml");
		CheckResult("restart.pdf", false, true, true, true);
		Console.WriteLine("PASS merge restart");
	}

	[STAThread]
	static int Main(string[] args) {
		Mode=args.FirstOrDefault();
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		var app = new PDFPatcher.App();
		app.InitializeComponent();
		app.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
			try {
				Dialogs.Current = new MergeDocumentTests();
				var window = app.MainWindow;
				_Runner = window.GetType().GetField("_Runner", Instance).GetValue(window);
				((ListBox)window.FindName("_Navigation")).SelectedIndex = 1;
				var host = ((ContentControl)window.FindName("_ContentHost")).Content;
				_Page = (MergerPage)host;
				app.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
				if (Mode==null) Test();
				else if(Mode=="restart") Restart();
				else {
					SetItems(Item("long.pdf"));
					((FilePickerBox)_Page.FindName("_Target")).Text=Mode+".pdf";
					Command("_Action");
				}
				window.Close();
			}
			catch (Exception ex) {
				Console.Error.WriteLine(ex);
				app.Shutdown(1);
			}
		}));
		int code=app.Run();
		if(code==0 && (Mode=="cancel" || Mode=="wait")) {
			Require(Asked && File.Exists(Mode+".pdf")==(Mode=="wait") && !Directory.GetDirectories(".",".pdfpatcher-*").Any(),"close "+Mode);
			if(Mode=="wait")Verify("wait.pdf","long.pdf");
			Console.WriteLine("PASS merge close "+Mode);
		}
		return code;
	}
}
