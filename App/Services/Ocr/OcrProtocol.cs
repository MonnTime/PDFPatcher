using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PDFPatcher.Model;
using PowerJson;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace PDFPatcher.Services.Ocr;

internal static class OcrProtocol
{
	const int HeaderMax = 8 << 20;
	internal const int PngMax = 64 << 20;
	static readonly UTF8Encoding Utf8 = new(false, true);
	static readonly string[] Models = [
		"090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f",
		"e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c",
		"6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884"
	];

	static InvalidDataException Invalid() => new("离线识别组件返回的数据无效。");

	internal static void CheckSize(int width, int height) {
		if (width is <= 0 or > 10000 || height is <= 0 or > 10000 || (long)width * height > 20000000) {
			throw new InvalidDataException($"图片 {width}×{height} 超出离线识别范围。");
		}
	}

	internal static void Send(Stream stream, string job, int id, string type, byte[] png, int w, int h, int language) {
		var message = new Dictionary<string, object> { ["v"] = 1, ["type"] = type, ["job"] = job, ["id"] = id };
		if (png != null) {
			CheckSize(w, h);
			if (png.Length is 0 or > PngMax) throw new InvalidDataException("识别图片为空或超过 64 MiB。");
			message["width"] = w;
			message["height"] = h;
			message["language"] = language;
			message["level"] = "line";
		}
		var header = Utf8.GetBytes(Json.ToJson(message));
		using var writer = new BinaryWriter(stream, Utf8, true);
		writer.Write(header.Length);
		writer.Write(png?.Length ?? 0);
		writer.Write(header);
		if (png != null) writer.Write(png);
		writer.Flush();
	}

	internal static Map Receive(Stream stream, string job, int id, string type) {
		using var reader = new BinaryReader(stream, Utf8, true);
		var length = reader.ReadUInt32();
		if (length is 0 or > HeaderMax || reader.ReadUInt32() != 0) throw Invalid();
		var bytes = reader.ReadBytes((int)length);
		if (bytes.Length != length) throw new EndOfStreamException("离线识别组件提前退出。");
		var text = Utf8.GetString(bytes);
		// 在递归解析前限制嵌套。只读 JSON 基本类型，不按消息中的类型名反序列化。
		bool quoted = false;
		int depth = 0;
		for (int i = 0; i < text.Length; i++) {
			char ch = text[i];
			if (quoted && ch == '\\') { i++; continue; }
			if (ch == '"') quoted = !quoted;
			if (quoted) continue;
			if (ch is '[' or '{') depth++;
			if (ch is ']' or '}') depth--;
			if (depth is < 0 or > 6 || depth == 0 && i != text.Length - 1) throw Invalid();
		}
		if (quoted || depth != 0 || Json.Parse(text) is not Map data || data["v"] is not 1L
			|| !Equals(data["job"], job) || !Equals(data["id"], (long)id) || !Equals(data["type"], type)) throw Invalid();
		return data;
	}

	internal static void Ready(Map msg) {
		if (msg["provider"] is not "CPUExecutionProvider" || msg["engine"] is not "3.10.1" || msg["parameters"] is not 1L
			|| msg["languages"] is not IList<object> languages || !languages.SequenceEqual(new object[] { 2052L, 1033L })
			|| msg["models"] is not IList<object> models || !models.SequenceEqual(Models)) {
			throw new InvalidDataException("离线识别组件的模型或版本不匹配。");
		}
	}

	static double Number(object value) => value switch {
		long n => n,
		double d when !Double.IsNaN(d) && !Double.IsInfinity(d) => d,
		_ => throw Invalid()
	};

	internal static List<TextLine> Lines(Map msg, int w, int h) {
		if (!Equals(msg["width"], (long)w) || !Equals(msg["height"], (long)h)
			|| msg["lines"] is not IList<object> lines || lines.Count > 10000) throw Invalid();
		if (msg["status"] is "empty" && lines.Count == 0) return [];
		if (msg["status"] is "unsupported") throw new InvalidDataException("当前图片方向或识别选项不受支持。");
		if (msg["status"] is "failed") throw new InvalidDataException("离线识别失败。");
		if (msg["status"] is not "ok" || lines.Count == 0) throw Invalid();
		var output = new List<TextLine>();
		int chars = 0;
		foreach (var value in lines) {
			if (value is not Map line || line["text"] is not string text || String.IsNullOrWhiteSpace(text)
				|| (chars += text.Length) > 1000000 || text.Any(Char.IsControl) || line["direction"] is not "horizontal"
				|| Number(line["score"]) is < 0 or > 1 || line["quad"] is not IList<object> points || points.Count != 8) throw Invalid();
			var q = points.Select(Number).ToArray();
			for (int i = 0; i < 8; i += 2) {
				int j = (i + 2) % 8, k = (i + 4) % 8;
				if (q[i] < 0 || q[i] > w || q[i + 1] < 0 || q[i + 1] > h
					|| (q[j] - q[i]) * (q[k + 1] - q[i + 1]) <= (q[j + 1] - q[i + 1]) * (q[k] - q[i])) throw Invalid();
			}
			if (q[0] >= q[2] || q[1] >= q[7] || q[4] <= q[6] || q[5] <= q[3]) throw Invalid();
			var x = new[] { q[0], q[2], q[4], q[6] };
			var y = new[] { q[1], q[3], q[5], q[7] };
			var region = new Bound((float)Math.Floor(x.Min()), (float)Math.Ceiling(y.Max()), (float)Math.Ceiling(x.Max()), (float)Math.Floor(y.Min()));
			output.Add(new TextLine(new TextInfo { Text = text, Region = region, Size = region.Height, LetterWidth = region.Width / text.Length }));
		}
		return output;
	}
}
