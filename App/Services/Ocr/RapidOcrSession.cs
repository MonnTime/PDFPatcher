using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PDFPatcher.Model;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace PDFPatcher.Services.Ocr;

internal sealed class RapidOcrSession : IOcrSession
{
	const string ManifestHash = "DB3976A9E55D5DCB6B190A108841F71023A3D3B7797710995C49912F973F44CA";
	internal static string Root => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "OCR", "RapidOCR", "1");
	readonly string _Job = Guid.NewGuid().ToString("N");
	readonly Process _Child = new();
	readonly object _WriteLock = new();
	readonly OcrWorkspace _Workspace;
	int _Request;
	bool _Stopped;
	internal int ProcessId => _Child.Id;

	static string Hash(Stream file) {
		using var sha = SHA256.Create();
		return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
	}

	internal static void VerifyPackage(bool cancellable) {
		if (!Environment.Is64BitOperatingSystem) throw new PlatformNotSupportedException("离线识别要求 64 位 Windows。");
		string manifest = Path.Combine(Root, "manifest.json");
		if (!File.Exists(manifest)) throw new FileNotFoundException("未找到 RapidOCR 离线组件。");
		var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		void Collect(DirectoryInfo dir) {
			foreach (var entry in dir.EnumerateFileSystemInfos()) {
				if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("组件目录包含重解析点。");
				if (entry is DirectoryInfo child) Collect(child);
				else if (!files.Add(entry.FullName)) throw new IOException("组件包含重复文件。");
			}
		}
		for (var dir = new DirectoryInfo(Root); dir != null; dir = dir.Parent) {
			if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("组件路径经过重解析点。");
		}
		Collect(new DirectoryInfo(Root));
		files.Remove(manifest);
		using var input = File.OpenRead(manifest);
		if (input.Length > 1024 * 1024 || Hash(input) != ManifestHash) throw new InvalidDataException("离线识别组件清单版本或摘要不符。");
		input.Position = 0;
		using var reader = new StreamReader(input, Encoding.UTF8);
		var data = (Map)PowerJson.Json.Parse(reader.ReadToEnd());
		foreach (Map entry in (IList<object>)data["files"]) {
			if (cancellable) OcrBatch.CheckCancellation();
			string path = Path.GetFullPath(Path.Combine(Root, (string)entry["path"]));
			if (!files.Remove(path)) throw new IOException("离线组件缺少文件：" + entry["path"]);
			using var file = File.OpenRead(path);
			if (file.Length != (long)entry["size"] || !String.Equals(Hash(file), (string)entry["sha256"], StringComparison.OrdinalIgnoreCase)) {
				throw new InvalidDataException("离线组件文件摘要不符：" + entry["path"]);
			}
		}
		if (files.Count != 0) throw new InvalidDataException("离线组件目录包含未登记文件。");
	}

	internal RapidOcrSession() {
		VerifyPackage(true);
		_Workspace = new OcrWorkspace();
		try {
			var start = new ProcessStartInfo(Path.Combine(Root, "runtime", "python.exe"), "-I -B -X utf8 worker.py") {
				WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
				RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
			};
			start.EnvironmentVariables.Clear();
			start.EnvironmentVariables["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
			start.EnvironmentVariables["PATH"] = Path.Combine(Root, "runtime") + ";" + Environment.SystemDirectory;
			foreach (var key in new[] { "TEMP", "TMP", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CACHE_HOME" }) {
				start.EnvironmentVariables[key] = _Workspace.Folder;
			}
			_Child.StartInfo = start;
			_Child.Start();
			// 不保留 stderr：第三方库可能把识别原文或路径写到诊断流。
			_ = _Child.StandardError.BaseStream.CopyToAsync(Stream.Null);
			OcrProtocol.Ready(Exchange("hello", "ready", 30000));
		}
		catch {
			Stop(false);
			throw;
		}
	}

	public void ReadImage(string file, OcrWorkspace workspace, OcrOptions options, List<TextLine> lines) {
		using var image = new FreeImageAPI.FreeImageBitmap(file);
		OcrProtocol.CheckSize(image.Width, image.Height);
		using var mono = options.PreserveColor ? null : image.GetColorConvertedInstance(FreeImageAPI.FREE_IMAGE_COLOR_DEPTH.FICD_01_BPP_THRESHOLD);
		using var bitmap = (mono ?? image).ToBitmap();
		using var png = new MemoryStream();
		bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
		if (png.Length > OcrProtocol.PngMax) throw new InvalidDataException("识别图片超过 64 MiB。");
		lines.AddRange(Recognize(png.ToArray(), bitmap.Width, bitmap.Height, options.OcrLangID));
	}

	internal List<TextLine> Recognize(byte[] png, int width, int height, int language) {
		try {
			var response = Exchange("recognize", "result", 60000, png, width, height, language);
			return OcrProtocol.Lines(response, width, height);
		}
		catch {
			Stop(false);
			throw;
		}
	}

	Map Exchange(string type, string response, int timeout, byte[] png = null, int w = 0, int h = 0, int language = 0) {
		if (_Stopped) throw new ObjectDisposedException(nameof(RapidOcrSession));
		OcrBatch.CheckCancellation();
		int id = _Request++;
		var clock = Stopwatch.StartNew();
		var task = Task.Run(() => {
			lock (_WriteLock) {
				OcrProtocol.Send(_Child.StandardInput.BaseStream, _Job, id, type, png, w, h, language);
			}
			return OcrProtocol.Receive(_Child.StandardOutput.BaseStream, _Job, id, response);
		});
		while (!task.IsCompleted) {
			if (AppContext.Abort || clock.ElapsedMilliseconds >= timeout) {
				_ = task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
				Stop(AppContext.Abort);
				OcrBatch.CheckCancellation();
				throw new TimeoutException("离线识别组件响应超时。");
			}
			Thread.Sleep(20);
		}
		OcrBatch.CheckCancellation();
		return task.GetAwaiter().GetResult();
	}

	void Stop(bool graceful) {
		if (_Stopped) return;
		_Stopped = true;
		try {
			if (_Child.HasExited) return;
			if (graceful) {
				var type = AppContext.Abort ? "cancel" : "shutdown";
				_ = Task.Run(() => {
					try {
						lock (_WriteLock) {
							OcrProtocol.Send(_Child.StandardInput.BaseStream, _Job, _Request, type, null, 0, 0, 0);
						}
					}
					catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
				});
				if (_Child.WaitForExit(2000)) return;
			}
			_Child.Kill();
			if (!_Child.WaitForExit(2000)) throw new IOException("未能回收本次识别进程。");
		}
		catch (InvalidOperationException) { /* 未启动或已退出 */ }
		finally {
			_Child.Dispose();
			_Workspace.Dispose();
		}
	}

	public void Dispose() => Stop(true);
}
