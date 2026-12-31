using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PDFPatcher.Functions;
using PDFPatcher.Services;
using PDFPatcher.ViewModels;
using PDFPatcher.Views.Controls;

namespace PDFPatcher.Views;

public partial class MainWindow
{
	bool _Closing, _ReadyToExit;

	bool HasFileTask => _Runner.IsBusy || _LegacyMainForm.IsWorkerBusy || _CancelFileLoad != null
		|| _Documents.Items.Cast<ComboBoxItem>().Any(i => i.Tag is Editor.EditorPage { IsRecognizing: true })
		|| _Pages.Values.Any(p => p is LegacyPageHost { Page.IsAddingFiles: true }
			or Pages.PdfListPage { IsAddingFiles: true } or Pages.MergerPage { IsAddingFiles: true });

	bool HasWork(IDocumentEditor[] documents) => HasFileTask || documents.Any(d => d.IsBusy);

	bool IShellBridge.IsTaskBusy => HasFileTask
		|| _Documents.Items.Cast<ComboBoxItem>().Any(i => i.Tag is Editor.EditorPage { IsBusy: true })
		|| _Pages.Values.Any(p => p is Inspector.InspectorPage { IsBusy: true });

	async Task WaitForWork(IDocumentEditor[] documents) {
		// BackgroundWorker 在进入完成回调之前就会清除 IsBusy。等提交、清理和界面通知都已返回。
		do {
			while (HasWork(documents)) {
				await Task.Delay(30);
			}
			await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		} while (HasWork(documents));
	}

	async Task<bool> FinishWork(IDocumentEditor[] documents) {
		if (!HasWork(documents)) {
			return true;
		}
		var saving = documents.OfType<Editor.EditorPage>().FirstOrDefault(e => e.IsSaving);
		var wait = Common.Dialogs.ConfirmYesNoCancel("任务尚未结束，是否等待完成后关闭？\n是：等待完成；否：请求取消任务并等待清理；取消：返回窗口。\n不支持取消的加载操作将等待完成。");
		if (wait == null) {
			return false;
		}
		if (!wait.Value) foreach (var editor in documents.OfType<Editor.EditorPage>()) editor.CancelOcr();
		if (!wait.Value && (_Runner.IsBusy || _LegacyMainForm.IsWorkerBusy || _CancelFileLoad != null)) {
			CancelButton_Click(this, null);
		}
		await WaitForWork(documents);
		return saving == null || !saving.IsDirty;
	}

	async Task<bool> ResolveChanges(IDocumentEditor document, IDocumentEditor[] documents) {
		if (!document.FinishEditing()) {
			return false;
		}
		if (!document.IsDirty) {
			return true;
		}
		var save = DocumentChanges.Ask(document);
		if (save != true) {
			// 放弃只对本次关闭有效。后续文档取消时，之前的修改仍须保留。
			return save == false;
		}
		document.SaveForClose();
		await WaitForWork(documents);
		return !document.IsDirty;
	}

	static Task StopRendering(Editor.EditorPage editor) {
		var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		editor.CloseWhenIdle(() => stopped.SetResult(true));
		return stopped.Task;
	}

	// single 为 null 时退出整个程序；单文档关闭也须等待正在使用它的后台任务。
	async void RequestClose(object single) {
		if (_Closing) {
			return;
		}
		_Closing = true;
		var root = (UIElement)Content;
		try {
			root.IsEnabled = false;
			// 先让原来的 Closing 事件返回，避免在关闭事件内再次调用 Close。
			await Dispatcher.Yield(DispatcherPriority.Normal);
			var editors = _Documents.Items.Cast<ComboBoxItem>().Select(i => (Editor.EditorPage)i.Tag).ToArray();
			var hosts = _Pages.Values.OfType<LegacyPageHost>().ToArray();
			var inspectors = _Pages.Values.OfType<Inspector.InspectorPage>().ToArray();
			var documents = editors.Cast<IDocumentEditor>().Concat(inspectors).ToArray();
			if (!await FinishWork(documents)) {
				return;
			}
			foreach (var document in documents) {
				if ((single == null || single == document) && !await ResolveChanges(document, documents)) {
					return;
				}
			}
			if (single is Editor.EditorPage current) {
				if (CurrentEditor != current) {
					return;
				}
				await StopRendering(current);
				RemoveCurrentEditor();
				current.Dispose();
				return;
			}
			if (single != null) {
				if (ActivePage != single || _Navigation.SelectedItem is not NavigationItem item) return;
				if (single is not IDocumentEditor && item.Function != Function.About
					&& !Common.Dialogs.ConfirmYesNo($"关闭“{item.Title}”并放弃本页尚未提交的输入和列表？")) return;
				_Navigation.SelectedItem = _Navigation.Items.Cast<NavigationItem>().Single(n => n.Function == Function.Editor);
				_Pages.Remove(item.Function);
				if (single is Inspector.InspectorPage inspector) inspector.DocumentChanged -= DocumentChanged;
				(single as IDisposable)?.Dispose();
				return;
			}
			await Task.WhenAll(editors.Select(StopRendering));
			_ReadyToExit = true;
			Closed += (_, _) => {
				foreach (var editor in editors) editor.Dispose();
				foreach (var inspector in inspectors) inspector.Dispose();
				foreach (var host in hosts) {
					host.Dispose();
				}
			};
			Close();
		}
		catch (Exception ex) {
			_ReadyToExit = false;
			Common.Dialogs.ShowError("关闭失败，请检查未保存的文档。", ex);
		}
		finally {
			if (!_ReadyToExit) {
				root.IsEnabled = true;
				_Closing = false;
				OpenPendingFiles();
			}
		}
	}
}
