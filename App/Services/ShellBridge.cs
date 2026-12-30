using PDFPatcher.Common;

namespace PDFPatcher.Services
{
	/// <summary>
	/// WPF 外壳向旧页面提供的桥接服务。
	/// </summary>
	internal interface IShellBridge
	{
		bool IsTaskBusy { get; }
		Functions.FunctionControl ActiveFunction { get; }
		void ExecutePageCommand(string command);
		void BeginFileLoad(System.Action cancel, int total);
		void FileLoaded(bool added);
		void EndFileLoad(bool cancelled, System.Exception error);
		/// <summary>切换到指定功能页。</summary>
		/// <param name="function">目标功能。</param>
		void NavigateTo(Function function);
		/// <summary>在书签编辑器中打开 PDF 文件。</summary>
		/// <param name="path">文件路径。</param>
		void OpenFileInEditor(FilePath path);
		string[] OtherDocumentPaths(Functions.IDocumentEditor owner);
		void ReportSave(Tracker.Category category, string message);
		/// <summary>设置状态栏文字。</summary>
		/// <param name="text">文字内容。</param>
		void SetStatusText(string text);
	}
}
