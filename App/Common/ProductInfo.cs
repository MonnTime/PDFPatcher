using System.Diagnostics;
using System.Reflection;

namespace PDFPatcher.Common;

internal static class ProductInfo
{
	// 由自动化宿主加载时，入口程序集也可能是测试程序。
	static readonly Assembly Product = typeof(App).Assembly;
	internal static readonly string Name = Product.GetCustomAttribute<AssemblyProductAttribute>().Product;
	internal static readonly string Version = FileVersionInfo.GetVersionInfo(Product.Location).ProductVersion;
}
