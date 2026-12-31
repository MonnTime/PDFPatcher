using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using PDFPatcher.Common;
using PDFPatcher.Functions;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.Views.Inspector;
using Dialogs = PDFPatcher.Common.Dialogs;

public partial class InspectorPage : UserControl, IDocumentEditor, IDisposable
{
	PdfPathDocument _pdf;
	string _Version;
	public string DocumentPath { get; private set; }
	internal string PendingPath { get; private set; }
	internal string RecoveryPath { get; private set; }
	public bool IsBusy => PendingPath != null;
	public bool IsDirty { get; private set; }
	public event EventHandler<DocumentChangedEventArgs> DocumentChanged;
	public event EventHandler Deselected;

	public InspectorPage() {
		InitializeComponent();
		UpdateActions();
	}

	internal void OnDeselected() {
		FinishEditing();
		Deselected?.Invoke(this, EventArgs.Empty);
	}

	void ToolClick(object sender, RoutedEventArgs e) {
		if (e.OriginalSource is Button { Tag: string command }) ExecuteCommand(command);
	}

	void PageKey(object sender, KeyEventArgs e) {
		if (e.OriginalSource is TextBox && e.Key != Key.S) return;
		string command = (Keyboard.Modifiers, e.Key) switch {
			(ModifierKeys.Control, Key.O) => Commands.Open,
			(ModifierKeys.Control, Key.S) => Commands.Action,
			(ModifierKeys.Control, Key.C) => Commands.Copy,
			(ModifierKeys.Control, Key.A) => Commands.SelectAllItems,
			(ModifierKeys.None, Key.Delete) => Commands.Delete,
			_ => null
		};
		if (command == null) return;
		e.Handled = true;
		ExecuteCommand(command);
	}

	public void ExecuteCommand(string command, params string[] paths) {
		if (IsBusy || AppContext.Shell.IsTaskBusy || !FinishEditing()) return;
		try {
			switch (command) {
				case Commands.Open:
					var dialog = new OpenFileDialog { Filter = Constants.FileExtensions.PdfFilter, Title = "打开 PDF 文件" };
					if (dialog.ShowDialog(Window.GetWindow(this)) == true) Open(dialog.FileName);
					break;
				case Commands.OpenFile: Open(paths.FirstOrDefault()); break;
				case Commands.RecentFiles: Recent(); break;
				case Commands.Action: SaveDocument(); break;
				case Commands.Copy:
					var text = String.Join(Environment.NewLine, SelectedObjects().Select(n => $"{n.Name}\t{n.LiteralValue}\t{n.Description}"));
					if (text.Length != 0) Clipboard.SetText(text);
					break;
				case Commands.Delete when _Delete.IsEnabled:
					var node = Current;
					if (Dialogs.ConfirmYesNo($"删除“{node.Name}”？此操作无法撤销。")) DeleteNode(node);
					break;
				case "Add" when _Add.IsEnabled: AddChildNode(Current); break;
				case "View" when _View.IsEnabled: ViewStream(Current); break;
				case "Stream" when _Stream.IsEnabled: ShowMenu(_Stream); break;
				case "Xml" when _pdf != null: ExportXml(); break;
				default: ChangeSelection(command, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
			}
		}
		catch (Exception ex) { Dialogs.ShowError("探查器操作失败", ex); }
	}

	void FileDrag(object sender, DragEventArgs e) {
		if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
		e.Handled = true;
		e.Effects = DragDropEffects.None;
		if (IsBusy || AppContext.Shell.IsTaskBusy || (e.AllowedEffects & DragDropEffects.Copy) == 0
			|| e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files || !ValidFile(files[0])) return;
		e.Effects = DragDropEffects.Copy;
		if (e.RoutedEvent == PreviewDropEvent) ExecuteCommand(Commands.OpenFile, files);
	}

	static bool ValidFile(string path) => File.Exists(path) && path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

	static void ShowMenu(Button button) {
		button.ContextMenu.PlacementTarget = button;
		button.ContextMenu.Placement = PlacementMode.Bottom;
		button.ContextMenu.IsOpen = true;
	}

	void Recent() {
		var menu = new ContextMenu();
		foreach (var path in AppContext.Recent.SourcePdfFiles) {
			var item = new MenuItem { Header = new TextBlock { Text = FileHelper.GetEllipticPath(path, 60) }, ToolTip = path };
			AutomationProperties.SetName(item, path);
			item.Click += (_, _) => ExecuteCommand(Commands.OpenFile, path);
			menu.Items.Add(item);
		}
		if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "暂无记录", IsEnabled = false });
		_Recent.ContextMenu = menu;
		ShowMenu(_Recent);
	}

	static (PdfPathDocument Document, string Version) Read(string path) {
		using var held = File.OpenRead(path);
		var version = InspectorXmlExport.Version(held);
		return (new PdfPathDocument(path), version);
	}

	async void Open(string path) {
		if (!ValidFile(path)) { Dialogs.ShowError("请选择存在的 PDF 文件。"); return; }
		if (IsDirty) {
			var answer = DocumentChanges.Ask(this);
			if (answer == null || answer.Value && !SaveDocument()) return;
		}
		PendingPath = Path.GetFullPath(path);
		IsEnabled = false;
		_Message.Text = "正在打开：" + PendingPath;
		try {
			var loaded = await Task.Run(() => Read(PendingPath));
			Attach(PendingPath, loaded);
		}
		catch (Exception ex) {
			_Message.Text = "打开失败：" + PendingPath + "。请点击“打开”或重新拖入 PDF 文件。";
			Dialogs.ShowError("打开 PDF 文件时遇到错误", ex);
		}
		finally {
			PendingPath = null;
			IsEnabled = true;
			UpdateActions();
		}
	}

	void Attach(string path, (PdfPathDocument Document, string Version) loaded, string recovery = null) {
		Release();
		(_pdf, _Version) = loaded;
		DocumentPath = path;
		RecoveryPath = recovery;
		IsDirty = recovery != null;
		SetRoots();
		AppContext.RecentItems.AddHistoryItem(AppContext.Recent.SourcePdfFiles, path);
		_Message.Text = recovery == null ? path : "暂从恢复副本读取，请重新保存：" + recovery;
		DocumentChanged?.Invoke(this, new DocumentChangedEventArgs(path));
	}

	internal bool FinishEditing() => _Grid.CommitEdit(DataGridEditingUnit.Cell, true) && _Grid.CommitEdit(DataGridEditingUnit.Row, true);
	bool IDocumentEditor.FinishEditing() => FinishEditing();
	void IDocumentEditor.SaveForClose() => SaveDocument();
	void IDocumentEditor.CloseDocument() => _pdf?.Document.CloseFile();
	void IDocumentEditor.Reopen() => _pdf?.Document.Reopen();

	string ChooseTarget(string title, string name, string filter, Window owner = null) {
		var dialog = new SaveFileDialog {
			Title = title, FileName = name, Filter = filter, AddExtension = true, OverwritePrompt = false,
			DefaultExt = Path.GetExtension(name), InitialDirectory = Path.GetDirectoryName(DocumentPath)
		};
		return dialog.ShowDialog(owner ?? Window.GetWindow(this)) == true ? dialog.FileName : null;
	}

	bool SaveDocument() {
		if (_pdf == null || IsBusy || !FinishEditing()) return false;
		var path = ChooseTarget("保存 PDF 文件", Path.GetFileName(FileHelper.GetNewFileNameFromSourceFile(DocumentPath, ".pdf")), Constants.FileExtensions.PdfFilter);
		return path != null && SaveTo(path);
	}

	internal bool SaveTo(string path) {
		try {
			if (_pdf == null || IsBusy || !FinishEditing()) return false;
			using var save = DocumentSave.Confirm(this, DocumentPath, path, true);
			if (save == null) return false;
			save.Generate(n => _pdf.Document.Save(n, new MuPDF.WriterOptions {
				UseObjectStreams = AppContext.Patcher.FullCompression, CompressImages = true,
				CompressFonts = true, CompressionMode = MuPDF.CompressionMode.ZLib
			}), _pdf.PageCount, () => false);
			string version;
			using (var held = File.OpenRead(save.Temporary)) version = InspectorXmlExport.Version(held);
			if (save.InPlace) {
				using (var original = File.OpenRead(DocumentPath)) {
					if (_Version != InspectorXmlExport.Version(original)) throw new IOException("原文件已变化，请另存到新位置。");
				}
			}
			if (save.InPlace && RecoveryPath == null) {
				Release();
				try { save.Commit(); }
				catch {
					var recovery = save.TakeTemporary();
					var originalVersion = _Version;
					try {
						Attach(DocumentPath, Read(recovery), recovery);
						_Version = originalVersion;
					}
					catch (Exception ex) {
						RecoveryPath = recovery;
						_Message.Text = "请保留恢复副本：" + recovery;
						throw new IOException("无法重载，请保留恢复副本：" + recovery, ex);
					}
					throw;
				}
			}
			else save.Commit();
			try {
				var loaded = Read(save.Target);
				if (loaded.Version != version) {
					loaded.Document.Close();
					throw new IOException("保存后文件已改变。");
				}
				Attach(save.Target, loaded);
				return true;
			}
			catch (Exception ex) { throw new IOException("PDF 已写入，但重载失败，请检查：" + save.Target, ex); }
		}
		catch (Exception ex) { Dialogs.ShowError("保存文件时出错", ex); return false; }
	}

	void ExportXml() {
		var plan = new InspectorXmlExport(_pdf, SelectedObjects());
		if (!Dialogs.ConfirmYesNo("结构 XML 仅供分析，可能包含文件路径、隐藏内容和关联资源。是否继续？")) return;
		if (IsDirty) {
			if (!Dialogs.ConfirmYesNo("请先保存 PDF 并重新载入，再导出所选结构。是否保存？")) return;
			var before = _pdf;
			if (!SaveDocument()) {
				if (_pdf != null && _pdf != before && RecoveryPath != null) RestoreSelection(plan.Resolve(_pdf));
				return;
			}
			RestoreSelection(plan.Resolve(_pdf));
		}
		var expected = plan.Resolve(_pdf);
		var document = _pdf;
		var path = ChooseTarget("导出所选结构", Path.GetFileNameWithoutExtension(DocumentPath) + ".xml", "结构 XML (*.xml)|*.xml");
		if (path != null && plan.Save(this, _Version, path, () => _pdf == document && expected.SequenceEqual(SelectedObjects())))
			_Message.Text = "已导出结构 XML：" + path;
	}

	void Release() {
		ClearTree();
		bool loaded = _pdf != null;
		_pdf?.Close();
		_pdf = null;
		if (RecoveryPath != null && loaded) {
			try { File.Delete(RecoveryPath); }
			catch (Exception ex) { Dialogs.ShowError("无法删除恢复副本：" + RecoveryPath, ex); }
			RecoveryPath = null;
		}
	}

	public void Dispose() => Release();
}
