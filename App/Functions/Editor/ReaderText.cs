using System.Collections.Generic;
using MuPDF;
using MuPDF.Extensions;

namespace PDFPatcher.Functions.Editor;

// 两个阅读器共用旧控件的相邻行、字体和选区覆盖率规则。页面由调用者持有。
internal static class ReaderText
{
	internal static TextInfo At(Page page, PagePosition position) {
		var point = position.ToPageCoordinate(page);
		if (!page.Bound.Contains(point) || !page.TextPage.Bound.Contains(point)) return default;
		foreach (var block in page.TextPage) {
			if (block.Type == BlockType.Image || !block.Bound.Contains(point)) continue;
			HashSet<TextFont> fonts = [];
			List<TextLine> lines = [];
			var rect = new Box();
			foreach (var line in block) {
				if (lines.Count == 0) {
					if (!line.Bound.Contains(point)) continue;
					foreach (var ch in line) fonts.Add(ch.Font);
					rect = line.Bound;
					lines.Add(line);
					continue;
				}
				if (!line.Bound.IsHorizontalNeighbor(rect)) break;
				foreach (var ch in line) {
					if (fonts.Contains(ch.Font)) {
						lines.Add(line);
						break;
					}
				}
				if (lines[lines.Count - 1] != line) rect = rect.Union(line.Bound);
			}
			if (lines.Count == 0) continue;
			List<TextSpan> spans = [];
			foreach (var line in lines) spans.AddRange(TextSpan.GetTextSpans(line));
			return new TextInfo(page, rect, lines, spans);
		}
		return default;
	}

	internal static List<TextLine> In(Page page, PageRegion region) {
		List<TextLine> result = null;
		var area = region.ToPageCoordinate(page);
		if (area.Intersect(page.TextPage.Bound).IsEmpty) return null;
		foreach (var block in page.TextPage) {
			if (block.Type == BlockType.Image || area.Intersect(block.Bound).IsEmpty) continue;
			result ??= [];
			foreach (var line in block) {
				if (area.Intersect(line.Bound).Area > line.Bound.Area * 0.618f) result.Add(line);
			}
		}
		return result;
	}
}
