using System;
using System.Windows;
using System.Windows.Interop;

namespace PDFPatcher.Views.Dialogs;

internal sealed class NativeDialogOwner(Window owner) : System.Windows.Forms.IWin32Window
{
	public IntPtr Handle => new WindowInteropHelper(owner).Handle;
}
