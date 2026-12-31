using System;
using System.Windows.Controls;
using System.Windows.Input;

namespace PDFPatcher.Views;

internal static class InlineTextEdit
{
	internal static bool HandleEnter(KeyEventArgs e, Func<bool> commit = null) {
		if (e.Key != Key.Enter || e.OriginalSource is not TextBox box || box.IsReadOnly) return false;
		if (Keyboard.Modifiers == ModifierKeys.Shift) {
			var start = box.SelectionStart;
			box.SelectedText = Environment.NewLine;
			box.CaretIndex = start + Environment.NewLine.Length;
		}
		else if (Keyboard.Modifiers == ModifierKeys.Control && commit != null) {
			commit();
		}
		else return false;
		e.Handled = true;
		return true;
	}
}
