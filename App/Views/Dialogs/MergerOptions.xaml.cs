using System;
using System.Windows.Controls;

namespace PDFPatcher.Views.Dialogs;

public partial class MergerOptionsPanel : UserControl
{
	internal MergerOptionsPanel() => InitializeComponent();

	internal void Load(MergerOptions options) {
		DataContext = options;
		_Folders.SelectedIndex = (int)options.SubFolder;
		_X.Value = options.DpiX;
		_Y.Value = options.DpiY;
	}

	internal void Apply(PatcherOptions shared) {
		if (_X.Value != Math.Truncate(_X.Value) || _Y.Value != Math.Truncate(_Y.Value))
			throw new ArgumentException("图片分辨率应为非负整数。");
		var options = (MergerOptions)DataContext;
		options.SubFolder = (MergerOptions.SubFolderPosition)_Folders.SelectedIndex;
		options.DpiX = (int)_X.Value;
		options.DpiY = (int)_Y.Value;
		options.PageSettings = shared.UnifiedPageSettings;
		if (options.PageSettings.NeedResize && (options.ContentWidth <= 0 ||
			options.PageSettings.PaperSize.SpecialSize == Model.SpecialPaperSize.None && options.ContentHeight <= 0))
			throw new ArgumentException("留白过大，请检查页面尺寸及留白。");
		options.ViewerPreferences = shared.ViewerPreferences;
		options.MetaData = shared.MetaData;
		options.PageLabels.Clear();
		options.PageLabels.AddRange(shared.PageLabels);
	}
}
