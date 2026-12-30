using System;
using System.Linq;
using System.Windows.Threading;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.ViewModels;

internal sealed class PatcherViewModel(OperationRunner runner) : PdfListViewModel
{
	public bool ImportInfo { get; set; } = true;

	internal void Run(SourceItem.Pdf[] rows) {
		if (runner.IsBusy || AppContext.MainForm.IsTaskBusy) return;
		var template = Template.Trim();
		if (template.Length == 0) {
			Dialogs.ShowError(Messages.TargetFileNotSpecified);
			return;
		}
		var files = rows.Select(p => new SourceItem.Pdf(p.FilePath, p.PageRanges, p.PageCount, Copy(p.DocInfo))).ToArray();
		var paths = files.Select(p => p.FilePath.ToString()).ToArray();
		var open = AppContext.MainForm.ShellBridge.OtherDocumentPaths(null);
		var dispatcher = Dispatcher.CurrentDispatcher;
		var importInfo = ImportInfo;
		var i = AppContext.Importer;
		var batch = new PatchDocumentBatch(Copy(AppContext.Patcher), new ImporterOptions {
			ImportDocProperties = i.ImportDocProperties, ImportBookmarks = i.ImportBookmarks,
			ImportPageLinks = i.ImportPageLinks, KeepPageLinks = i.KeepPageLinks,
			ImportViewerPreferences = i.ImportViewerPreferences, ImportPageSettings = i.ImportPageSettings
		});
		void Accepted() => dispatcher.Invoke(() => {
			AppContext.SourceFiles = paths;
			AppContext.TargetFile = template;
			foreach (var path in paths) AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, path);
			AppContext.RecentItems.AddHistoryItem(AppContext.Recent.TargetPdfFiles, template);
		});
		runner.Run(() => batch.Run(files, template, importInfo, open, Accepted), batch.ShowMessage);
	}

	// 配置序列化忽略部分临时选项。对话框和后台批次都需保留这些值及独立的子列表。
	internal static PatcherOptions Copy(PatcherOptions p) {
		var v = p.ViewerPreferences;
		var result = new PatcherOptions {
			DefaultOverwriteDocument = p.DefaultOverwriteDocument, EmbedFonts = p.EmbedFonts,
			TrimTrailingWhiteSpace = p.TrimTrailingWhiteSpace, EnableFontSubstitutions = p.EnableFontSubstitutions,
			FixContents = p.FixContents, RemoveAnnotations = p.RemoveAnnotations, RemoveAttachments = p.RemoveAttachments,
			RemoveBookmarks = p.RemoveBookmarks, RemoveLeadingCommandCount = p.RemoveLeadingCommandCount,
			RemoveTrailingCommandCount = p.RemoveTrailingCommandCount, RemoveUsageRights = p.RemoveUsageRights,
			RemoveDocAutoActions = p.RemoveDocAutoActions, RemovePageAutoActions = p.RemovePageAutoActions,
			RemovePageForms = p.RemovePageForms, RemovePageLinks = p.RemovePageLinks, RemovePageMetaData = p.RemovePageMetaData,
			RemovePageTextBlocks = p.RemovePageTextBlocks, RemovePageThumbnails = p.RemovePageThumbnails,
			RemoveXmlMetadata = p.RemoveXmlMetadata, RecompressWithJbig2 = p.RecompressWithJbig2,
			RecompressImageToBinary = p.RecompressImageToBinary, UseThresholdAlgorithm = p.UseThresholdAlgorithm,
			BinaryImageThreshold = p.BinaryImageThreshold, DitherAlgorithm = p.DitherAlgorithm, FullCompression = p.FullCompression,
			UnifyPageOrientation = p.UnifyPageOrientation, RotateVerticalPages = p.RotateVerticalPages,
			RotateAntiClockwise = p.RotateAntiClockwise, MetaData = Copy(p.MetaData), UnifiedPageSettings = Copy(p.UnifiedPageSettings),
			ViewerPreferences = new ViewerOptions {
				InitialView = v.InitialView, Direction = v.Direction, InitialMode = v.InitialMode, RemoveZoomRate = v.RemoveZoomRate,
				ForceInternalLink = v.ForceInternalLink, CollapseBookmark = v.CollapseBookmark,
				SpecifyViewerPreferences = v.SpecifyViewerPreferences, HideMenu = v.HideMenu, HideToolbar = v.HideToolbar,
				HideUI = v.HideUI, FitWindow = v.FitWindow, CenterWindow = v.CenterWindow, DisplayDocTitle = v.DisplayDocTitle
			}
		};
		result.PageLabels.AddRange(p.PageLabels.Select(l => new PageLabel {
			PageNumber = l.PageNumber, Prefix = l.Prefix, StartPage = l.StartPage, Style = l.Style
		}));
		result.PageSettings.AddRange(p.PageSettings.Select(Copy));
		result.FontSubstitutions.AddRange(p.FontSubstitutions.Select(f => new FontSubstitution {
			OriginalFont = f.OriginalFont, Substitution = f.Substitution, OriginalCharacters = f.OriginalCharacters,
			SubstituteCharacters = f.SubstituteCharacters, TraditionalChineseConversion = f.TraditionalChineseConversion,
			NumericWidthConversion = f.NumericWidthConversion, AlphabeticWidthConversion = f.AlphabeticWidthConversion,
			PunctuationWidthConversion = f.PunctuationWidthConversion
		}));
		return result;
	}

	static GeneralInfo Copy(GeneralInfo m) => new() {
		SpecifyMetaData = m.SpecifyMetaData, RewriteXmp = m.RewriteXmp, Title = m.Title, Author = m.Author,
		Subject = m.Subject, Keywords = m.Keywords, Creator = m.Creator, Producer = m.Producer,
		CreationDate = m.CreationDate, ModDate = m.ModDate
	};

	static PageBoxSettings Copy(PageBoxSettings p) => new() {
		PageRanges = p.PageRanges, Filter = p.Filter, AutoRotation = p.AutoRotation, Rotation = p.Rotation,
		ScaleContent = p.ScaleContent, HorizontalAlign = p.HorizontalAlign, VerticalAlign = p.VerticalAlign, BasePage = p.BasePage,
		PaperSize = p.PaperSize.Clone(),
		Margins = new Margins(p.Margins.Left, p.Margins.Top, p.Margins.Right, p.Margins.Bottom) { IsRelative = p.Margins.IsRelative }
	};
}
