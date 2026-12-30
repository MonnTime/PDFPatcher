using System;
using System.Collections.Generic;
using System.Text;
using PDFPatcher.Common;
using PDFPatcher.Model;

namespace PDFPatcher.Functions.Editor;

sealed class CopyBookmarkItemCommand : IEditorCommand
{
	public void Process(Controller controller, params string[] parameters) {
		var items = controller.View.Bookmark.GetSelectedElements(false);
		var sb = StringBuilderCache.Acquire();
		if (items.HasContent()) BookmarkText(sb, items, 0);
		controller.View.CopyBookmarks(items, StringBuilderCache.GetStringAndRelease(sb));
	}

	static void BookmarkText(StringBuilder sb, IList<BookmarkElement> p, int indent) {
		foreach (var b in p) {
			sb.Append(' ', indent)
				.Append(b.Title.Replace('\t', ' '))
				.Append('\t')
				.AppendLine(b.Page.ToText());
			BookmarkText(sb, b.SubBookmarks.ToNodeList<BookmarkElement>(), indent + 1);
		}
	}
}
