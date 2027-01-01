using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using PDFPatcher.Common;

namespace PDFPatcher.Services;

internal sealed class UpdateChecker
{
	internal Func<CancellationToken, byte[]> Fetch { get; set; } = Download;

	internal Task<(bool Newer, string Message, string Url)> Check(CancellationToken token) => Task.Run(() => {
		using var stream = new MemoryStream(Fetch(token));
		token.ThrowIfCancellationRequested();
		using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
		var document = new XmlDocument { XmlResolver = null };
		document.Load(reader);
		var root = document.DocumentElement;
		if (root?.Name != Constants.AppEngName || !Version.TryParse(root.GetAttribute("version"), out var version)) {
			throw new XmlException();
		}
		bool newer = version > new Version(ProductInfo.Version);
		var title = newer ? "发现新版本：" : "未发现新版本。服务器版本：";
		return (newer, $"{title}{version} {root.GetAttribute("date")}\n\n{root["content"]?.InnerText}", newer ? root.GetAttribute("url") : null);
	}, token);

	static byte[] Download(CancellationToken token) {
		var address = new UriBuilder(Constants.AppUpdateFile) { Scheme = Uri.UriSchemeHttps, Port = -1 };
		var request = WebRequest.CreateHttp(address.Uri);
		request.Timeout = request.ReadWriteTimeout = 10000;
		using var abort = token.Register(request.Abort);
		using var response = request.GetResponse();
		using var stream = response.GetResponseStream();
		using var data = new MemoryStream();
		var buffer = new byte[8192];
		int count;
		while ((count = stream.Read(buffer, 0, buffer.Length)) > 0) {
			if (data.Length + count > 1024 * 1024) throw new XmlException();
			data.Write(buffer, 0, count);
		}
		return data.ToArray();
	}
}
