# RapidOCR 本地研发组件

仅用于 T2.6 验证，尚未批准再分发。主程序不需要安装 Python。不要将运行时、模型、归档或生成的清单提交到仓库。

在 Windows x64、Windows PowerShell 5.1 下，从仓库根目录执行。`$archives` 为本地归档目录，内容和文件名见[锁定清单](../../OCR验证/SHA256SUMS.txt)。`$testApp` 为独立的 Release 测试副本。

```powershell
.\Components\RapidOCR\BuildOffline.ps1 -Archives $archives -Destination "$testApp\OCR\RapidOCR\1"
.\Tests\RapidOcrOffline.ps1 -Archives $archives
```

目标目录必须不存在。脚本先验 23 个归档，再使用包内解释器离线解包并生成 `manifest.json`。清单 SHA-256 必须与 `RapidOcrSession.ManifestHash` 一致。源码或归档变更后需重做组件审查、构建及互操作测试。测试脚本另建临时目录，运行后删除。停用时关闭程序，移走独立副本中的 `OCR\RapidOCR\1`。

程序使用 `-I -B -X utf8` 和私有搜索路径。子进程只接收 PNG 和协议头，模型在本地加载。Python 审计钩子限制套接字调用，仍需在系统级断网、全新普通用户和目标系统上复测。包内 `licenses` 仅汇集现有声明；模型、字典、FFmpeg、GEOS、OpenBLAS、OpenSSL、VC 运行库等的许可、NOTICE、源码提供及替换要求仍待发行审查。
