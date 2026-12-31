using System.Xml.Serialization;

namespace PDFPatcher
{
	public enum SavedWindowState { Normal = 0, Minimized = 1, Maximized = 2 }

	public class WindowStatus
	{
		[XmlAttribute("状态")]
		public SavedWindowState State { get; set; }

		[XmlAttribute("左")]
		public int Left { get; set; }

		[XmlAttribute("上")]
		public int Top { get; set; }

		[XmlAttribute("宽")]
		public int Width { get; set; }

		[XmlAttribute("高")]
		public int Height { get; set; }

		public int Right => Left + Width;
		public int Bottom => Top + Height;

		public WindowStatus() {}
	}
}
