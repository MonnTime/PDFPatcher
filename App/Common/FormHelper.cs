using System;
using System.Drawing;
using System.Runtime.InteropServices;
using CLR;

namespace PDFPatcher.Common
{
	static class FormHelper
	{
		public const int ProcMsg = 0x004A;
		[DllImport("user32.dll")]
		static extern short GetKeyState(int key);
		public static bool IsCtrlKeyDown => GetKeyState(0x11) < 0;
		public static bool IsShiftKeyDown => GetKeyState(0x10) < 0;

		public static bool IsEmptyOrTransparent(this Color color) {
			return color.IsEmpty || color.A == 0;
		}
		public static Point Round(this PointF point) {
			return new Point(point.X.ToInt32(), point.Y.ToInt32());
		}
		public static RectangleF Union(this RectangleF rectangle, RectangleF other) {
			return RectangleF.FromLTRB(
				Math.Min(rectangle.Left, other.Left),
				Math.Min(rectangle.Top, other.Top),
				Math.Max(rectangle.Right, other.Right),
				Math.Max(rectangle.Bottom, other.Bottom)
				);
		}
		public static Point Transpose(this Point point, int x, int y) {
			return new Point(point.X + x, point.Y + y);
		}
		public static Point Transpose(this Point point, Point transpose) {
			return new Point(point.X + transpose.X, point.Y + transpose.Y);
		}

		public static int SendCopyDataMessage(this System.Diagnostics.Process process, string text) {
			var s = new CopyDataStruct(text);
			try {
				return SendMessage(process.MainWindowHandle, ProcMsg, IntPtr.Zero, ref s);
			}
			finally {
				s.Dispose();
			}
		}
		public static string GetCopyDataContent(IntPtr parameter) {
			if (parameter == IntPtr.Zero) return null;
			var data = Marshal.PtrToStructure<CopyDataStruct>(parameter);
			// 相对路径转成绝对路径后，消息可能长于原命令行。
			if (data.lpData == IntPtr.Zero || data.cbData < 2 || data.cbData > 16 * 1024 * 1024 || (data.cbData & 1) != 0)
				return null;
			var text = Marshal.PtrToStringUni(data.lpData, data.cbData / 2);
			return text[text.Length - 1] == '\0' ? text.Substring(0, text.Length - 1) : text;
		}

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		static extern int SendMessage(IntPtr hwnd, int message, IntPtr sender, ref CopyDataStruct data);

		[StructLayout(LayoutKind.Sequential)]
		struct CopyDataStruct(string text) : IDisposable
		{
			readonly IntPtr dwData = (IntPtr)1;
			internal readonly int cbData = (text.Length + 1) * 2;
			internal IntPtr lpData = Marshal.StringToBSTR(text);

			public void Dispose() {
				Marshal.FreeBSTR(lpData);
				lpData = IntPtr.Zero;
			}
		}
	}
}
