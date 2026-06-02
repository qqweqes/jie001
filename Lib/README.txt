浩辰 CAD 2025 .NET 类库放置说明
================================

浩辰 CAD 2025 使用以下 DLL（无需 AutoCAD 的 AcCoreMgd、AcDbMgd、AcMgd）：

  - GrxCAD.Interop.dll
  - GcCoreMgd.dll
  - GcDbMgd.dll
  - GcMgd.dll

请将上述 DLL 从浩辰 CAD 2025 安装目录（或随附的 .NET 二次开发包）复制到本 Lib 文件夹。

若 DLL 位于安装目录子文件夹（如 E:\InstallSoftware2\HaoChenCad2025\ 下的某目录），可在 CadPlugins.csproj 中修改对应 Reference 的 HintPath 为实际路径，例如：
  <HintPath>E:\InstallSoftware2\HaoChenCad2025\Support\GcCoreMgd.dll</HintPath>

请使用与当前浩辰 CAD 版本匹配的 64 位 DLL，以确保与 64 位浩辰 CAD 兼容。
