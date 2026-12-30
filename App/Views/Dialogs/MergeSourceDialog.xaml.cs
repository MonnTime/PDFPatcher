using System;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.Views.Dialogs;

public partial class MergeSourceDialog : Window
{
	readonly SourceItem.Pdf _Source;
	readonly SourceItem.Image[] _Images;

	internal MergeSourceDialog(SourceItem.Pdf source) {
		InitializeComponent();
		_Source = source;
		Title = "源 PDF 文件选项";
		_Name.Text = source.FilePath;
		_Range.Text = source.PageRanges;
		_ImagesOnly.IsChecked = source.ImportImagesOnly;
		_Crop.Visibility = Visibility.Collapsed;
		_Limits.SetBinding(IsEnabledProperty, new Binding("IsChecked") { Source = _ImagesOnly });
		_Condition.Text = "导入图片条件（像素）";
		var o = source.ExtractImageOptions;
		_Merge.IsChecked = o.MergeImages;
		_Invert.IsChecked = o.InvertBlackAndWhiteImages;
		_Flip.IsChecked = o.VerticalFlipImages;
		_Width.Value = o.MinWidth;
		_Height.Value = o.MinHeight;
	}

	internal MergeSourceDialog(SourceItem.Image[] images) {
		InitializeComponent();
		_Images = images;
		Title = "源图片处理选项";
		_Name.Text = images.Length == 1 ? images[0].FilePath.ToString() : $"{images.Length} 个文件";
		_Pdf.Visibility = Visibility.Collapsed;
		_Condition.Text = "裁剪条件（像素）";
		var o = images[0].Cropping;
		_Left.Value = o.Left;
		_Right.Value = o.Right;
		_Top.Value = o.Top;
		_Bottom.Value = o.Bottom;
		_Width.Value = o.MinWidth;
		_Height.Value = o.MinHeight;
	}

	void Accept_Click(object sender, RoutedEventArgs e) {
		try {
			_Accept.Focus();
			var boxes = _Source == null ? new[] { _Width, _Height, _Left, _Right, _Top, _Bottom } : new[] { _Width, _Height };
			if (boxes.Any(b => b.Value != Math.Truncate(b.Value))) throw new ArgumentException("像素值应为非负整数。");
			if (_Source != null) {
				PatchDocumentBatch.ValidateRange(_Range.Text, _Source.FilePageCount);
				_Source.PageRanges = _Range.Text;
				_Source.ImportImagesOnly = _ImagesOnly.IsChecked == true;
				var o = _Source.ExtractImageOptions;
				o.MergeImages = _Merge.IsChecked == true;
				o.InvertBlackAndWhiteImages = _Invert.IsChecked == true;
				o.VerticalFlipImages = _Flip.IsChecked == true;
				o.MinWidth = (int)_Width.Value;
				o.MinHeight = (int)_Height.Value;
			}
			else {
				foreach (var image in _Images) image.Cropping = new SourceItem.CropOptions {
					Left = (int)_Left.Value, Right = (int)_Right.Value, Top = (int)_Top.Value, Bottom = (int)_Bottom.Value,
					MinWidth = (int)_Width.Value, MinHeight = (int)_Height.Value
				};
			}
			DialogResult = true;
		}
		catch (ArgumentException ex) { Common.Dialogs.ShowError(ex.Message); }
	}
}
