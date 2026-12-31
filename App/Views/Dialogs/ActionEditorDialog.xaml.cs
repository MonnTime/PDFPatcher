using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Processor;
using A = PDFPatcher.Constants.ActionType;
using B = PDFPatcher.Constants.BookmarkAttributes;
using C = PDFPatcher.Constants.Coordinates;
using D = PDFPatcher.Constants.DestinationAttributes;
using V = PDFPatcher.Constants.DestinationAttributes.ViewType;

namespace PDFPatcher.Views.Dialogs;

public partial class ActionEditorDialog : Window
{
	const string None = "无";
	readonly BookmarkElement _item;
	readonly string[] _initial;
	internal UndoActionGroup Changes { get; } = new();
	string ActionName => (string)_ActionBox.SelectedItem;

	internal ActionEditorDialog(BookmarkElement item) {
		InitializeComponent();
		_item = item;
		_TitleBox.Text = item.Title;
		_DefaultOpenBox.IsChecked = item.IsOpen;
		_ActionBox.ItemsSource = A.Names.Concat(new[] { None });
		var action = item.GetAttribute(D.Action);
		_ActionBox.SelectedItem = A.Names.Contains(action) ? action :
			item.HasAttribute(D.Page) || item.HasAttribute(D.Named) || item.HasAttribute(D.NamedN) ? A.Goto : None;
		_PathBox.Text = item.GetAttribute(D.Path);
		_NewWindowBox.IsChecked = item.GetAttribute(D.NewWindow) == Constants.Boolean.True;
		_ScriptContentBox.Text = item.GetAttribute(D.ScriptContent);
		_NamedBox.Text = item.GetAttributeNode(D.Named)?.Value ?? item.GetAttribute(D.NamedN);
		_GotoNamedDestBox.IsChecked = _NamedBox.Text.Length > 0;
		_GotoLocationBox.IsChecked = _GotoNamedDestBox.IsChecked != true;
		_PageBox.Text = item.GetAttributeNode(D.Page)?.Value ?? "1";
		_ZoomRateBox.ItemsSource = V.Names.Select(n => n == V.XYZ ? C.Unchanged : n)
			.Concat(new[] { "4", "3", "2", "1.5", "1.3", "1.2", "1", "0", "0.9", "0.8", "0.5", "0.3" });
		var view = item.GetAttribute(D.View);
		_ZoomRateBox.Text = view is "" or V.XYZ ? item.GetAttributeNode(C.ScaleFactor)?.Value ?? C.Unchanged : view;
		bool left = item.GetAttribute(C.Left).TryParse(out decimal x);
		bool top = item.GetAttribute(C.Top).TryParse(out decimal y);
		_LeftBox.Text = x.ToText();
		_TopBox.Text = y.ToText();
		_KeepXBox.IsChecked = !left;
		_KeepYBox.IsChecked = !top;
		_WidthBox.Text = item.GetAttribute(C.Right).TryParse(out decimal right) ? (right - x).ToText() : "";
		_HeightBox.Text = item.GetAttribute(C.Bottom).TryParse(out decimal bottom) ? (y - bottom).ToText() : "";
		_AttributesBox.ItemsSource = item.Attributes.Cast<XmlAttribute>().Select(a => new { a.Name, Value = Display(a) }).ToArray();
		_ActionBox.SelectionChanged += (_, _) => Refresh();
		_ZoomRateBox.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => Refresh()));
		foreach (var toggle in new System.Windows.Controls.Primitives.ToggleButton[] { _KeepXBox, _KeepYBox, _GotoLocationBox, _GotoNamedDestBox }) {
			toggle.Checked += (_, _) => Refresh();
			toggle.Unchecked += (_, _) => Refresh();
		}
		Refresh();
		_initial = Destination();
		Loaded += (_, _) => _TitleBox.Focus();
	}

	static string Display(XmlAttribute a) {
		if (a.Name == Constants.Font.ThisName && int.TryParse(a.Value, out int id)) {
			var name = a.OwnerDocument.DocumentElement.SelectSingleNode(
				$"{Constants.Font.DocumentFont}/{Constants.Font.ThisName}[@{Constants.Font.ID}='{id}']/@{Constants.Font.Name}");
			if (name != null) return $"{a.Value} ({name.Value})";
		}
		return a.Value;
	}

	void Refresh() {
		_PathPanel.Visibility = ActionName is A.GotoR or A.Launch or A.Uri ? Visibility.Visible : Visibility.Collapsed;
		_NewWindowBox.IsEnabled = ActionName is A.GotoR or A.Uri;
		_ScriptContentBox.Visibility = ActionName == A.Javascript ? Visibility.Visible : Visibility.Collapsed;
		_Destination.Visibility = ActionName is A.Goto or A.GotoR ? Visibility.Visible : Visibility.Collapsed;
		bool location = _GotoLocationBox.IsChecked == true;
		_NamedBox.IsEnabled = !location;
		_PageBox.IsEnabled = _ZoomRateBox.IsEnabled = location;
		var view = _ZoomRateBox.Text;
		bool rect = location && view == V.FitR;
		_WidthBox.IsEnabled = _HeightBox.IsEnabled = rect;
		_KeepXBox.IsEnabled = location && view is not (V.Fit or V.FitB or V.FitH or V.FitBH or V.FitR);
		_KeepYBox.IsEnabled = location && view is not (V.Fit or V.FitB or V.FitV or V.FitBV or V.FitR);
		_LeftBox.IsEnabled = rect || _KeepXBox.IsEnabled && _KeepXBox.IsChecked != true;
		_TopBox.IsEnabled = rect || _KeepYBox.IsEnabled && _KeepYBox.IsChecked != true;
	}

	string[] Destination() => [ActionName, _PageBox.Text, _ZoomRateBox.Text, _NamedBox.Text, _GotoLocationBox.IsChecked.ToString(),
		_KeepXBox.IsChecked.ToString(), _KeepYBox.IsChecked.ToString(), _LeftBox.Text, _TopBox.Text, _WidthBox.Text, _HeightBox.Text,
		_PathBox.Text, _NewWindowBox.IsChecked.ToString(), _ScriptContentBox.Text];

	static decimal Number(TextBox box) => box.Text.TryParse(out decimal value) ? value : throw new ArgumentException("请检查坐标及尺寸。");

	void ReadDestination(Dictionary<string, string> values) {
		foreach (var name in new[] { D.Action, D.Page, D.Path, D.NewWindow, D.ScriptContent, D.Named, D.NamedN, D.View,
			C.ScaleFactor, C.Left, C.Top, C.Right, C.Bottom }) values[name] = null;
		if (ActionName == None) return;
		values[D.Action] = ActionName;
		if (ActionName == A.Javascript) values[D.ScriptContent] = _ScriptContentBox.Text;
		if (_PathPanel.Visibility == Visibility.Visible) {
			values[D.Path] = _PathBox.Text;
			if (_NewWindowBox.IsEnabled) values[D.NewWindow] = _NewWindowBox.IsChecked == true ? Constants.Boolean.True : Constants.Boolean.False;
		}
		if (ActionName is not (A.Goto or A.GotoR)) return;
		if (_GotoNamedDestBox.IsChecked == true) {
			if (String.IsNullOrWhiteSpace(_NamedBox.Text)) throw new ArgumentException("请输入命名位置。");
			values[_item.HasAttribute(D.NamedN) ? D.NamedN : D.Named] = _NamedBox.Text;
			return;
		}
		if (!int.TryParse(_PageBox.Text, out int page) || page < 1) throw new ArgumentException("请输入有效的正整数页码。");
		values[D.Page] = page.ToText();
		var view = _ZoomRateBox.Text;
		if (view.TryParse(out decimal scale) && scale >= 0) {
			values[D.View] = V.XYZ;
			values[C.ScaleFactor] = scale.ToText();
		}
		else if (view == C.Unchanged) values[D.View] = V.XYZ;
		else if (V.Names.Contains(view)) values[D.View] = view;
		else throw new ArgumentException("请选择缩放方式或输入非负缩放比例。");
		if (_LeftBox.IsEnabled) values[C.Left] = Number(_LeftBox).ToText();
		if (_TopBox.IsEnabled) values[C.Top] = Number(_TopBox).ToText();
		if (view == V.FitR) {
			var width = Number(_WidthBox);
			var height = Number(_HeightBox);
			if (width <= 0 || height <= 0) throw new ArgumentException("区域宽度和高度必须大于零。");
			values[C.Right] = (Number(_LeftBox) + width).ToText();
			values[C.Bottom] = (Number(_TopBox) - height).ToText();
		}
	}

	void Accept(object sender, RoutedEventArgs e) {
		var values = new Dictionary<string, string>();
		if (_TitleBox.Text.Length > 0) values[B.Title] = _TitleBox.Text;
		if (_DefaultOpenBox.IsChecked != _item.IsOpen) values[B.Open] = _DefaultOpenBox.IsChecked == true ? Constants.Boolean.True : null;
		try {
			Refresh();
			if (!_initial.SequenceEqual(Destination())) ReadDestination(values);
			foreach (var pair in values) {
				XmlConvert.VerifyXmlChars(pair.Value ?? "");
			}
		}
		catch (Exception ex) when (ex is ArgumentException or OverflowException or XmlException) {
			_Error.Text = ex.Message;
			return;
		}
		foreach (var pair in values)
			if (pair.Value != null || _item.HasAttribute(pair.Key)) Changes.SetAttribute(_item, pair.Key, pair.Value);
		DialogResult = true;
	}
}
