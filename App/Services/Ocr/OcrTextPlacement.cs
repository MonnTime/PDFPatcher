using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PDFPatcher.Services.Ocr;

// 输入和输出均为源图像素，原点在左上角。只在生成 PDF 指令时转换到页面坐标。
internal sealed class OcrTextPlacement
{
	internal Rectangle Bounds { get; }
	internal List<(string Text, double Width)> Runs { get; } = [];

	internal OcrTextPlacement(Bitmap image, Rectangle box, string text) {
		var gray = Grayscale(image, box);
		int threshold = Threshold(gray);
		int left = box.Width, top = box.Height, right = 0, bottom = 0, ink = 0;
		for (int y = 0; y < box.Height; y++) {
			for (int x = 0; x < box.Width; x++) {
				if (gray[y * box.Width + x] > threshold) continue;
				left = Math.Min(left, x);
				top = Math.Min(top, y);
				right = Math.Max(right, x + 1);
				bottom = Math.Max(bottom, y + 1);
				ink++;
			}
		}
		if (ink == 0 || ink > gray.Length / 2) throw new InvalidDataException("无法从识别框确定浅底深色文字的位置。");
		if (right - left < box.Width * .75 || bottom - top < box.Height * .4) {
			left = top = 0;
			right = box.Width;
			bottom = box.Height;
		}
		Bounds = new Rectangle(box.Left + left, box.Top + top, right - left, bottom - top);
		var words = Regex.Matches(text, @"[^\x00-\x7f]+|[!-~]+").Cast<Match>().ToArray();
		if (words.Length == 0 || words[0].Index != 0 || text.EndsWith(" ", StringComparison.Ordinal)) {
			throw new InvalidDataException("无法确定行首或行尾空格位置。");
		}
		if (words.Length == 1) {
			Runs.Add((text, Bounds.Width));
			return;
		}
		var fit = Grayscale(image, Bounds);
		threshold = Threshold(fit);
		var gaps = new List<(int Start, int End)>();
		int previous = -1;
		for (int x = 0; x < Bounds.Width; x++) {
			for (int y = 0; y < Bounds.Height; y++) {
				if (fit[y * Bounds.Width + x] > threshold) continue;
				if (previous >= 0 && x - previous > 1) gaps.Add((previous + 1, x));
				previous = x;
				break;
			}
		}
		var cuts = gaps.OrderByDescending(g => g.End - g.Start).ThenByDescending(g => g.Start)
			.Take(words.Length - 1).OrderBy(g => g.Start).ToArray();
		if (cuts.Length != words.Length - 1 || cuts.Any(g => g.End - g.Start < Bounds.Height * .14)) {
			throw new InvalidDataException("文字间隙不足，无法可靠定位。请保留识别结果。");
		}
		double start = 0;
		for (int i = 0; i < cuts.Length; i++) {
			var word = words[i];
			var gap = cuts[i];
			int offset = word.Index + word.Length;
			int spaces = words[i + 1].Index - offset;
			double span = gap.End - gap.Start;
			if (spaces == 0) {
				var end = gap.Start + span * (word.Value[0] < 128 ? 1 : 2) / 3;
				Runs.Add((word.Value, end - start));
				start = end;
			}
			else {
				Runs.Add((word.Value, gap.Start - start));
				Runs.Add((text.Substring(offset, spaces), span));
				start = gap.End;
			}
		}
		Runs.Add((words[words.Length - 1].Value, Bounds.Width - start));
		if (Runs.Any(r => r.Width <= 0) || Math.Abs(Runs.Sum(r => r.Width) - Bounds.Width) > .001
			|| String.Concat(Runs.Select(r => r.Text)) != text) throw new InvalidDataException("文字分段校验失败。");
	}

	static byte[] Grayscale(Bitmap bitmap, Rectangle box) {
		var result = new byte[checked(box.Width * box.Height)];
		var data = bitmap.LockBits(box, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
		try {
			var row = new byte[box.Width * 3];
			for (int y = 0; y < box.Height; y++) {
				Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
				for (int x = 0, i = 0; x < box.Width; x++, i += 3) {
					result[y * box.Width + x] = (byte)((29 * row[i] + 150 * row[i + 1] + 77 * row[i + 2] + 128) >> 8);
				}
			}
		}
		finally { bitmap.UnlockBits(data); }
		return result;
	}

	// Otsu：选取使明暗两组之间方差最大的灰度阈值。
	static int Threshold(byte[] gray) {
		var bins = new int[256];
		long sum = 0, darkSum = 0;
		foreach (byte pixel in gray) { bins[pixel]++; sum += pixel; }
		int dark = 0, threshold = 0;
		double best = 0;
		for (int i = 0; i < 255; i++) {
			dark += bins[i];
			darkSum += (long)i * bins[i];
			int light = gray.Length - dark;
			if (dark == 0 || light == 0) continue;
			double delta = darkSum / (double)dark - (sum - darkSum) / (double)light;
			double variance = dark * (double)light * delta * delta;
			if (variance > best) { best = variance; threshold = i; }
		}
		return threshold;
	}
}
