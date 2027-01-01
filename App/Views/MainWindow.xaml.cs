using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;

namespace PDFPatcher.Views
{
	/// <summary>
	/// WPF 主窗口。
	/// </summary>
	public partial class MainWindow : Window, IShellBridge
	{
		BackgroundWorker _SaveWorker;
		internal event EventHandler<EventArgs<object>> ActivePageChanged;
		readonly Dictionary<Function, object> _Pages = new Dictionary<Function, object>();
		readonly OperationRunner _Runner = new OperationRunner();
		readonly Queue<FilePath> _PendingOpens = new();
		WindowState _BeforeMinimize;

		public MainWindow() {
			InitializeComponent();
			AppContext.Shell = this;
			Title = Constants.AppName + " [" + Version + "]";
			SourceInitialized += MainWindow_SourceInitialized;
			Closing += MainWindow_Closing;

			// 批处理结束后，恢复编辑器保存任务的进度接收者。
			_Runner.Reported += (s, e) => {
				if (e.Kind == ShellEventKind.Finished) {
					Tracker.SetWorker(_SaveWorker);
				}
				HandleShellEvent(e);
			};
			PrepareSaveWorker();

			SetupNavigation();
			InitializeApplication();
			RefreshToolbar();
			_BeforeMinimize = WindowState;
			StateChanged += (_, _) => {
				if (WindowState != WindowState.Minimized) {
					_BeforeMinimize = WindowState;
				}
			};
		}

		/// <summary>获取程序版本号，用于窗口标题。</summary>
		static string Version => ProductInfo.Version;

		void SetupNavigation() {
			var items = new List<NavigationItem> {
				new NavigationItem("文档处理", "修改 PDF 文档", Function.Patcher, "\uE70F"),
				new NavigationItem("文档处理", "合并文件", Function.Merger, "\uE81E"),
				new NavigationItem("文档处理", "识别图片文本", Function.Ocr, "\uE8FE"),
				new NavigationItem("文档处理", "自动生成书签", Function.BookmarkGenerator, "\uE728"),
				new NavigationItem("提取与转换", "提取页面", Function.ExtractPages, "\uE8C8"),
				new NavigationItem("提取与转换", "提取图片", Function.ExtractImages, "\uE8B9"),
				new NavigationItem("提取与转换", "转换页面为图片", Function.RenderPages, "\uEB9F"),
				new NavigationItem("提取与转换", "批量重命名", Function.Rename, "\uE8AC"),
				new NavigationItem("高级工具", "书签编辑器", Function.Editor, "\uE8A4"),
				new NavigationItem("高级工具", "导出/导入信息文件", Function.InfoExchanger, "\uE8AB"),
				new NavigationItem("高级工具", "文档结构探查器", Function.Inspector, "\uE721"),
				new NavigationItem("其他", "关于", Function.About, "\uE946"),
				new NavigationItem("其他", "主页", Function.FrontPage, "\uE80F"),
			};
			_Navigation.ItemsSource = items;
			var view = (CollectionView)CollectionViewSource.GetDefaultView(items);
			view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NavigationItem.Group)));
		}

		void InitializeApplication() {
			Processor.PdfHelper.ToggleReaderDebugMode(true);    // 打开容错模式
			Processor.PdfHelper.ToggleUnethicalMode(true);      // 打开强制读取加密文档模式
			try {
				AppContext.Load(null);
			}
			catch (Exception) {
				// 配置文件损坏时使用默认配置
			}
			ModernWpf.ThemeManager.Current.ApplicationTheme = AppContext.Theme;
			RestoreWindowStatus();
			// 通知启动画面关闭。
			using (var closeSplashEvent = new System.Threading.EventWaitHandle(false,
				System.Threading.EventResetMode.ManualReset, "CloseSplashScreenEvent" + Constants.AppEngName)) {
				closeSplashEvent.Set();
			}
		}

		void RestoreWindowStatus() {
			var ws = AppContext.WindowStatus;
			if (ws == null || ws.Width <= 0 || ws.Height <= 0) {
				return;
			}
			// 过渡版写 DIP，旧版写设备像素。优先保留能显示标题栏的 DIP 坐标。
			var area = SystemParameters.WorkArea;
			var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
			var rect = new Rect(ws.Left, ws.Top, ws.Width, ws.Height);
			bool Fits(Rect r) => r.Left >= area.Left && r.Left + 80 <= area.Right
				&& r.Top >= area.Top && r.Top + 32 <= area.Bottom;
			if (!Fits(rect) || rect.Width > area.Width || rect.Height > area.Height) {
				var pixels = new Rect(ws.Left / dpi.DpiScaleX, ws.Top / dpi.DpiScaleY,
					ws.Width / dpi.DpiScaleX, ws.Height / dpi.DpiScaleY);
				if (Fits(pixels)) rect = pixels;
			}
			WindowStartupLocation = WindowStartupLocation.Manual;
			Width = Math.Min(area.Width, Math.Max(MinWidth, rect.Width));
			Height = Math.Min(area.Height, Math.Max(MinHeight, rect.Height));
			Left = Math.Max(area.Left, Math.Min(area.Right - Width, rect.Left));
			Top = Math.Max(area.Top, Math.Min(area.Bottom - Height, rect.Top));
			WindowState = ws.State == SavedWindowState.Maximized
				? WindowState.Maximized
				: WindowState.Normal;
		}

		void MainWindow_Closing(object sender, CancelEventArgs e) {
			if (!_ReadyToExit) {
				e.Cancel = true;
				RequestClose(null);
				return;
			}
			(ActivePage as Inspector.InspectorPage)?.OnDeselected();
			var snapshot = CaptureWindow();
			if (_beforeFullScreen != null) ToggleFullScreen();
			_ProgressPanel.Visibility = _TotalPanel.Visibility = Visibility.Collapsed;
			AppContext.Save(null, true, true, snapshot);
		}

		void MainWindow_SourceInitialized(object sender, EventArgs e) {
			var source = (HwndSource)PresentationSource.FromVisual(this);
			source.AddHook(WndProc);
		}

		internal void OpenStartupFiles(string[] files) {
			OpenFiles(files);
			if (_Navigation.SelectedItem == null) {
				SelectFunction(Function.FrontPage);
			}
			CheckAutomatically();
		}

		void OpenFiles(IEnumerable<string> files) {
			foreach (var file in files) {
				if (File.Exists(file) && Constants.FileExtensions.PdfAndAllBookmarkExtension.Contains(
					Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) {
					OpenFileInEditor(Path.GetFullPath(file));
				}
			}
		}

		// 页面自己的路径框、文件列表和行移动优先。主页还接收可编辑的书签文件。
		IEnumerable<string> DroppedFiles(DragEventArgs e) {
			if ((e.AllowedEffects & DragDropEffects.Copy) != 0 &&
				e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files) {
				if (ActivePage is Pages.HomePage) {
					return files.Where(f => Constants.FileExtensions.PdfAndAllBookmarkExtension.Any(
						ext => f?.EndsWith(ext, StringComparison.OrdinalIgnoreCase) == true));
				}
				return files.Where(f => f?.EndsWith(Constants.FileExtensions.Pdf, StringComparison.OrdinalIgnoreCase) == true);
			}
			return Array.Empty<string>();
		}

		void Window_DragOver(object sender, DragEventArgs e) {
			if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
				e.Effects = !_Closing && !IsTaskBusy && DroppedFiles(e).Any() ? DragDropEffects.Copy : DragDropEffects.None;
				e.Handled = true;
			}
		}

		void Window_Drop(object sender, DragEventArgs e) {
			if (!e.Data.GetDataPresent(DataFormats.FileDrop)) {
				return;
			}
			e.Handled = true;
			if (_Closing || IsTaskBusy) {
				e.Effects = DragDropEffects.None;
				return;
			}
			var files = DroppedFiles(e).Where(File.Exists).ToArray();
			e.Effects = files.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
			if (e.Effects == DragDropEffects.Copy) {
				OpenFiles(files);
			}
		}

		IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
			if (msg == FormHelper.ProcMsg) {
				var files = FormHelper.GetCopyDataContent(lParam)?.Split('\n');
				if (files == null) return IntPtr.Zero;
				handled = true;
				if (WindowState == WindowState.Minimized) {
					WindowState = _BeforeMinimize;
				}
				Activate();
				OpenFiles(files);
			}
			return IntPtr.Zero;
		}

		void Navigation_SelectionChanged(object sender, SelectionChangedEventArgs e) {
			if (_Navigation.SelectedItem is not NavigationItem item) {
				return;
			}
			_EditorBar.Visibility = item.Function == Function.Editor ? Visibility.Visible : Visibility.Collapsed;
			if (item.Function == Function.Editor) {
				_HeaderTitle.Text = item.Title;
				if (_Documents.Items.Count == 0) {
					AddEditor();
				}
				else {
					ShowEditor();
				}
				return;
			}
			if (!_Pages.TryGetValue(item.Function, out var page)) {
				switch (item.Function) {
					case Function.FrontPage:
						page = new Pages.HomePage(_Navigation.Items.Cast<NavigationItem>(), SelectFunction,
							() => ExecutePageCommand(Commands.Open), path => OpenFiles(new[] { path }));
						break;
					case Function.About: page = new Pages.AboutPage(() => ExecutePageCommand(Commands.CheckUpdate)); break;
					case Function.Patcher: page = new Pages.PatcherPage(_Runner); break;
					case Function.Merger: page = new Pages.MergerPage(_Runner); break;
					case Function.InfoExchanger: page = new Pages.InfoExchangePage(_Runner); break;
					case Function.Rename: page = new Pages.RenamePage(_Runner); break;
					case Function.Ocr: page = new Pages.OcrPage(_Runner); break;
					case Function.BookmarkGenerator: page = new Pages.AutoBookmarkPage(_Runner); break;
					case Function.ExtractPages: page = new Pages.ExtractPagesPage(_Runner); break;
					case Function.ExtractImages: page = new Pages.ExtractImagePage(_Runner); break;
					case Function.RenderPages: page = new Pages.RenderImagePage(_Runner); break;
					case Function.Inspector:
						var inspector = new Inspector.InspectorPage();
						inspector.DocumentChanged += DocumentChanged;
						page = inspector;
						break;
					default: throw new InvalidOperationException($"未注册的页面：{item.Function}");
				}
				_Pages[item.Function] = page;
			}
			_HeaderTitle.Text = item.Title;
			ActivatePage(page);
		}

		object ActivePage => _ContentHost.Content;
		string PageStatus => (ActivePage as IDocumentEditor)?.DocumentPath ?? "就绪";

		void DocumentChanged(object sender, DocumentChangedEventArgs e) {
			if (sender == ActivePage && !HasFileTask) {
				_StatusText.Text = PageStatus;
			}
		}

		void ActivatePage(object page) {
			if (_ContentHost.Content == page) {
				return;
			}
			var source = ActivePage as IDocumentSource;
			string path = source is IDocumentEditor { IsBusy: true } ? null : source?.DocumentPath;
			(ActivePage as Editor.EditorPage)?.OnDeselected();
			(ActivePage as Inspector.InspectorPage)?.OnDeselected();
			_ContentHost.Content = page;
			_PageScroll.ScrollToHome();
			_ContentHost.UpdateLayout();
			// 只传递实际存在的单个 PDF，不向批量列表追加，也不替换已有输入。
			if (ActivePage is IDocumentSource target and not Editor.EditorPage && String.IsNullOrEmpty(target.DocumentPath)
				&& File.Exists(path) && path.EndsWith(Constants.FileExtensions.Pdf, StringComparison.OrdinalIgnoreCase)
				&& !IsTaskBusy) {
				if (page is Pages.OcrPage ocr) {
					ocr.SetSource(path);
				}
				else if (page is Pages.AutoBookmarkPage bookmarks) {
					bookmarks.SetSource(path);
				}
				else if (page is Pages.ExtractPagesPage extract) {
					extract.SetSource(path);
				}
				else if (page is Pages.ExtractImagePage images) {
					images.SetSource(path);
				}
				else if (page is Pages.RenderImagePage render) {
					render.SetSource(path);
				}
				else if (page is Inspector.InspectorPage inspector) inspector.ExecuteCommand(Commands.OpenFile, path);
			}
			_StatusText.Text = PageStatus;
			_OpenFileButton.IsEnabled = ActivePage is Pages.HomePage or Editor.EditorPage or Inspector.InspectorPage or Pages.MergerPage or Pages.OcrPage or Pages.AutoBookmarkPage or Pages.ExtractPagesPage or Pages.ExtractImagePage or Pages.RenderImagePage or Pages.PdfListPage;
			_ResetPageButton.IsEnabled = ActivePage is IResettableControl;
			ActivePageChanged?.Invoke(this, new EventArgs<object>(page));
		}

		void OpenFileButton_Click(object sender, RoutedEventArgs e) => ExecutePageCommand(Commands.Open);
		void ResetPageButton_Click(object sender, RoutedEventArgs e) => ExecutePageCommand(Commands.ResetOptions);
		void IShellBridge.ExecutePageCommand(string command) => ExecutePageCommand(command);

		protected override void OnKeyDown(KeyEventArgs e) {
			base.OnKeyDown(e);
			if (!e.Handled) e.Handled = HandlePageKey(e.Key, e.KeyboardDevice.Modifiers);
		}

		bool HandlePageKey(Key key, ModifierKeys modifiers) {
			// 冒泡到窗口的 Esc 才能取消任务。编辑框、下拉框和独立弹窗先处理。
			if (key == Key.Escape && modifiers == ModifierKeys.None && HasFileTask) {
				if (!_Closing) {
					if (ActivePage is Editor.EditorPage { IsRecognizing: true } editor) editor.CancelOcr();
					else if (CanCancelTask) CancelButton_Click(this, null);
				}
				return true;
			}
			if (key == Key.F12 && modifiers == ModifierKeys.None && ActivePage is Editor.EditorPage) {
				ExecutePageCommand(Functions.Editor.EditorCommands.ShowBookmarks);
				return true;
			}
			if (modifiers == ModifierKeys.None && (key == Key.F11 || key == Key.Escape && _beforeFullScreen != null)) {
				if (!_Closing && (_beforeFullScreen != null || !IsTaskBusy)) ToggleFullScreen();
				return true;
			}
			if (modifiers != ModifierKeys.Control) return false;
			if (key == Key.F4 && ActivePage != null) {
				ExecutePageCommand(Commands.Close);
				return true;
			}
			if (!_OpenFileButton.IsEnabled) return false;
			var command = key switch {
				Key.D or Key.O => Commands.Open,
				Key.S => Commands.Action,
				Key.G when ActivePage is Pages.PatcherPage or Pages.InfoExchangePage or Pages.MergerPage => Commands.Options,
				Key.Q when ActivePage is Pages.InfoExchangePage or Pages.OcrPage => Commands.SaveBookmark,
				_ => null
			};
			if (command == null) return false;
			ExecutePageCommand(command);
			return true;
		}

		void ExecutePageCommand(string command) {
			if (command == Commands.Close && ActivePage != null) {
				RequestClose(ActivePage);
				return;
			}
			if (command == Functions.Editor.EditorCommands.ApplyOptions) {
				foreach (ComboBoxItem entry in _Documents.Items) {
					((Editor.EditorPage)entry.Tag).ExecuteCommand(command);
				}
				return;
			}
			if (_Closing || IsTaskBusy) {
				return;
			}
			switch (command) {
				case Commands.Open when ActivePage is Pages.HomePage:
					var dialog = Editor.EditorPage.DocumentDialog(false);
					dialog.Multiselect = true;
					if (dialog.ShowDialog(this) == true) OpenFiles(dialog.FileNames);
					break;
				case Commands.CheckUpdate:
					ShowUpdate();
					break;
				case Commands.FullScreenDisplay:
					ToggleFullScreen();
					break;
				case Commands.AppOptions:
				case Commands.CustomizeToolbar:
				case "_CustomizeToolbarCommand":
				case Commands.ShowGeneralToolbar:
				case Commands.RestoreOptions:
				case Commands.SaveOptions:
					SettingsCommand(command);
					break;
				case var _ when ActivePage is Editor.EditorPage editor:
					editor.ExecuteCommand(command);
					break;
				case var _ when ActivePage is Inspector.InspectorPage inspector:
					inspector.ExecuteCommand(command);
					break;
				case var _ when ActivePage is Pages.MergerPage merger:
					merger.ExecuteCommand(command);
					break;
				case Commands.ResetOptions:
					if (ActivePage is IResettableControl r && Common.Dialogs.ConfirmYesNo("是否将当前功能恢复为默认设置？")) {
						r.Reset();
					}
					break;
				case Commands.Open when ActivePage is Pages.AutoBookmarkPage bookmarks:
					bookmarks.OpenFiles();
					break;
				case Commands.Action when ActivePage is Pages.AutoBookmarkPage bookmarks:
					bookmarks.RunDefaultAction();
					break;
				case Commands.Open when ActivePage is Pages.OcrPage ocr:
					ocr.OpenFiles();
					break;
				case Commands.Action when ActivePage is Pages.OcrPage ocr:
					ocr.RunDefaultAction();
					break;
				case Commands.SaveBookmark when ActivePage is Pages.OcrPage ocr:
					ocr.WritePdf();
					break;
				case Commands.Open when ActivePage is Pages.ExtractImagePage images:
					images.OpenFiles();
					break;
				case Commands.Action when ActivePage is Pages.ExtractImagePage images:
					images.RunDefaultAction();
					break;
				case Commands.Open when ActivePage is Pages.RenderImagePage render:
					render.OpenFiles();
					break;
				case Commands.Action when ActivePage is Pages.RenderImagePage render:
					render.RunDefaultAction();
					break;
				case Commands.Open when ActivePage is Pages.ExtractPagesPage extract:
					extract.OpenFiles();
					break;
				case Commands.Open when ActivePage is Pages.PdfListPage list:
					list.OpenFiles();
					break;
				case Commands.SaveBookmark when ActivePage is Pages.InfoExchangePage info:
					info.Export();
					break;
				case Commands.Action when ActivePage is Pages.InfoExchangePage info:
					info.RunDefaultAction();
					break;
				case Commands.InfoFileOptions when ActivePage is Pages.InfoExchangePage info:
					info.ShowInfoOptions();
					break;
				case Commands.Options when ActivePage is Pages.InfoExchangePage info:
					info.ShowOptions();
					break;
				case Commands.Options when ActivePage is Pages.PatcherPage patcher:
					patcher.ShowOptions();
					break;
				case Commands.Action when ActivePage is Pages.PatcherPage patcher:
					patcher.RunDefaultAction();
					break;
				case Commands.Action when ActivePage is Pages.ExtractPagesPage extract:
					extract.RunDefaultAction();
					break;
				case Commands.Action when ActivePage is Pages.RenamePage rename:
					rename.RunDefaultAction();
					break;
			}
		}

		void LogToggleButton_Click(object sender, RoutedEventArgs e) {
			if (_LogPanel.Visibility == Visibility.Visible) {
				_LogPanel.Height = 0;
				_LogPanel.Visibility = Visibility.Collapsed;
			}
			else {
				_LogPanel.Height = 160;
				_LogPanel.Visibility = Visibility.Visible;
			}
		}

		Action _CancelFileLoad;

		void IShellBridge.BeginFileLoad(Action cancel, int total) {
			// 回到常规布局，让任务进度、取消和日志入口始终可见。
			if (_beforeFullScreen != null) ToggleFullScreen();
			_CancelFileLoad = cancel;
			ResetProgress();
			SetActionsEnabled(false);
			_CancelButton.IsEnabled = true;
			_CancelButton.Visibility = Visibility.Visible;
			_StatusText.Text = "正在添加文件…";
			HandleShellEvent(new ShellEventArgs(ShellEventKind.TotalGoal, total, Tracker.Category.Message, null));
		}

		void IShellBridge.FileLoaded(bool added) {
			HandleShellEvent(new ShellEventArgs(added ? ShellEventKind.Succeeded : ShellEventKind.Skipped, 1, Tracker.Category.Message, null));
		}

		void IShellBridge.EndFileLoad(bool cancelled, Exception error) {
			_CancelFileLoad = null;
			SetActionsEnabled(true);
			_CancelButton.Visibility = Visibility.Collapsed;
			_Cancelled = cancelled;
			if (error != null) {
				_Failed = true;
				_Log.Append(Tracker.Category.Error, error.Message);
			}
			FinishProgress();
		}

		void SetActionsEnabled(bool enabled) {
			_ToolbarHost.IsEnabled = _PageActions.IsEnabled = _EditorBar.IsEnabled = _Navigation.IsEnabled = _ContentHost.IsEnabled = enabled;
			if (enabled && _PendingOpens.Count > 0) {
				Dispatcher.BeginInvoke(new Action(OpenPendingFiles), System.Windows.Threading.DispatcherPriority.Background);
			}
		}

		void OpenPendingFiles() {
			while (!_Closing && !HasFileTask && _PendingOpens.Count > 0) {
				OpenFileInEditor(_PendingOpens.Dequeue());
			}
		}

		// 首条进度消息可能尚未显示取消按钮，按任务状态判断，并忽略重复的取消请求。
		bool CanCancelTask => _CancelFileLoad != null && _CancelButton.IsEnabled
			|| _Runner.IsBusy && !AppContext.Abort
			|| IsWorkerBusy && !_SaveWorker.CancellationPending;

		void CancelButton_Click(object sender, RoutedEventArgs e) {
			if (_CancelFileLoad != null) {
				_CancelFileLoad();
				_CancelButton.IsEnabled = false;
				_StatusText.Text = "正在取消添加文件…";
				return;
			}
			AppContext.Abort = true;
			_CancelButton.IsEnabled = false;
			_StatusText.Text = "正在取消…";
			if (_Runner.IsBusy) {
				_Runner.Cancel();
			}
			else if (IsWorkerBusy) {
				_SaveWorker.CancelAsync();
			}
		}

		#region IShellBridge
		void IShellBridge.OpenFileInEditor(FilePath path) {
			Dispatcher.Invoke(new Action(() => OpenFileInEditor(path)));
		}

		string[] IShellBridge.OtherDocumentPaths(IDocumentEditor owner) {
			var paths = new List<string>();
			foreach (ComboBoxItem entry in _Documents.Items) {
				var editor = (Editor.EditorPage)entry.Tag;
				if (editor != owner) {
					paths.Add(editor.DocumentPath);
					paths.Add(editor.PdfPath);
				}
			}
			if (_Pages.TryGetValue(Function.Inspector, out var page)
				&& page is Inspector.InspectorPage inspector) {
				if (inspector != owner) {
					paths.Add(inspector.DocumentPath);
					paths.Add(inspector.PendingPath);
				}
				paths.Add(inspector.RecoveryPath);
			}
			paths.RemoveAll(String.IsNullOrEmpty);
			return paths.ToArray();
		}

		/// <summary>把左侧导航切换到指定功能页。</summary>
		/// <param name="function">目标功能。</param>
		void SelectFunction(Function function) {
			if (_Closing || HasFileTask) {
				return;
			}
			if (function is Function.Options or Function.CustomizeToolbar) {
				ExecutePageCommand(function == Function.Options ? Commands.AppOptions : Commands.CustomizeToolbar);
				return;
			}
			if (function == Function.InfoFileOptions) {
				Dialogs.InfoOptionsDialog.Edit(this);
				return;
			}
			if (function == Function.MergerOptions) {
				Dialogs.PatcherOptionsDialog.EditMerger(this);
				return;
			}
			if (function == Function.PatcherOptions) {
				if (ActivePage is Pages.PatcherPage patcher) patcher.ShowOptions();
				else if (ActivePage is Pages.InfoExchangePage info) info.ShowOptions();
				else Dialogs.PatcherOptionsDialog.Edit(this, null);
				return;
			}
			foreach (var obj in _Navigation.Items) {
				if (obj is NavigationItem item && item.Function == function) {
					if (!ReferenceEquals(_Navigation.SelectedItem, obj)) {
						_Navigation.SelectedItem = obj;
					}
					else if (function != Function.Editor && !_Pages.ContainsKey(function)) {
						_Navigation.SelectedItem = null;
						_Navigation.SelectedItem = obj;
					}
					return;
				}
			}
		}

		/// <summary>在书签编辑器中打开指定文件。</summary>
		/// <param name="path">文件路径。</param>
		void OpenFileInEditor(FilePath path) {
			if (_Closing) {
				return;
			}
			if (HasFileTask) {
				// 第二实例已经交出了文件路径，等当前任务完成后再打开。
				if (!path.IsEmpty) {
					_PendingOpens.Enqueue(path);
				}
				return;
			}
			if (path.IsEmpty) {
				SelectFunction(Function.Editor);
				CurrentEditor.ExecuteCommand(Commands.Open);
				return;
			}
			string full = System.IO.Path.GetFullPath(path.ToFullPath());
			foreach (ComboBoxItem entry in _Documents.Items) {
				var editor = (Editor.EditorPage)entry.Tag;
				if (String.Equals(editor.DocumentPath, full, StringComparison.OrdinalIgnoreCase)) {
					_Documents.SelectedItem = entry;
					SelectFunction(Function.Editor);
					return;
				}
			}
			if (CurrentEditor == null || !String.IsNullOrEmpty(CurrentEditor.DocumentPath) || CurrentEditor.IsBusy || CurrentEditor.IsDirty) {
				AddEditor();
			}
			SelectFunction(Function.Editor);
			try {
				CurrentEditor.OpenDocument(full);
			}
			catch (Exception ex) {
				Common.Dialogs.ShowError("加载信息文件时出现错误", ex);
			}
		}

		void IShellBridge.ReportSave(Tracker.Category category, string message) {
			_Log.Append(category, message);
			_StatusText.Text = category switch {
				Tracker.Category.Alert => "保存成功",
				Tracker.Category.Notice => "已取消保存",
				_ => "保存失败"
			};
		}

		Editor.EditorPage CurrentEditor => (_Documents.SelectedItem as ComboBoxItem)?.Tag as Editor.EditorPage;

		void AddEditor() {
			var editor = new Editor.EditorPage();
			editor.RecognitionFinished += OpenPendingFiles;
			var entry = new ComboBoxItem { Content = "未打开文档", Tag = editor };
			editor.DocumentChanged += DocumentChanged;
			editor.DocumentChanged += (_, args) => entry.Content = args.Path ?? "未打开文档";
			_Documents.Items.Add(entry);
			_Documents.SelectedItem = entry;
		}

		void Documents_SelectionChanged(object sender, SelectionChangedEventArgs e) {
			if (CurrentEditor != null && _Navigation.SelectedItem is NavigationItem { Function: Function.Editor }) {
				ShowEditor();
			}
		}

		void ShowEditor() {
			ActivatePage(CurrentEditor);
		}

		void CloseDocument_Click(object sender, RoutedEventArgs e) {
			if (CurrentEditor != null) {
				RequestClose(CurrentEditor);
			}
		}

		void RemoveCurrentEditor() {
			int index = _Documents.SelectedIndex;
			_Documents.Items.RemoveAt(index);
			if (_Documents.Items.Count == 0) {
				AddEditor();
			}
			else {
				_Documents.SelectedIndex = Math.Min(index, _Documents.Items.Count - 1);
			}
		}
		#endregion

		#region 后台任务事件
		bool IsWorkerBusy => _SaveWorker?.IsBusy == true;
		BackgroundWorker IShellBridge.PrepareSaveWorker() => PrepareSaveWorker();
		BackgroundWorker PrepareSaveWorker() {
			if (IsWorkerBusy || _Runner.IsBusy) throw new InvalidOperationException("已有任务正在运行。");
			_SaveWorker?.Dispose();
			var worker = new BackgroundWorker { WorkerReportsProgress = true, WorkerSupportsCancellation = true };
			worker.DoWork += (_, _) => {
				AppContext.Abort = worker.CancellationPending;
				worker.ReportProgress(0);
				FileHelper.ResetOverwriteMode();
			};
			worker.ProgressChanged += (_, e) => HandleShellEvent(ShellEventArgs.FromProgress(e));
			worker.RunWorkerCompleted += SaveWorkerCompleted;
			Tracker.SetWorker(worker);
			return _SaveWorker = worker;
		}

		void SaveWorkerCompleted(object sender, RunWorkerCompletedEventArgs e) {
			if (ShellEventArgs.Completion(e) is { } result) {
				HandleShellEvent(result);
			}
			HandleShellEvent(new ShellEventArgs(ShellEventKind.Finished, 0, Tracker.Category.Message, null));
		}

		int _Succeeded, _Skipped;
		bool _Failed, _Cancelled, _CancellationLogged;

		void ResetProgress() {
			_Succeeded = _Skipped = 0;
			_Failed = _Cancelled = _CancellationLogged = false;
			_Progress.Value = _TotalProgress.Value = 0;
			_Progress.Maximum = _TotalProgress.Maximum = 1;
			_ProgressPanel.Visibility = _TotalPanel.Visibility = Visibility.Collapsed;
		}

		void FinishProgress() {
			if (_Cancelled && !_CancellationLogged) {
				_Log.Append(Tracker.Category.Notice, "已经取消操作。");
			}
			var state = _Cancelled ? "已取消"
				: _Failed ? (_Succeeded > 0 ? "部分失败" : "失败")
				: _Skipped > 0 ? (_Succeeded > 0 ? "部分跳过" : "全部跳过")
				: _Succeeded > 0 ? "成功" : "未完成";
			_StatusText.Text = state == "成功" ? $"成功：共 {_Succeeded} 项" : $"{state}：成功 {_Succeeded}，跳过 {_Skipped}";
			_Log.Append(_Failed ? Tracker.Category.Error : Tracker.Category.Notice, _StatusText.Text);
		}

		void HandleShellEvent(ShellEventArgs e) {
			switch (e.Kind) {
				case ShellEventKind.Started:
					if (_beforeFullScreen != null) ToggleFullScreen();
					// 两类任务共用 Tracker，执行时避免其他页面启动第二个任务。
					SetActionsEnabled(false);
					_Log.Clear();
					_LogPanel.Height = 160;
					_LogPanel.Visibility = Visibility.Visible;
					ResetProgress();
					_CancelButton.IsEnabled = !AppContext.Abort;
					_CancelButton.Content = "取消";
					_CancelButton.Visibility = Visibility.Visible;
					_StatusText.Text = AppContext.Abort ? "正在取消…" : "正在处理…";
					break;
				case ShellEventKind.ProgressGoal:
					_Progress.Maximum = Math.Max(1, e.Value);
					_Progress.Value = 0;
					_ProgressPanel.Visibility = e.Value > 0 ? Visibility.Visible : Visibility.Collapsed;
					_CurrentCount.Text = $"0/{_Progress.Maximum}";
					break;
				case ShellEventKind.Progress:
				case ShellEventKind.ProgressDelta:
					var value = e.Kind == ShellEventKind.Progress ? e.Value : _Progress.Value + e.Value;
					_Progress.Value = Math.Min(_Progress.Maximum, Math.Max(0, value));
					_CurrentCount.Text = $"{_Progress.Value}/{_Progress.Maximum}";
					break;
				case ShellEventKind.Succeeded:
					_Succeeded++;
					goto case ShellEventKind.TotalDelta;
				case ShellEventKind.Skipped:
					_Skipped++;
					goto case ShellEventKind.TotalDelta;
				case ShellEventKind.Failed:
					_Failed = true;
					break;
				case ShellEventKind.Cancelled:
					_Cancelled = true;
					break;
				case ShellEventKind.TotalDelta:
					_TotalProgress.Value = Math.Min(_TotalProgress.Maximum, _TotalProgress.Value + e.Value);
					_TotalCount.Text = $"{_TotalProgress.Value}/{_TotalProgress.Maximum}";
					break;
				case ShellEventKind.TotalGoal:
					_TotalProgress.Maximum = Math.Max(1, e.Value);
					_TotalProgress.Value = 0;
					_TotalPanel.Visibility = e.Value > 0 ? Visibility.Visible : Visibility.Collapsed;
					_TotalCount.Text = $"0/{_TotalProgress.Maximum}";
					break;
				case ShellEventKind.Message:
					_Failed |= e.Category == Tracker.Category.Error;
					_CancellationLogged |= e.Message == "已经取消操作。";
					_Log.Append(e.Category, e.Message);
					break;
				case ShellEventKind.Finished:
					SetActionsEnabled(true);
					_CancelButton.Visibility = Visibility.Collapsed;
					_CancelButton.Content = "取消";
					// 编辑器在后续界面回调中提交文件，提交后才由 ReportSave 报告结果。
					if (CurrentEditor?.IsSaving == true && !_Failed && !_Cancelled) {
						_StatusText.Text = "正在保存…";
					}
					else {
						FinishProgress();
					}
					_Log.Complete();
					break;
			}
		}
		#endregion
	}
}
