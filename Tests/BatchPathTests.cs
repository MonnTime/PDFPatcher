using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PDFPatcher.Services;
using static PDFPatcher.Services.PathIssueKind;

static class BatchPathTests
{
	static int _Count;
	static readonly BatchPath A = new BatchPath(1, "A.pdf");
	static readonly BatchPath B = new BatchPath(2, "B.pdf");
	static readonly BatchPath[] Inputs = { A, B };

	static string Snapshot() {
		using (var hash = SHA256.Create()) {
			return String.Join("\n", Directory.GetFileSystemEntries(".", "*", SearchOption.AllDirectories)
				.OrderBy(p => p).Select(p => Directory.Exists(p) ? p + "/" :
					p + ":" + Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(p)))));
		}
	}

	static void Test(string name, BatchPath[] outputs, BatchPath[] inputs = null,
		BatchOperation operation = BatchOperation.Write, params PathIssue[] expected) {
		var before = Snapshot();
		var issues = BatchPathPreflight.Check(operation, inputs ?? Inputs, outputs);
		if (before != Snapshot() || issues.Count != expected.Length || expected.Any(e =>
			!issues.Any(i => i.Kind == e.Kind && Match(i.Item, e.Item) && Match(i.Related, e.Related)
				&& i.Blocking == (i.Kind != ConfirmOverwrite && i.Kind != SkipRename && i.Kind != ConfirmInPlace)
				&& i.Message.Contains(i.Item.FileName) && i.Message.Contains("行")))) {
			throw new Exception(name + ": " + String.Join("; ", issues.Select(i => i.Message)));
		}
		_Count++;
	}

	static bool Match(BatchPath actual, BatchPath expected) {
		return expected == null ? actual == null : actual != null && actual.Row == expected.Row
			&& actual.FileName == expected.FileName;
	}

	static PathIssue Issue(PathIssueKind kind, BatchPath item, BatchPath other = null) {
		BatchPath Full(BatchPath p) => p == null ? null : new BatchPath(p.Row, Path.GetFullPath(p.FileName));
		return new PathIssue(kind, kind == InvalidPath ? item : Full(item), "", Full(other));
	}

	static int Main() {
		try {
			Directory.SetCurrentDirectory(Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "samples")).FullName);
			Directory.CreateDirectory("sub");
			foreach (var path in new[] { "A.pdf", "B.pdf", "D.pdf", "sub/A.pdf", "AppConfig.json" }) {
				File.WriteAllText(path, path);
			}
			var toB = new BatchPath(1, "B.pdf");
			var toA = new BatchPath(2, "A.pdf");
			var c = new BatchPath(2, "new/C.pdf");
			var d = new BatchPath(1, "D.pdf");
			Test("不同目录同名", new[] { new BatchPath(1, "C.pdf"), c });
			Test("合并复用", new[] { c }, new[] { A, new BatchPath(2, "A.pdf") });
			foreach (var reverse in new[] { false, true }) {
				var inputs = reverse ? Inputs.Reverse().ToArray() : Inputs;
				Test("链式", reverse ? new[] { c, toB } : new[] { toB, c }, inputs, BatchOperation.Rename,
					Issue(OutputIsInput, toB, B));
				Test("交换", reverse ? new[] { toA, toB } : new[] { toB, toA }, inputs, BatchOperation.Rename,
					Issue(OutputIsInput, toB, B), Issue(OutputIsInput, toA, A));
				var first = new BatchPath(reverse ? 2 : 1, "D.pdf");
				var second = new BatchPath(reverse ? 1 : 2, "d.pdf");
				Test("重复已有目标", new[] { first, second }, inputs, BatchOperation.Write, Issue(DuplicateOutput, second, first));
			}
			var same = new BatchPath(1, Path.ChangeExtension("sub/.././a", ".pdf"));
			Test("同源", new[] { same }, expected: Issue(OutputIsInput, same, A));
			Test("跳过", new[] { same }, Inputs, BatchOperation.Rename, Issue(SkipRename, same, A));
			Test("原位", new[] { same }, Inputs, BatchOperation.SaveInPlace, Issue(ConfirmInPlace, same, A));
			Test("另存", new[] { toB }, Inputs, BatchOperation.SaveInPlace, Issue(OutputIsInput, toB, B));
			Test("已有", new[] { d }, expected: Issue(ConfirmOverwrite, d));
			Test("缺失", new[] { d }, new[] { A, c }, BatchOperation.Write, Issue(MissingInput, c), Issue(ConfirmOverwrite, d));
			foreach (var path in new[] { "sub", "D.pdf/child.pdf" }) {
				var dir = new BatchPath(2, path);
				Test("目录冲突", new[] { dir }, expected: Issue(DirectoryConflict, dir));
			}
			var parent = new BatchPath(1, "new");
			Test("计划目录冲突", new[] { c, parent }, expected: Issue(DirectoryConflict, c, parent));
			foreach (var path in new[] { "", "NUL.pdf", "a?.pdf", "<作者>.pdf", "foo/", "a.pdf ", "a.pdf:stream", "C:relative.pdf" }) {
				var bad = new BatchPath(2, path);
				Test("第二行非法", new[] { parent, bad }, expected: Issue(InvalidPath, bad));
			}
			foreach (var path in new[] { "作者.pdf", "拆分[2].pdf", "章节.pdf", "out/A.pdf" }) {
				var first = new BatchPath(1, path);
				var second = new BatchPath(path == "章节.pdf" ? 1 : 2, "./" + path);
				Test(path, new[] { first, second }, new[] { A, new BatchPath(2, "sub/A.pdf") },
					BatchOperation.Write, Issue(DuplicateOutput, second, first));
			}
			Console.WriteLine("PASS: {0} cases; directory listings and SHA-256 unchanged.", _Count);
			return 0;
		}
		catch (Exception ex) {
			Console.Error.WriteLine(ex);
			return 1;
		}
	}
}
