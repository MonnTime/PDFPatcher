namespace PDFPatcher.Functions
{
	/// <summary>
	/// 旧 WinForms 功能页的创建工厂。过渡期由 WPF 外壳调用。
	/// 某个页面迁移到 WPF 后，从此处删除对应的分支即可。
	/// </summary>
	internal static class FunctionControlFactory
	{
		/// <summary>创建指定的旧 WinForms 功能页。没有旧页面的功能返回 null。</summary>
		/// <param name="function">功能枚举值。</param>
		/// <returns>旧功能页控件；没有对应旧页面时为 null。</returns>
		public static FunctionControl Create(Function function) => null;
	}
}
