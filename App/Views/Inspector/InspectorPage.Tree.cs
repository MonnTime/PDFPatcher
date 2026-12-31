using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MuPDF;
using PDFPatcher.Common;
using PDFPatcher.Model;
using PDFPatcher.Services;

namespace PDFPatcher.Views.Inspector;
using Dialogs = PDFPatcher.Common.Dialogs;

public partial class InspectorPage
{
	sealed class Node(InspectorPage page, DocumentObject item) : INotifyPropertyChanged
	{
		bool _Expanded, _Marked, _Focused;
		internal Node[] Loaded;
		internal DocumentObject Item => item;
		public string Name => item.FriendlyName ?? item.Name;
		public string Value => item.FriendlyValue ?? item.LiteralValue;
		public string Caption {
			get {
				var value = Value;
				if (String.IsNullOrEmpty(value)) return Name;
				return Name + "   " + (value.Length > 100 ? value.Substring(0, 100) + "…" : value);
			}
		}
		public string Description {
			get {
				var info = Info(item);
				return item.Description ?? String.Join(" · ", new[] { info.Name, info.Description }.Where(s => !String.IsNullOrEmpty(s)));
			}
		}
		public bool Marked {
			get => _Marked;
			set {
				if (_Marked == value) return;
				_Marked = value;
				page._UseFocus = false;
				if (value) page._Marked.Add(this); else page._Marked.Remove(this);
				Changed(nameof(Marked));
				page.UpdateCount();
			}
		}
		public bool Focused {
			get => _Focused;
			set { _Focused = value; Changed(nameof(Focused)); }
		}
		public bool Expanded {
			get => _Expanded;
			set {
				if (_Expanded == value) return;
				_Expanded = value;
				if (value) Load();
				Changed(nameof(Expanded));
			}
		}
		// 未展开的节点只提供占位项，避免绑定递归读入所有页面和流。
		public object[] Children => Loaded ?? (item.HasChildren ? new object[1] : Array.Empty<object>());
		internal Node[] Load() {
			if (Loaded != null) return Loaded;
			try {
				Loaded = item.HasChildren ? item.Children.Select(n => new Node(page, n)).ToArray() : [];
			}
			catch (Exception ex) {
				Loaded = [];
				Dialogs.ShowError("无法读取对象：" + Name, ex);
			}
			Changed(nameof(Children));
			return Loaded;
		}
		internal IEnumerable<Node> Descendants(bool visible) {
			yield return this;
			if (Loaded != null && (!visible || Expanded))
				foreach (var child in Loaded.SelectMany(n => n.Descendants(visible))) yield return child;
		}
		internal void Notify() => Changed(String.Empty);
		void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
		public event PropertyChangedEventHandler PropertyChanged;
	}

	Node[] _Roots = [];
	readonly HashSet<Node> _Marked = [];
	bool _UseFocus;
	Node TreeFocus => _Tree.SelectedItem as Node;
	Node Active => _Grid.SelectedItem as Node ?? TreeFocus;
	DocumentObject Current => Active?.Item;

	void ClearTree() {
		_Grid.ItemsSource = null;
		_Tree.ItemsSource = null;
		_Roots = [];
		_Marked.Clear();
		_UseFocus = false;
		_Location.Text = _Description.Text = "";
		UpdateCount();
	}

	void SetRoots() {
		_Roots = InspectorXmlExport.Roots(_pdf).Select(n => new Node(this, n)).ToArray();
		_Tree.ItemsSource = _Roots;
		UpdateActions();
	}

	IEnumerable<Node> Nodes(bool visible = false) => _Roots.SelectMany(n => n.Descendants(visible));
	IEnumerable<DocumentObject> SelectedObjects() => _Marked.Count > 0
		? Nodes().Where(n => n.Marked).Select(n => n.Item)
		: !_UseFocus || Current == null ? Array.Empty<DocumentObject>() : new[] { Current };

	void RestoreSelection(DocumentObject[] items) {
		foreach (var item in items) {
			var root = _Roots.Single(n => n.Item == (item.Parent ?? item));
			if (item.Parent == null) root.Marked = true;
			else {
				root.Expanded = true;
				root.Load().Single(n => n.Item == item).Marked = true;
			}
		}
	}

	void ExpandBranches(Node[] roots) {
		// PDF 引用可以成环。只检查当前路径，其他分支仍可展开同一对象。
		var pending = new Queue<(Node Node, int Depth)>();
		foreach (var root in roots) if (root != null) pending.Enqueue((root, 0));
		var time = System.Diagnostics.Stopwatch.StartNew();
		int remaining = 2048;
		bool limited = false;
		while (pending.Count > 0) {
			var (node, depth) = pending.Dequeue();
			if (--remaining < 0 || time.ElapsedMilliseconds > 200) {
				limited = true;
				break;
			}
			if (!node.Item.HasChildren || IsCycle(node.Item)) continue;
			if (depth >= 16) {
				limited = true;
				continue;
			}
			node.Expanded = true;
			foreach (var child in node.Load()) {
				if (pending.Count >= remaining) { limited = true; break; }
				pending.Enqueue((child, depth + 1));
			}
		}
		if (limited) _Message.Text = "已部分展开。请选择需要查看的子项继续展开。";

		static bool IsCycle(DocumentObject item) {
			if (item.Value is not PdfReference reference) return false;
			for (var p = item.Parent; p != null; p = p.Parent)
				if (p.Value is PdfReference parent && parent.Number == reference.Number
					&& parent.Generation == reference.Generation) return true;
			return false;
		}
	}

	void ChangeSelection(string command, bool recursive) {
		switch (command) {
			case Commands.SelectNone:
				foreach (var node in _Marked.ToArray()) node.Marked = false;
				_Grid.UnselectAll();
				if (TreeFocus != null) TreeFocus.Focused = false;
				_UseFocus = false;
				UpdateCount();
				break;
			case Commands.SelectAllItems:
			case Commands.InvertSelection:
				foreach (var node in Nodes(true)) node.Marked = command == Commands.SelectAllItems || !node.Marked;
				break;
			case Commands.ExpandSelection:
			case Commands.CollapseSelection:
				var selected = _Marked.Count == 0 ? new[] { TreeFocus } : _Marked.ToArray();
				if (recursive && command == Commands.ExpandSelection) {
					ExpandBranches(selected);
					break;
				}
				foreach (var node in selected)
					if (node != null) node.Expanded = command == Commands.ExpandSelection;
				break;
		}
	}

	void Selected(object sender, RoutedPropertyChangedEventArgs<object> e) {
		_Grid.ItemsSource = TreeFocus?.Load();
		_UseFocus = _Marked.Count == 0 && TreeFocus != null;
		UpdateActions();
	}
	void RowChanged(object sender, SelectionChangedEventArgs e) {
		_UseFocus = _Marked.Count == 0 && Current != null;
		UpdateActions();
	}
	void RowDoubleClick(object sender, MouseButtonEventArgs e) {
		if (_Grid.SelectedItem is not Node node || !node.Item.HasChildren || TreeFocus == null) return;
		TreeFocus.Expanded = true;
		node.Focused = true;
	}

	static PdfStructInfo Info(DocumentObject item) => PdfStructInfo.GetInfo(item.Parent?.GetContextName(), item.Name);
	static bool CanDelete(DocumentObject item) {
		if (item?.Parent == null || item.Value == null || Info(item).IsRequired) return false;
		if (item.Parent.Type == PdfObjectType.Trailer && item.Name is "Root" or "Size" or "Encrypt") return false;
		if (item.Parent.Type == PdfObjectType.Root && item.Name is "Type" or "Pages") return false;
		if (item.Parent.Name == "Pages" && item.Name is "Type" or "Count" or "Kids") return false;
		if (item.Parent.Type == PdfObjectType.Page && item.Name is "Parent" or "Type" or "MediaBox") return false;
		if (item.Parent.Value?.UnderlyingObject is PdfStream && item.Name == "Length") return false;
		if (item.Parent.Value?.UnderlyingObject is not (PdfDictionary or PdfArray)) return false;
		return item.Type is PdfObjectType.Normal or PdfObjectType.Image or PdfObjectType.Form or PdfObjectType.Resources
			|| item.Type == PdfObjectType.Outline && item.Name == "Outlines";
	}
	void UpdateCount() => _Count.Text = _Marked.Count > 0 ? $"已勾选 {_Marked.Count} 个对象（含收拢项）"
		: _UseFocus ? "已选择当前对象。勾选可多选。" : "请选择或勾选要导出的对象。";

	void UpdateActions() {
		var item = Current;
		_Save.IsEnabled = _Xml.IsEnabled = _pdf != null;
		_Delete.IsEnabled = CanDelete(item);
		_Add.IsEnabled = item?.Value?.UnderlyingObject is PdfDictionary && item.Type != PdfObjectType.GoToPage;
		_View.IsEnabled = _Stream.IsEnabled = item?.Value?.UnderlyingObject is PdfStream;
		var path = new Stack<string>();
		for (var p = item; p != null; p = p.Parent) {
			int index = p.Parent?.IndexOfChild(p, true) ?? 1;
			path.Push(index > 1 ? $"{p.Name}[{index}]" : p.Name);
		}
		_Location.Text = item == null ? "选择左侧对象查看属性" : "/" + String.Join("/", path);
		var type = item?.Value is PdfReference ? $"Reference → {item.Value.UnderlyingObject?.TypeKind}" : item?.Value?.TypeKind.ToString() ?? item?.Type.ToString();
		_Description.Text = item == null ? "" : $"类型：{type}   {Active.Description}";
		UpdateCount();
	}

	void BeginEdit(object sender, DataGridBeginningEditEventArgs e) {
		var item = ((Node)e.Row.Item).Item;
		e.Cancel = item.Value?.TypeKind is not (Kind.Integer or Kind.Float or Kind.Name or Kind.String or Kind.Boolean)
			|| item.Parent?.Value?.UnderlyingObject is not (PdfArray or PdfDictionary);
	}
	void EditKey(object sender, KeyEventArgs e) {
		if (((TextBox)sender).DataContext is Node { Item.Value: PdfString })
			InlineTextEdit.HandleEnter(e, FinishEditing);
	}
	void PrepareEdit(object sender, RoutedEventArgs e) {
		var box = (TextBox)sender;
		var node = (Node)box.DataContext;
		box.Text = node.Item.Value switch {
			PdfString s => s.Value,
			PdfBoolean b => b.Value.ToString(),
			_ => node.Value
		};
		box.Focus();
		box.SelectAll();
	}
	void EndEdit(object sender, DataGridCellEditEndingEventArgs e) {
		if (e.EditAction == DataGridEditAction.Cancel) return;
		var node = (Node)e.Row.Item;
		try {
			var presenter = (ContentPresenter)e.EditingElement;
			if (System.Windows.Media.VisualTreeHelper.GetChildrenCount(presenter) == 0) return;
			UpdateValue(node.Item, ((TextBox)System.Windows.Media.VisualTreeHelper.GetChild(presenter, 0)).Text);
		}
		catch (Exception ex) {
			e.Cancel = true;
			_Message.Text = "未能修改，请更正或按 Esc 取消：" + ex.Message;
		}
	}

	void UpdateValue(DocumentObject item, string text) {
		if (item.OwnerDocument != _pdf) return;
		object value = text;
		if (item.Value is PdfBoolean) {
			if (!Boolean.TryParse(text, out bool flag)) throw new FormatException("布尔值应为 True 或 False。");
			value = flag;
		}
		if (item.Value is PdfInteger or PdfFloat && (!text.TryParse(out float number) || Single.IsInfinity(number) || Single.IsNaN(number)))
			throw new FormatException("请输入有效数值。");
		if (item.Value is PdfName && String.IsNullOrWhiteSpace(text)) throw new FormatException("名称不能为空。");
		if (!item.UpdateDocumentObject(value)) return;
		if (item.Parent.Type == PdfObjectType.Outline && item.Name == "Title") item.Parent.Description = text;
		Modified(item.Parent, false);
	}

	void DeleteNode(DocumentObject item) {
		if (!CanDelete(item) || item.OwnerDocument != _pdf || !item.Parent.Children.Contains(item)) return;
		if (item.Parent.RemoveChildByName(item.Name)) Modified(item.Parent, true);
	}

	void Modified(DocumentObject container, bool structural) {
		IsDirty = true;
		_Message.Text = "文档有未保存的修改：" + DocumentPath;
		var all = Nodes().ToArray();
		var ancestor = container.FindReferenceAncestor();
		foreach (var node in all) {
			if (node.Item == container && !structural) {
				node.Notify();
				if (node.Loaded != null) foreach (var child in node.Loaded) child.Notify();
				continue;
			}
			if (node.Item != container && (ancestor == null || node.Item == ancestor
				|| node.Item.Value is not PdfReference r || ancestor.Value is not PdfReference a
				|| a.Number != r.Number || a.Generation != r.Generation)) continue;
			if (node.Loaded == null) continue;
			foreach (var old in node.Descendants(false).Skip(1).ToArray()) old.Marked = false;
			if (node.Item != container) node.Item.PopulateChildren(true);
			node.Loaded = null;
			if (node == TreeFocus) _Grid.ItemsSource = node.Load();
			else if (node.Expanded) node.Load();
			node.Notify();
		}
		UpdateActions();
	}
}
