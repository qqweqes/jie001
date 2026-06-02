# 浩辰 CAD 物流设备统计插件

基于 .NET Framework 4.8 与浩辰 CAD .NET API 开发的插件，用于物流设备图纸的自动分类统计、汇总展示与 Excel 导出。

## 功能概览

- **设备识别与分类**：按图层名、块属性、线条长度/面积识别皮带机、提升机、风管、电控箱、风机等设备。
- **数据统计与异常检测**：按类型/区域汇总，检测缺失属性、重复块名、参数异常，并在 CAD 中高亮异常图元。
- **Excel 导出**：使用 EPPlus 导出设备明细、汇总报表及设备类型占比饼图，无需安装 Office。
- **自定义规则**：通过 `Config/EquipmentRules.json` 配置识别规则，无需重新编译。

## 浩辰版本与运行环境

- 浩辰 CAD **2025 及以上**，**64 位**。
- .NET Framework 4.8。
- 本插件目标平台为 **x64**，请使用“x64”配置编译。

## 引用浩辰 CAD API DLL（浩辰 CAD 2025）

本插件针对**浩辰 CAD 2025** 使用以下类库（无需 AutoCAD 的 AcCoreMgd、AcDbMgd、AcMgd）：

- **GrxCAD.Interop.dll**
- **GcCoreMgd.dll**
- **GcDbMgd.dll**
- **GcMgd.dll**

请将上述 DLL 从浩辰 CAD 2025 安装目录（或随附的 .NET 二次开发包）复制到项目下的 **Lib** 文件夹，详见 `Lib\README.txt`。若 DLL 位于安装目录的某子目录，请在 `CadPlugins.csproj` 中把对应 `Reference` 的 `HintPath` 改为实际路径。

> 代码使用 **GrxCAD.*** 命名空间（GrxCAD.Runtime、GrxCAD.ApplicationServices、GrxCAD.DatabaseServices、GrxCAD.Geometry），与 AutoCAD .NET API 结构兼容。

## NuGet 包还原

项目使用 **packages.config** 方式引用 EPPlus、Newtonsoft.Json。首次打开解决方案后：

- 在 Visual Studio 中右键解决方案 → “还原 NuGet 程序包”；
- 或在本目录执行：`nuget restore CadPlugins.sln`（需已安装 NuGet CLI）。

## 编译与输出

1. 在 Visual Studio 中选择配置 **Debug | x64** 或 **Release | x64**。
2. 生成后，输出在 `bin\x64\Debug\` 或 `bin\x64\Release\`。
3. 将 **WmsEquipmentPlugin.dll**（输出文件名，与插件1 的 CadPlugins.dll 区分）、**Config\EquipmentRules.json** 以及 EPPlus、Newtonsoft.Json 等依赖 DLL 一并复制到同一目录（或浩辰的“支持文件搜索路径”中），确保运行时能加载配置与依赖。

## 插件加载与测试

### 方式一：自动加载（推荐）

使用 **CadPluginsAutoload.lsp** 可在浩辰启动时自动加载插件，并在“加载应用程序”的启动组中可见。步骤：

1. 将 **CadPluginsAutoload.lsp**（位于项目根目录）复制到与 **WmsEquipmentPlugin.dll** 同一目录。
2. 用记事本打开该 LSP，将路径 `D:/WmsPlugins/LogisticsStat/WmsEquipmentPlugin.dll` 改为您实际的 DLL 完整路径（可用 `/`）。
3. 在浩辰中输入 **APPLOAD** → **启动组** → **内容** → **添加**，选择该 LSP 并确定。
4. 重启浩辰后插件自动加载；在“加载应用程序”中可看到该启动项。

详见 `操作说明.txt` 第二节“自动加载”。

### 方式二：手动加载

1. 启动浩辰 CAD，打开一张包含块参照、图层的图纸（或空白图用于验证命令）。
2. 在命令行输入 **NETLOAD**，选择已生成的 **WmsEquipmentPlugin.dll** 并打开。
3. 加载成功后，在命令行输入（**WMS** 前缀，与插件1 的 LC* 区分）：
   - **WMS0STAT**：全图统计，在命令行输出汇总并弹出统计结果窗口；若有异常会尝试在图中高亮。
   - **WMS0SEL**：手动框选所需统计内容，其余功能与 **WMS0STAT** 一致（WMS 后接「0」，ASCII 序早于 WMSADDATT）。
   - **WMSEXPT**：执行统计并弹出“另存为”对话框，将结果导出为 Excel（设备明细 + 汇总报表 + 饼图）。

## 配置文件说明

**Config/EquipmentRules.json** 结构示例：

- **LayerMappings**：图层名（或关键字）→ 设备类型。图层名包含键即视为该类型。
- **BlockAttributeRules**：块名匹配模式、属性 Tag 对应“型号”“位置”，以及位置关键字列表。
- **LengthAreaRules**：参与长度/面积统计的图层、是否合并线段、容差、长度/面积合理范围（用于异常检测）。

修改此文件后无需重新编译，重新执行 **WMS0STAT** / **WMSEXPT** 即可生效。

### 电机规则配置（`Config/MotorRuleColumns.json`、`Config/MotorRuleSelection.json`）

- **MotorRuleColumns.json**：规则配置1（9 列）、规则配置2（13 列）表头定义。
- **MotorRuleSelection.json**：
  - **Extract**：从物料名称/规格/编码中解析「减速机系列」「减速箱机座号」的正则（可增删）。
  - **Rule2Routes**：当系列+机座号匹配表中任一条时，使用 **规则配置2**；否则使用 **规则配置1**（`*` 表示该字段任意）。
- 在电机配置弹窗中 **选取物料** 后，上述两列自动填入且为只读，并自动切换到对应规则 Tab（另一 Tab 禁用）。

### 明细表电机主行 / 附带行

- **主行**：完整设备信息 + 第 1 台电机的型号/编号；**设备编号、物料编码** 仅在主行。
- **附带行**：双驱及以上（或弹窗内「增加电机」）时，在主行下方自动生成，**仅显示电机型号、电机编号**。
- 默认电机数 = **驱动数**（单驱 1、双驱 2…）；弹窗点 **「增加电机」** 可超过驱动数（最多 8 台）。
- **每台电机编号** 在弹窗内各自 **「选取物料」**，保存在 JSON 中，互不共用。
- **写回图纸**：明细表列内容以同名块属性（Tag）写入**设备块**。**设备编号**图面可见（值为单元格 `A01` 等形式）；**物料编码**、**电机型号/编码**为隐藏属性（不显示在图面，仅存储数据）。电机属性**仅在该台已配置**时添加 `电机型号1`、`电机编码1` …，不预写空槽位。编号块仍显示 `NO.A01`；电机规则 JSON 仍保存在 `PCFG1`。

## 调试步骤

1. 在 Visual Studio 中打开解决方案，设置启动项目为“无”（或外部程序）。
2. 菜单 **调试** → **附加到进程**，选择 **GstarCAD.exe**（或当前浩辰主进程名）。
3. 在代码中设置断点（如 `PluginCommands.WmsStat`、`StatisticsService.Run`）。
4. 在浩辰中 NETLOAD 本插件后输入 **WMS0STAT** 或 **WMSEXPT**，即可命中断点。

## 可选：生成后自动复制到浩辰目录

若希望每次生成后将 DLL 复制到浩辰支持路径，可在 `CadPlugins.csproj` 末尾取消注释“CopyToGstarCAD”目标，并修改目标路径为您的浩辰安装目录，例如：

```xml
<Target Name="CopyToGstarCAD" AfterTargets="Build">
  <Copy SourceFiles="$(OutputPath)$(AssemblyName).dll" DestinationFolder="C:\Program Files\GstarCAD 2025\Support\" />
</Target>
```

## 扩展建议

- **规则配置 UI**：在统计结果窗口中增加“编辑规则”入口，将图层映射、属性关键字写回 EquipmentRules.json。
- **多图纸批量处理**：遍历文件夹或多张图纸，对每张图执行统计并合并导出为多工作表或汇总 Excel。
- **甲方定制字段**：在 EquipmentModel 与 Excel 导出中增加“设备编码、厂家、安装日期”等，由块属性或规则配置映射。
