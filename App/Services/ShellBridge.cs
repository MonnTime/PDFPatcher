using PDFPatcher.Common;

namespace PDFPatcher.Services
{
	/// <summary>
	/// 主窗口向页面和保存服务提供的任务、命令与文档保护接口。
	/// </summary>
	internal interface IShellBridge
	{
		bool IsTaskBusy { get; }
		System.ComponentModel.BackgroundWorker PrepareSaveWorker();
		void ExecutePageCommand(string command);
		void BeginFileLoad(System.Action cancel, int total);
		void FileLoaded(bool added);
		void EndFileLoad(bool cancelled, System.Exception error);
		/// <summary>在书签编辑器中打开 PDF 文件。</summary>
		/// <param name="path">文件路径。</param>
		void OpenFileInEditor(FilePath path);
		string[] OtherDocumentPaths(Functions.IDocumentEditor owner);
		void ReportSave(Tracker.Category category, string message);
	}
}
