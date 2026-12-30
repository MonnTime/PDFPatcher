using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// 在独立 x64 测试进程中使用 Windows 已注册的 PDF 文本筛选器，不添加搜索索引。
class OcrSearchFilter {
	[ComImport, Guid("89BCB740-6119-101A-BCB7-00DD010655AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IFilter {
		[PreserveSig] int Init(uint flags,uint count,IntPtr attributes,out uint result);
		[PreserveSig] int GetChunk(out Chunk chunk);
		[PreserveSig] int GetText(ref uint size,IntPtr buffer);
	}
	[StructLayout(LayoutKind.Sequential)]
	struct Chunk {
		public uint Id,BreakType,Flags,Locale;
		public Guid PropertySet;
		public uint PropertyKind;
		public IntPtr Property;
		public uint Source,Offset,Length;
	}
	[ComImport, Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IInitializeWithStream {
		void Initialize(System.Runtime.InteropServices.ComTypes.IStream stream,uint mode);
	}
	[DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]
	static extern int SHCreateStreamOnFileEx(string path,uint mode,uint attributes,bool create,IntPtr template,out System.Runtime.InteropServices.ComTypes.IStream result);

	static string Read(string file) {
		var filter=(IFilter)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5"),true));
		System.Runtime.InteropServices.ComTypes.IStream stream;
		Marshal.ThrowExceptionForHR(SHCreateStreamOnFileEx(Path.GetFullPath(file),0x20,0,false,IntPtr.Zero,out stream));
		IntPtr buffer=Marshal.AllocHGlobal(8192);
		try {
			((IInitializeWithStream)filter).Initialize(stream,0);
			uint flags;
			Marshal.ThrowExceptionForHR(filter.Init(0,0,IntPtr.Zero,out flags));
			var text=new StringBuilder();
			Chunk chunk;
			int hr;
			while((hr=filter.GetChunk(out chunk))>=0) {
				if((chunk.Flags&1)==0) continue;
				while(true) {
					uint length=4096;
					int status=filter.GetText(ref length,buffer);
					if(status==unchecked((int)0x80041701)) break;
					Marshal.ThrowExceptionForHR(status);
					if(length>4096 || text.Length>1000000)throw new InvalidDataException();
					text.Append(Marshal.PtrToStringUni(buffer,(int)length));
					if(status==0x41709 || length==0)break;
				}
			}
			if(hr!=unchecked((int)0x80041700))Marshal.ThrowExceptionForHR(hr);
			return text.ToString();
		}
		finally {
			Marshal.FreeHGlobal(buffer);
			Marshal.ReleaseComObject(filter);
			Marshal.ReleaseComObject(stream);
		}
	}

	static int Main() {
		try {
			var source=Read("a.pdf");
			if(source.Contains("测试"))throw new Exception("unexpected source text");
			foreach(var path in new[]{"first.pdf","again.pdf","book-out.pdf","book-again.pdf"}) {
				var text=Read(path);
				if(!text.Contains("测试"))throw new Exception("No exact match in "+path+": "+text);
				Console.WriteLine("PASS Windows PDF IFilter "+path);
			}
			return 0;
		}
		catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
	}
}
