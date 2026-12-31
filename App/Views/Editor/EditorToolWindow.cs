using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using D = System.Drawing;
using Screen = System.Windows.Forms.Screen;

namespace PDFPatcher.Views.Editor;

internal class EditorToolWindow : Window
{
	internal Func<bool> Current { get; set; }
	internal UIElement ReturnFocus { get; set; }
	protected bool CanEdit => IsVisible && Current?.Invoke() == true;
	protected bool KeepOnDeactivate;
	protected bool HideInsteadOfClose;
	bool _closing;

	protected EditorToolWindow() {
		ShowInTaskbar = false;
		WindowStyle = WindowStyle.ToolWindow;
		ResizeMode = ResizeMode.NoResize;
		SizeToContent = SizeToContent.Height;
		Closing += (_, _) => _closing = true;
		Deactivated += (_, _) => {
			if (!_closing && IsVisible && !KeepOnDeactivate) Dismiss();
		};
	}

	protected void Dismiss() {
		var owner = IsActive ? Owner : null;
		if (HideInsteadOfClose) Hide();
		else Close();
		if (owner?.IsVisible == true && ReturnFocus?.IsVisible == true) {
			owner.Activate();
			ReturnFocus.Focus();
		}
	}

	protected override void OnKeyDown(KeyEventArgs e) {
		base.OnKeyDown(e);
		if (!e.Handled && e.Key == Key.Escape) {
			e.Handled = true;
			Dismiss();
		}
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
		base.OnMouseLeftButtonDown(e);
		if (!e.Handled && e.LeftButton == MouseButtonState.Pressed) DragMove();
	}

	// 阅读器和屏幕工作区均使用设备像素。跨屏后按目标 DPI 下的实际外框再定位一次。
	internal void ShowAt(D.Point anchor, bool above = false) {
		var area = Screen.FromPoint(anchor).WorkingArea;
		var handle = new WindowInteropHelper(this).EnsureHandle();
		Position();
		if (!IsVisible) Show();
		else Activate();
		UpdateLayout();
		Position();

		void Position() {
			if (!GetWindowRect(handle, out var rect)) return;
			var location = Place(area, anchor, new D.Size(rect.Right - rect.Left, rect.Bottom - rect.Top), above);
			SetWindowPos(handle, IntPtr.Zero, location.X, location.Y, 0, 0, 0x0015); // 保持大小、层次和激活状态
		}
	}

	internal static D.Point Place(D.Rectangle area, D.Point anchor, D.Size size, bool above) =>
		new(Math.Max(area.Left, Math.Min(area.Right - size.Width, anchor.X + (above ? 20 : 0))),
			Math.Max(area.Top, Math.Min(area.Bottom - size.Height, anchor.Y - (above ? size.Height : 0))));

	[StructLayout(LayoutKind.Sequential)]
	struct Bounds { public int Left, Top, Right, Bottom; }
	[DllImport("user32.dll")]
	static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
	[DllImport("user32.dll")]
	static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
