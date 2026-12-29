using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;

namespace PDFPatcher.Services
{
	internal enum BatchOperation { Write, Rename, SaveInPlace }
	internal enum PathIssueKind
	{
		InvalidPath, MissingInput, OutputIsInput, DuplicateOutput, DirectoryConflict,
		ConfirmOverwrite, ConfirmInPlace, SkipRename
	}

	// 行号由调用方提供；同一行可派生多个输出。文件名、扩展名和基准目录须先展开。
	internal sealed class BatchPath
	{
		internal readonly int Row;
		internal readonly string FileName;

		internal BatchPath(int row, string fileName) {
			Row = row;
			FileName = fileName;
		}
	}

	internal sealed class PathIssue
	{
		internal readonly PathIssueKind Kind;
		internal readonly BatchPath Item;
		internal readonly BatchPath Related;
		internal readonly string Message;

		internal bool Blocking {
			get {
				return Kind != PathIssueKind.ConfirmOverwrite && Kind != PathIssueKind.ConfirmInPlace
					&& Kind != PathIssueKind.SkipRename;
			}
		}

		internal PathIssue(PathIssueKind kind, BatchPath item, string reason, BatchPath related = null) {
			Kind = kind;
			Item = item;
			Related = related;
			Message = String.Format("第 {0} 行：{1}：{2}", item.Row, reason, item.FileName);
			if (related != null) {
				Message += String.Format("（关联第 {0} 行：{1}）", related.Row, related.FileName);
			}
		}
	}

	internal static class BatchPathPreflight
	{
		static readonly Regex ReservedName = new Regex(
			@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

		// 调用方须先排除全部 Blocking，再处理跳过及确认；执行前重新检查。
		internal static List<PathIssue> Check(BatchOperation operation, IEnumerable<BatchPath> inputs, IEnumerable<BatchPath> outputs) {
			var issues = new List<PathIssue>();
			var sources = new Dictionary<string, BatchPath>(StringComparer.OrdinalIgnoreCase);
			var targets = new Dictionary<string, BatchPath>(StringComparer.OrdinalIgnoreCase);
			var reused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var input in inputs) {
				var source = Normalize(input, issues);
				if (source == null) {
					continue;
				}
				if (sources.ContainsKey(source.FileName)) {
					reused.Add(source.FileName);
				}
				sources[source.FileName] = source;
				if (CheckFile(source, issues) == false) {
					issues.Add(new PathIssue(PathIssueKind.MissingInput, source, "找不到输入文件"));
				}
			}

			foreach (var output in outputs) {
				var target = Normalize(output, issues);
				if (target == null) {
					continue;
				}
				BatchPath first;
				if (targets.TryGetValue(target.FileName, out first)) {
					duplicates.Add(target.FileName);
					issues.Add(new PathIssue(PathIssueKind.DuplicateOutput, target, "多个输出指向同一文件", first));
				}
				else {
					targets.Add(target.FileName, target);
				}
			}

			foreach (var target in targets.Values) {
				BatchPath other;
				for (var dir = Path.GetDirectoryName(target.FileName); dir != null; dir = Path.GetDirectoryName(dir)) {
					if (targets.TryGetValue(dir, out other) || sources.TryGetValue(dir, out other)) {
						issues.Add(new PathIssue(PathIssueKind.DirectoryConflict, target, "所需目录也是本批次的文件", other));
						break;
					}
				}
				var exists = CheckFile(target, issues);
				if (sources.TryGetValue(target.FileName, out other)) {
					var ownFile = target.Row == other.Row && !reused.Contains(target.FileName) && !duplicates.Contains(target.FileName);
					if (ownFile && operation == BatchOperation.Rename) {
						issues.Add(new PathIssue(PathIssueKind.SkipRename, target, "源文件与目标同名，跳过重命名", other));
					}
					else if (ownFile && operation == BatchOperation.SaveInPlace) {
						issues.Add(new PathIssue(PathIssueKind.ConfirmInPlace, target, "需单独确认并保护原文件后保存", other));
					}
					else {
						issues.Add(new PathIssue(PathIssueKind.OutputIsInput, target, "输出将覆盖本批次的输入文件", other));
					}
				}
				else if (exists == true && !duplicates.Contains(target.FileName)) {
					issues.Add(new PathIssue(PathIssueKind.ConfirmOverwrite, target, "文件已存在，请确认是否覆盖"));
				}
			}
			return issues;
		}

		static BatchPath Normalize(BatchPath item, List<PathIssue> issues) {
			try {
				var path = (item.FileName ?? String.Empty).Replace('/', '\\');
				var root = Path.GetPathRoot(path);
				if (String.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\?\") || path.StartsWith(@"\\.\")
					|| root == @"\" || root.EndsWith(":") || path.Length == root.Length) {
					throw new ArgumentException();
				}
				var parts = path.Substring(root.Length).Split('\\');
				foreach (var part in parts) {
					if (part == "." || part == "..") {
						continue;
					}
					if (part.EndsWith(".") || part.EndsWith(" ") || part.Length > 255
						|| part.IndexOfAny(InvalidChars) >= 0 || ReservedName.IsMatch(part)) {
						throw new ArgumentException();
					}
				}
				var name = parts[parts.Length - 1];
				if (name.Length == 0 || name == "." || name == "..") {
					throw new ArgumentException();
				}
				return new BatchPath(item.Row, Path.GetFullPath(path));
			}
			catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException || ex is SecurityException) {
				issues.Add(new PathIssue(PathIssueKind.InvalidPath, item, "文件路径无效或无法解析"));
				return null;
			}
		}

		// File.Exists 会把访问失败也当成不存在。逐级检查，允许尚未创建的目录。
		static bool? CheckFile(BatchPath item, List<PathIssue> issues) {
			var exists = false;
			for (var path = item.FileName; path != null; path = Path.GetDirectoryName(path)) {
				try {
					var attributes = File.GetAttributes(path);
					if ((attributes & FileAttributes.ReparsePoint) != 0) {
						issues.Add(new PathIssue(PathIssueKind.InvalidPath, item, "无法确定重解析点的实际路径：" + path));
						return null;
					}
					var file = path == item.FileName;
					if (file == ((attributes & FileAttributes.Directory) != 0)) {
						issues.Add(new PathIssue(PathIssueKind.DirectoryConflict, item, file ? "文件路径指向目录" : "上级路径是文件：" + path));
						return null;
					}
					exists |= file;
				}
				catch (IOException ex) when ((ex is FileNotFoundException || ex is DirectoryNotFoundException) && Path.GetDirectoryName(path) != null) {
					continue;
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException || ex is ArgumentException || ex is NotSupportedException) {
					issues.Add(new PathIssue(PathIssueKind.InvalidPath, item, "无法检查路径：" + path));
					return null;
				}
			}
			return exists;
		}
	}
}
