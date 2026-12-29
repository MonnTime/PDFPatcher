using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace PDFPatcher.Services;

internal static class RenameFileWriter
{
	// 只提交已校验的副本。未确认覆盖时即使目标在预检后出现，Move 也会拒绝覆盖。
	internal static void Write(string source, string target, bool overwrite, bool keepSource) {
		CheckCancellation();
		var folder = Path.GetDirectoryName(target);
		Directory.CreateDirectory(folder);
		var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
		var staged = false;
		try {
			using (var input = File.OpenRead(source)) {
				// 先独占创建，确保复制中途失败时也只清理本次创建的文件。
				using (File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
				staged = true;
				File.Copy(source, temp, true);
				CheckCancellation();
				using (var copy = File.OpenRead(temp))
				using (var hash = SHA256.Create()) {
					if (copy.Length != input.Length || !hash.ComputeHash(input).SequenceEqual(hash.ComputeHash(copy))) {
						throw new IOException("临时副本校验失败：" + target);
					}
				}
				CheckCancellation();
				if (overwrite) {
					File.Replace(temp, target, null);
				}
				else {
					File.Move(temp, target);
				}
				staged = false;
			}
		}
		finally {
			if (staged && File.Exists(temp)) {
				File.SetAttributes(temp, FileAttributes.Normal);
				File.Delete(temp);
			}
		}
		if (!keepSource) {
			try {
				File.Delete(source);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
				throw new IOException($"已生成 {target}，但未能移除源文件：{ex.Message}", ex);
			}
		}
	}

	static void CheckCancellation() {
		if (AppContext.Abort) {
			throw new OperationCanceledException();
		}
	}
}
