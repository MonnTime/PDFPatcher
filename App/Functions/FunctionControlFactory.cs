using System;
using PDFPatcher.Functions.Editor;

namespace PDFPatcher.Functions
{
	/// <summary>
	/// 旧 WinForms 功能页的创建工厂。过渡期由 WPF 外壳调用。
	/// 某个页面迁移到 WPF 后，从此处删除对应的分支即可。
	/// </summary>
	internal static class FunctionControlFactory
	{
		/// <summary>编辑器类页面中的文档路径变化时触发。</summary>
		public static event EventHandler<DocumentChangedEventArgs> DocumentChanged;

		/// <summary>创建指定的旧 WinForms 功能页。没有旧页面的功能返回 null。</summary>
		/// <param name="function">功能枚举值。</param>
		/// <returns>旧功能页控件；没有对应旧页面时为 null。</returns>
		public static FunctionControl Create(Function function) {
			switch (function) {
				case Function.Patcher: return new PatcherControl();
				case Function.Merger: return new MergerControl();
				case Function.BookmarkGenerator: return new AutoBookmarkControl();
				case Function.InfoExchanger: return new InfoExchangerControl();
				case Function.ExtractPages: return new ExtractPageControl();
				case Function.ExtractImages: return new ExtractImageControl();
				case Function.Ocr: return new OcrControl();
				case Function.RenderPages: return new RenderImageControl();
				case Function.Rename: return new RenameControl();
				case Function.Editor:
					var editor = new EditorControl();
					editor.DocumentChanged += DocumentChanged;
					return editor;
				case Function.Inspector:
					var inspector = new DocumentInspectorControl();
					inspector.DocumentChanged += DocumentChanged;
					return inspector;
				// FrontPage、About、Options 以及各类 *Options 对话框没有旧页面，由 WPF 外壳直接处理
				default: return null;
			}
		}
	}
}
