using System.Windows;

namespace PDFPatcher.Views.Dialogs;

internal partial class FontCharactersDialog : Window
{
	readonly FontSubstitution _font;
	internal FontCharactersDialog(FontSubstitution font) {
		InitializeComponent();
		_font = font;
		_Original.Text = font.OriginalCharacters;
		_Substitute.Text = font.SubstituteCharacters;
		_Original.SelectionChanged += (_, _) => Align();
		_Substitute.GotKeyboardFocus += (_, _) => Align();
	}

	void Align() => _Substitute.Select(_Original.SelectionStart, _Original.SelectionLength);

	void Accept(object sender, RoutedEventArgs e) {
		_font.OriginalCharacters = _Original.Text;
		_font.SubstituteCharacters = _Substitute.Text;
		DialogResult = true;
	}
}
