using System;
using System.ComponentModel;
using System.Windows.Forms;
using PDFPatcher.Common;

namespace PDFPatcher.Functions;

public class FunctionControl : UserControl
{
	internal virtual bool IsAddingFiles => false;
	[Browsable(false)]
	public virtual string FunctionName => null;
	[Browsable(false)]
	public virtual System.Drawing.Bitmap IconImage => null;
	[Browsable(false)]
	public virtual Button DefaultButton => null;

	public EventHandler ListRecentFiles;
	public EventHandler<ToolStripItemClickedEventArgs> RecentFileItemClicked;
	public event EventHandler Deselected;

	public void ExecuteCommand(ToolStripItem item) {
		item.HidePopupMenu();
		ExecuteCommand(item.Name);
	}

	public virtual void ExecuteCommand(string commandName, params string[] parameters) {
		if (commandName is not (Commands.Open or Commands.OpenFile)) {
			return;
		}
		foreach (Control c in Controls) {
			if (c is not SourceFileControl source) {
				continue;
			}
			if (commandName == Commands.Open) {
				source.BrowseFile();
			}
			else if (parameters.Length > 0 && !String.IsNullOrEmpty(parameters[0])
				&& FileHelper.HasExtension(parameters[0], Constants.FileExtensions.Pdf)) {
				source.Text = parameters[0];
			}
			return;
		}
	}

	public virtual void SetupCommand(ToolStripItem item) { }
	protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
		if (AppContext.MainForm?.ShellBridge?.ActiveFunction == this) {
			if (keyData == (Keys.Control | Keys.D)) {
				AppContext.MainForm.ExecuteCommand(Commands.Open);
				return true;
			}
			if (keyData == (Keys.Control | Keys.S) && DefaultButton != null) {
				AppContext.MainForm.ExecuteCommand(Commands.Action);
				return true;
			}
		}
		return base.ProcessCmdKey(ref msg, keyData);
	}

	protected override bool ProcessDialogKey(Keys keyData) {
		// WindowsFormsHost 没有父 Form，子控件未处理的回车交给当前页。
		if (keyData == Keys.Enter && DefaultButton != null && AppContext.MainForm?.ShellBridge?.ActiveFunction == this) {
			if (ActiveControl is IButtonControl focused) {
				focused.PerformClick();
			}
			else {
				AppContext.MainForm.ExecuteCommand(Commands.Action);
			}
			return true;
		}
		return base.ProcessDialogKey(keyData);
	}
	internal virtual void OnSelected() { }
	internal virtual void OnDeselected() {
		Deselected?.Invoke(this, EventArgs.Empty);
	}

	protected FunctionControl() {
		ListRecentFiles = (s, args) => {
			var l = ((ToolStripDropDownItem)s).DropDown.Items;
			l.ClearDropDownItems();
			l.AddSourcePdfFiles();
		};
		RecentFileItemClicked = (s, args) => ExecuteCommand(Commands.OpenFile, args.ClickedItem.ToolTipText);
	}

	internal void SetupMenu(ToolStripMenuItem menu) {
		SetupMenu(menu.DropDownItems);
	}
	internal void SetupMenu(ToolStripItemCollection items) {
		var pvs = false; // 前一个可见项目是否为分隔符
		foreach (ToolStripItem item in items) {
			switch (item.Name) {
				case Commands.Action:
					if (DefaultButton != null) {
						var b = DefaultButton;
						item.Image = b.Image;
						item.Text = b.Text.Trim();
						item.ToolTipText = b.Tag as string;
					}
					EnableCommand(item, true, true);
					break;
				case Commands.SaveBookmark:
					item.Text = "保存书签文件(&Q)";
					item.ToolTipText = "将书签保存为 XML 格式的信息文件，可用于迁移书签";
					goto default;
				case Commands.ResetOptions:
					EnableCommand(item, this is IResettableControl, true);
					break;
				case Commands.ShowGeneralToolbar:
					var m = item as ToolStripMenuItem;
					m.Checked = AppContext.Toolbar.ShowGeneralToolbar;
					break;
				default:
					EnableCommand(item,
						!Commands.DefaultDisabledItems.Contains(item.Name),
						!Commands.DefaultHiddenItems.Contains(item.Name)
						);
					break;
			}
			SetupCommand(item);
			if (item.Visible) {
				if (item is ToolStripSeparator) {
					item.Visible = !pvs;
					pvs = true;
				}
				else {
					pvs = false;
				}
			}
		}
	}

	internal void EnableCommand(ToolStripItem item, bool enabled, bool visible) {
		if (item == null) {
			return;
		}
		item.Enabled = enabled;
		item.Visible = visible;
	}
}
