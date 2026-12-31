using PDFPatcher.Common;
using PDFPatcher.Functions;

namespace PDFPatcher.Services;

internal static class DocumentChanges
{
	internal static bool? Ask(IDocumentEditor document) {
		var name = document is Functions.Editor.IEditView ? "书签编辑器" : "结构探查器";
		return Dialogs.ConfirmYesNoCancel($"{name}中的文档“{document.DocumentPath}”有未保存的修改。是否保存？\n是：保存；否：放弃修改；取消：返回文档。");
	}
}
