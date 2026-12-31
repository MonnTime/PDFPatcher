using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using D = System.Drawing;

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
		// 保留原生工具窗边框、标题栏和客户区拖动坐标。
		SetResourceReference(BackgroundProperty, "ApplicationPageBackgroundThemeBrush");
		SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");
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
		var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
		if (!GetMonitorInfo(MonitorFromPoint(anchor, 2), ref info))
			throw new System.ComponentModel.Win32Exception();
		var work = info.Work;
		var area = D.Rectangle.FromLTRB(work.Left, work.Top, work.Right, work.Bottom);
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
	[StructLayout(LayoutKind.Sequential)]
	struct MonitorInfo { public int Size; public Bounds Monitor, Work; public int Flags; }
	[DllImport("user32.dll")]
	static extern IntPtr MonitorFromPoint(D.Point point, uint flags);
	[DllImport("user32.dll", SetLastError = true)]
	static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
	[DllImport("user32.dll", SetLastError = true)]
	static extern bool GetCursorPos(out D.Point point);
	internal static D.Point CursorPosition => GetCursorPos(out var p) ? p : throw new System.ComponentModel.Win32Exception();
	[DllImport("user32.dll")]
	static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
	[DllImport("user32.dll")]
	static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
