using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PDFPatcher.Views.Dialogs;

// net48 没有 WPF 目录和颜色选择框。所有原生窗口都归属于调用方的可见窗口。
internal static class NativeDialogs
{
	internal static string SelectFolder(Window owner, string title, string initial = null) {
		IFileDialog dialog = null;
		IShellItem folder = null, result = null;
		try {
			dialog = (IFileDialog)new FileOpenDialog();
			dialog.GetOptions(out uint flags);
			const uint pickFolders = 0x20, fileSystem = 0x40, noChangeDir = 8, pathMustExist = 0x800;
			dialog.SetOptions(flags | pickFolders | fileSystem | noChangeDir | pathMustExist);
			dialog.SetTitle(title);
			if (Directory.Exists(initial)) {
				var iid = typeof(IShellItem).GUID;
				SHCreateItemFromParsingName(Path.GetFullPath(initial), IntPtr.Zero, ref iid, out folder);
				dialog.SetFolder(folder);
			}
			int hr = dialog.Show(new WindowInteropHelper(owner).Handle);
			if (hr == unchecked((int)0x800704C7)) return null; // ERROR_CANCELLED
			Marshal.ThrowExceptionForHR(hr);
			dialog.GetResult(out result);
			result.GetDisplayName(0x80058000, out string path); // SIGDN_FILESYSPATH
			return path;
		}
		catch (Exception ex) {
			Common.Dialogs.ShowError("无法选择文件夹", ex);
			return null;
		}
		finally {
			if (result != null) Marshal.ReleaseComObject(result);
			if (folder != null) Marshal.ReleaseComObject(folder);
			if (dialog != null) Marshal.ReleaseComObject(dialog);
		}
	}

	[ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
	class FileOpenDialog { }

	// 仅声明用到的 vtable 前缀，保留中间方法的槽位。
	[ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IFileDialog
	{
		[PreserveSig] int Show(IntPtr owner);
		void SetFileTypes(uint count, IntPtr types);
		void SetFileTypeIndex(uint index);
		void GetFileTypeIndex(out uint index);
		void Advise(IntPtr events, out uint cookie);
		void Unadvise(uint cookie);
		void SetOptions(uint flags);
		void GetOptions(out uint flags);
		void SetDefaultFolder(IShellItem item);
		void SetFolder(IShellItem item);
		void GetFolder(out IShellItem item);
		void GetCurrentSelection(out IShellItem item);
		void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
		void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
		void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
		void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
		void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
		void GetResult(out IShellItem item);
	}

	[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IShellItem
	{
		void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr value);
		void GetParent(out IShellItem item);
		void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
	static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

	internal static unsafe Color? SelectColor(Window owner, Color initial, bool fullOpen = false) {
		int* palette = stackalloc int[16];
		for (int i = 0; i < 16; i++) palette[i] = 0xFFFFFF;
		var data = new ColorChoice {
			Size = sizeof(ColorChoice), Owner = new WindowInteropHelper(owner).Handle,
			Rgb = ColorTranslator.ToWin32(initial), Colors = (IntPtr)palette,
			Flags = 1 | (fullOpen ? 2 : 0) // CC_RGBINIT | CC_FULLOPEN
		};
		if (ChooseColorW(ref data)) return ColorTranslator.FromWin32(data.Rgb);
		int error = CommDlgExtendedError();
		if (error != 0) Common.Dialogs.ShowError("无法选择颜色", new Win32Exception(error));
		return null;
	}

	[StructLayout(LayoutKind.Sequential)]
	struct ColorChoice
	{
		public int Size;
		public IntPtr Owner, Instance;
		public int Rgb;
		public IntPtr Colors;
		public int Flags;
		public IntPtr Data, Hook, Template;
	}
	[DllImport("comdlg32.dll", ExactSpelling = true)]
	static extern bool ChooseColorW(ref ColorChoice data);
	[DllImport("comdlg32.dll")]
	static extern int CommDlgExtendedError();
}
