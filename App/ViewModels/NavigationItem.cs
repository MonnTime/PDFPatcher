namespace PDFPatcher.ViewModels
{
	/// <summary>左侧导航栏中的一个条目。</summary>
	internal sealed class NavigationItem
	{
		/// <summary>显示文字。</summary>
		public string Title { get; }
		/// <summary>对应的功能。</summary>
		public Function Function { get; }
		/// <summary>Segoe Fluent Icons 字体的字形代码。</summary>
		public string IconGlyph { get; }
		/// <summary>所属分组的名称。</summary>
		public string Group { get; }

		public NavigationItem(string group, string title, Function function, string iconGlyph) {
			Group = group;
			Title = title;
			Function = function;
			IconGlyph = iconGlyph;
		}
	}
}
