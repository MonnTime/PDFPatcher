using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Xml;
using PDFPatcher.Processor;
using PDFPatcher.Services.Ocr;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;

namespace PDFPatcher.Views.Pages;

internal static class OcrPreview
{
	internal static bool Confirm(OcrPage owner, OcrBatch.Job job) {
		XmlDocument xml;
		using (var pdf = PdfHelper.OpenPdfFile(job.Source, true, false)) {
			xml = OcrXmlValidator.Read(job, pdf, null);
		}
		var pages = xml.DocumentElement.ChildNodes.Cast<XmlElement>().ToArray();
		return owner.Dispatcher.Invoke(() => {
			OcrBatch.CheckCancellation();
			var window = new Window {
				Owner = Window.GetWindow(owner), Title = "核对识别结果", Width = 780, Height = 620,
				MinWidth = 480, MinHeight = 360, WindowStartupLocation = WindowStartupLocation.CenterOwner
			};
			var panel = new DockPanel { Margin = new Thickness(16) };
			window.Content = panel;
			void Add(FrameworkElement control, Dock dock) {
				control.Margin = new Thickness(0, 0, 0, 8);
				DockPanel.SetDock(control, dock);
				panel.Children.Add(control);
			}
			var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
			var accept = new Button { Name = "_ConfirmOcr", Content = "确认写入", IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
			accept.Click += (_, _) => window.DialogResult = true;
			actions.Children.Add(accept);
			actions.Children.Add(new Button { Content = "取消", IsCancel = true });
			Add(actions, Dock.Bottom);
			Add(new ScrollViewer {
				Content = new TextBlock { Text = job.Confirmation, TextWrapping = TextWrapping.Wrap },
				MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
			}, Dock.Top);
			var picker = new ComboBox {
				ItemsSource = pages.Select(p => "第 " + p.GetAttribute(Constants.Content.PageNumber) + " 页").ToArray()
			};
			Add(picker, Dock.Top);
			var content = new StackPanel();
			panel.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
			picker.SelectionChanged += async (_, _) => {
				accept.IsEnabled = picker.IsEnabled = false;
				content.Children.Clear();
				var page = pages[picker.SelectedIndex];
				try {
					var pictures = await Task.Run(() => Render(job.Source, page));
					if (!window.IsVisible) return;
					for (int i = 0; i < pictures.Length; i++) {
						content.Children.Add(new Image { Source = pictures[i] });
						content.Children.Add(new TextBlock {
							Text = String.Join("\n", page.ChildNodes[i].ChildNodes.Cast<XmlElement>().Select(n => n.GetAttribute(Constants.Ocr.Text))),
							TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16)
						});
					}
					accept.IsEnabled = true;
				}
				catch (Exception ex) {
					content.Children.Add(new TextBlock { Text = "无法预览：" + ex.Message, TextWrapping = TextWrapping.Wrap });
				}
				finally { picker.IsEnabled = true; }
			};
			window.Loaded += (_, _) => picker.SelectedIndex = 0;
			return window.ShowDialog() == true;
		});
	}

	static BitmapImage[] Render(string source, XmlElement page) {
		using var pdf = PdfHelper.OpenPdfFile(source, true, false);
		using var workspace = new OcrWorkspace();
		var images = workspace.Extract(pdf, Int32.Parse(page.GetAttribute(Constants.Content.PageNumber))).PosList;
		var previews = new BitmapImage[images.Count];
		for (int i = 0; i < images.Count; i++) {
			using var raw = new FreeImageAPI.FreeImageBitmap(images[i].Image.FileName);
			using var original = raw.ToBitmap();
			using var bitmap = new Bitmap(original);
			using (var graphics = Graphics.FromImage(bitmap))
			using (var pen = new Pen(Color.OrangeRed, Math.Max(1, bitmap.Width / 800))) {
				foreach (XmlElement line in page.ChildNodes[i].ChildNodes) {
					int Value(string attr) => Int32.Parse(line.GetAttribute(attr));
					graphics.DrawRectangle(pen, Rectangle.FromLTRB(Value("左"), Value("上"), Value("右"), Value("下")));
				}
			}
			using var stream = new MemoryStream();
			bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
			stream.Position = 0;
			var picture = previews[i] = new BitmapImage();
			picture.BeginInit();
			picture.DecodePixelWidth = Math.Min(1100, bitmap.Width);
			picture.CacheOption = BitmapCacheOption.OnLoad;
			picture.StreamSource = stream;
			picture.EndInit();
			picture.Freeze();
		}
		return previews;
	}
}
