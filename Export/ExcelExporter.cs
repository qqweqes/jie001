using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CadPlugins.Models;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace CadPlugins.Export
{
    /// <summary>
    /// 使用 EPPlus 导出设备统计到 Excel：工作表1设备明细（含序号、表头样式、居中、冻结、自动列宽）；工作表2总览表（按类型、无面积、排序合并、冻结、列宽、长度无小数）
    /// </summary>
    public class ExcelExporter
    {
        /// <summary>
        /// 导出到指定路径；若路径为空则使用默认文件名（图纸名称_统计日期.xlsx）并弹出保存对话框
        /// </summary>
        public string Export(StatisticsResult result, string savePath = null)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            // EPPlus 4.x 无需设置 LicenseContext；若升级到 EPPlus 5.0+ 需取消下行注释并设置非商业/商业许可
            // ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

            var fileName = string.IsNullOrWhiteSpace(savePath)
                ? result.DrawingName + "_" + result.StatTime.ToString("yyyyMMdd_HHmmss") + ".xlsx"
                : Path.GetFileName(savePath);
            var dir = string.IsNullOrWhiteSpace(savePath) ? "" : Path.GetDirectoryName(savePath);
            if (string.IsNullOrWhiteSpace(savePath) || string.IsNullOrEmpty(dir))
                savePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), fileName);

            using (var package = new ExcelPackage())
            {
                // 工作表1：设备明细
                var wsDetail = package.Workbook.Worksheets.Add("设备明细");
                WriteDetailSheet(wsDetail, result);

                // 工作表2：汇总表（设备明细三列：设备名称、型号、数量，升序排序后合并）
                var wsSummary = package.Workbook.Worksheets.Add("汇总表");
                WriteSummarySheet(wsSummary, result);

                try
                {
                    var fi = new FileInfo(savePath);
                    package.SaveAs(fi);
                    return fi.FullName;
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new InvalidOperationException("无法写入该路径，请检查权限或选择其他保存位置。" + ex.Message, ex);
                }
                catch (IOException ex)
                {
                    throw new InvalidOperationException("保存文件时发生 IO 错误：" + ex.Message, ex);
                }
            }
        }

        private static void WriteDetailSheet(ExcelWorksheet ws, StatisticsResult result)
        {
            const int colCount = 15;
            ws.Cells[1, 1].Value = "序号";
            ws.Cells[1, 2].Value = "设备名称";
            ws.Cells[1, 3].Value = "型号";
            ws.Cells[1, 4].Value = "数量";
            ws.Cells[1, 5].Value = "设备宽";
            ws.Cells[1, 6].Value = "设备长";
            ws.Cells[1, 7].Value = "驱动数";
            ws.Cells[1, 8].Value = "配置1";
            ws.Cells[1, 9].Value = "配置2";
            ws.Cells[1, 10].Value = "设备编号";
            ws.Cells[1, 11].Value = "物料编码";
            ws.Cells[1, 12].Value = "物料名称";
            ws.Cells[1, 13].Value = "物料规格";
            ws.Cells[1, 14].Value = "备注";
            ws.Cells[1, 15].Value = "异常";

            int row = 2;
            int index = 1;
            foreach (var d in DetailDisplayOrder.OrderForUi(result.Details))
            {
                void WriteRow(string equipmentName, int quantity, bool onlyQuantity)
                {
                    ws.Cells[row, 1].Value = index++;
                    if (onlyQuantity)
                    {
                        ws.Cells[row, 2].Value = equipmentName;
                        ws.Cells[row, 3].Value = "";
                        ws.Cells[row, 4].Value = quantity;
                        ws.Cells[row, 5].Value = null;
                        ws.Cells[row, 6].Value = null;
                        ws.Cells[row, 7].Value = "";
                        ws.Cells[row, 8].Value = "";
                        ws.Cells[row, 9].Value = "";
                        ws.Cells[row, 10].Value = d.DeviceNumber ?? "";
                        ws.Cells[row, 11].Value = d.MaterialCode ?? "";
                        ws.Cells[row, 12].Value = d.MaterialName ?? "";
                        ws.Cells[row, 13].Value = d.MaterialSpecification ?? "";
                        ws.Cells[row, 14].Value = "";
                        ws.Cells[row, 15].Value = "";
                    }
                    else
                    {
                        var excelDrive = (d.DriveCountText ?? "").Replace("左驱", "单驱").Replace("右驱", "单驱");
                        ws.Cells[row, 2].Value = equipmentName;
                        ws.Cells[row, 3].Value = EquipmentModel.GetModelForDisplay(d);
                        ws.Cells[row, 4].Value = quantity;
                        // 设备宽、设备长：只显示整数，不保留小数
                        ws.Cells[row, 5].Value = d.EquipmentWidth.HasValue ? (object)(int)Math.Round(d.EquipmentWidth.Value) : null;
                        ws.Cells[row, 6].Value = d.EquipmentLength.HasValue ? (object)(int)Math.Round(d.EquipmentLength.Value) : null;
                        // 驱动数列：仅显示规范化后的文本，无关键字时为空
                        ws.Cells[row, 7].Value = d.DriveCountText ?? "";
                        ws.Cells[row, 8].Value = d.CustomConfig1 ?? "";
                        ws.Cells[row, 9].Value = d.CustomConfig2 ?? "";
                        ws.Cells[row, 10].Value = d.DeviceNumber ?? "";
                        ws.Cells[row, 11].Value = d.MaterialCode ?? "";
                        ws.Cells[row, 12].Value = d.MaterialName ?? "";
                        ws.Cells[row, 13].Value = d.MaterialSpecification ?? "";
                        ws.Cells[row, 14].Value = d.Remark;
                        ws.Cells[row, 15].Value = d.IsAnomaly ? d.AnomalyMessage ?? "是" : "";
                    }
                    row++;
                }

                var excelDriveMain = (d.DriveCountText ?? "").Replace("左驱", "单驱").Replace("右驱", "单驱");
                var displayName = StripWidthSuffixForExport(EquipmentModel.FormatEquipmentDisplayName(d.EquipmentType, excelDriveMain, d.DriveCount));

                // 导出规则：
                // - 直接使用 UI 已生成的明细数量（不再二次 *2，不再重复插入附加 5 行）
                // - 设备名称含「原纸小车轨道」且含「含纠正器」时，导出名称固定为「原纸小车轨道」（忽略后缀）
                var exportName = (displayName ?? "");
                // 含「原纸小车轨道」且含「含纠正器」时（后可有任意后缀如……），导出名称固定为「原纸小车轨道」
                if (exportName.IndexOf("原纸小车轨道", StringComparison.Ordinal) >= 0
                    && exportName.IndexOf("含纠正器", StringComparison.Ordinal) >= 0)
                    exportName = "原纸小车轨道";

                WriteRow(exportName, d.Quantity, onlyQuantity: false);
            }

            int lastRow = row - 1;
            if (lastRow < 1) lastRow = 1;

            // 表头样式：加粗、背景色、居中（无边框）
            using (var headerRange = ws.Cells[1, 1, 1, colCount])
            {
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.PatternType = ExcelFillStyle.Solid;
                headerRange.Style.Fill.BackgroundColor.SetColor(Color.FromArgb(217, 225, 242));
                headerRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            }

            // 数据区居中
            if (lastRow >= 2)
            {
                using (var dataRange = ws.Cells[2, 1, lastRow, colCount])
                    dataRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                // 设备名称列（第 2 列）数据左对齐，表头保持居中
                ws.Cells[2, 2, lastRow, 2].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
                // 数字格式：数量、设备宽、设备长整型
                for (int c = 4; c <= 6; c++) // 数量、设备宽、设备长
                    ws.Cells[2, c, lastRow, c].Style.Numberformat.Format = "0";
            }

            ws.View.FreezePanes(2, 1);
            AutoFitColumnsWithMin(ws, 1, colCount, lastRow >= 2 ? lastRow : 1);
        }

        /// <summary>列宽自动自适应：先按内容适应，再保证最小列宽</summary>
        private static void AutoFitColumnsWithMin(ExcelWorksheet ws, int startCol, int colCount, int lastRow)
        {
            var range = ws.Cells[1, startCol, lastRow, startCol + colCount - 1];
            range.AutoFitColumns();
            const double minWidth = 10;
            for (int c = startCol; c < startCol + colCount; c++)
            {
                if (ws.Column(c).Width < minWidth)
                    ws.Column(c).Width = minWidth;
            }
        }

        /// <summary>导出时设备名称列自动去除“双幅”“四幅”及“(s型)”类字眼</summary>
        private static string StripWidthSuffixForExport(string equipmentName)
        {
            if (string.IsNullOrEmpty(equipmentName)) return equipmentName;
            var s = equipmentName.Replace("双幅", "").Replace("四幅", "");
            // 删除“(s型)”类字眼（半角/全角括号、s/S 型）
            s = Regex.Replace(s, @"[(\（][\s]*[sS][\s]*型[\s]*[)\）]", "");
            return s.Trim();
        }

        private static readonly string[] YuanZhiAccessoryNames =
        {
            "进纸小车", "液压纠正器", "退纸小车", "转向轨迹器", "气囊退纸器"
        };

        private const string TrackControlLineName = "控制线含立柱横梁及附件";

        private static readonly string[] TrackAccessoryAfterControl =
        {
            "激光定位", "安全扫描仪", "切长检测"
        };

        private const string ShangZhiAccessoryName = "气动纠正器";

        // 汇总表“设备名称列”排序顺序：按业务约定的设备顺序输出（先按编号头分组，再按此顺序表排序）。
       private static readonly string[] SummaryDeviceOrder =
{
    "模组式网带输送机(单驱)",
    "模组式网带转向器(单驱)",
    "模组式网带移载机",
    "网带转盘",
    "移载转盘",
    "模组式网带双节转向器(双驱)",
    "模组式网带自动车(单驱)",
    "模组式网带自动车(双驱)",
    "模组式网带双节自动车(双驱)",
    "模组式网带升降车(单驱)",
    "模组式网带升降车(双驱)",
    "模组式网带双节升降车(双驱)",
    "电车轨道含附件",
    "控制线含立柱横梁及附件",
    "激光定位",
    "安全扫描仪",
    "切长检测",
    "模组式网带提升机(单驱)",
    "模组式网带双节提升机(双驱)",
    "模组式网带纵向车",
    "纵向车轨道",
    "镂空式网带输送机(单驱)",
    "推杆式下托盘网带输送机",
    "印前对中机(单驱)",
    "单侧移动抽湿机",
    "双侧移动抽湿机",
    "固定式抽湿机",
    "无动力滚筒输送机",
    "无动力滚筒手推车",
    "手推车轨道含附件",
    "轻型动力滚筒输送机",
    "重型动力滚筒输送机",
    "上纸平台",
    "气动纠正器",
    "原纸板链输送机",
    "顶升旋转板链输送机",
    "原纸转盘",
    "原纸板链移动车",
    "原纸板链移动车轨道",
    "顶升板链输送机",
    "左右踢纸板链输送机",
    "原纸板链提升机",
    "原纸小车轨道",
    "原纸小车轨道(无纠正器)",
    "单原纸小车轨道",
    "进纸小车",
    "液压纠正器",
    "退纸小车",
    "转向轨迹器",
    "气囊退纸器",
    "剥纸机",
    "尾部踢纸板链输送机",
    "拳头踢纸器",
    "地面保护板",
    "过渡滚筒",
    "立式板链输送机",
    "RFID检测",
    "RFID检测喷码一体机",
    "弧面喷码机",
    "4点称",
    "液压站",
};
        private static readonly Dictionary<string, int> SummaryDeviceOrderIndex =
            SummaryDeviceOrder
                .Select((name, idx) => new { name, idx })
                .ToDictionary(x => x.name, x => x.idx, StringComparer.Ordinal);

        private static bool IsYuanZhiAccessoryName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var s in YuanZhiAccessoryNames)
                if (string.Equals(s, name, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool IsTrackAccessoryName(string name)
        {
            if (string.Equals(name, TrackControlLineName, StringComparison.Ordinal)) return true;
            foreach (var s in TrackAccessoryAfterControl)
                if (string.Equals(s, name, StringComparison.Ordinal)) return true;
            return false;
        }

        private static int GetSummaryOrderIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return int.MaxValue;
            var key = NormalizeNameForSummaryOrderLookup(name);
            return SummaryDeviceOrderIndex.TryGetValue(key, out var idx) ? idx : int.MaxValue;
        }

        /// <summary>
        /// 去掉 <see cref="EquipmentModel.FormatEquipmentDisplayName"/> 追加的“(驱动数)”等末尾括号段，使名称与 <see cref="SummaryDeviceOrder"/> 键一致。
        /// </summary>
        private static string NormalizeNameForSummaryOrderLookup(string name)
        {
            return (name ?? "").Trim();
        }

        /// <summary>
        /// 汇总表输出顺序：先按编号前缀（A/B/C），组内设备名称严格按业务顺序表输出；
        /// 仅当设备名称相同再按主设备编号数字（如 A01、A02）排序，未命中顺序表的名称排在最后。
        /// </summary>
        private static List<(string Prefix, string MainDeviceNumber, string Name, string Model, int Count)> BuildOrderedSummaryRows(
            Dictionary<(string Prefix, string MainDeviceNumber, string Name, string Model), int> sums)
        {
            var comparer = StringComparer.Ordinal;
            return sums.Keys
                .OrderBy(k => GetDeviceNumberSortGroup(k.MainDeviceNumber))
                .ThenBy(k => k.Prefix, comparer)
                .ThenBy(k => GetSummaryOrderIndex(k.Name))
                .ThenBy(k => k.Name, comparer)
                .ThenBy(k => GetDeviceNumberSortNumber(k.MainDeviceNumber))
                .ThenBy(k => GetDeviceNumberSortPrefix(k.MainDeviceNumber), comparer)
                .ThenBy(k => k.Model, comparer)
                .Select(k => (k.Prefix, k.MainDeviceNumber, k.Name, k.Model, sums[k]))
                .ToList();
        }

        /// <summary>汇总表分组键（按编号前缀+主设备编号+设备名称+型号分组）</summary>
        private static (string Prefix, string MainDeviceNumber, string Name, string Model) GetSummarySheetRowKey(EquipmentModel d)
        {
            var excelDrive = (d.DriveCountText ?? "").Replace("左驱", "单驱").Replace("右驱", "单驱");
            var name = StripWidthSuffixForExport(EquipmentModel.FormatEquipmentDisplayName(d.EquipmentType, excelDrive, d.DriveCount));
            if ((name ?? "").IndexOf("原纸小车轨道", StringComparison.Ordinal) >= 0
                && (name ?? "").IndexOf("含纠正器", StringComparison.Ordinal) >= 0)
                name = "原纸小车轨道";
            var model = EquipmentModel.GetModelForDisplay(d);
            var rawDeviceNumber = (d.DeviceNumber ?? "").Trim();
            var prefix = GetDeviceNumberPrefixOnly(rawDeviceNumber);
            // A 方案：附带生成行按“父主设备名称”合并（同一前缀区域内，例如 A 区合并 A*）。
            // 主设备编号列用于展示父主设备名称（而非 A01/A02...），便于跨编号汇总。
            var mainDeviceNumber = !string.IsNullOrWhiteSpace(d?.ParentMainName)
                ? d.ParentMainName.Trim()
                : GetMainDeviceNumber(rawDeviceNumber);
            return (prefix, mainDeviceNumber, name ?? "", model ?? "");
        }

        private static string GetMainDeviceNumber(string deviceNumber)
        {
            if (string.IsNullOrWhiteSpace(deviceNumber)) return "";
            var s = deviceNumber.Trim();
            var hyphenPos = s.IndexOf('-');
            return hyphenPos > 0 ? s.Substring(0, hyphenPos) : s;
        }

        private static string GetDeviceNumberPrefixOnly(string deviceNumber)
        {
            if (string.IsNullOrWhiteSpace(deviceNumber)) return "";
            var s = deviceNumber.Trim();
            var i = 0;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            return i > 0 ? s.Substring(0, i) : "";
        }

        private static int GetDeviceNumberSortGroup(string deviceNumber)
        {
            return TryParseDeviceNumberSortKey(deviceNumber, out _, out _) ? 0 : 1;
        }

        private static string GetDeviceNumberSortPrefix(string deviceNumber)
        {
            return TryParseDeviceNumberSortKey(deviceNumber, out var prefix, out _) ? prefix : (deviceNumber ?? "");
        }

        private static int GetDeviceNumberSortNumber(string deviceNumber)
        {
            return TryParseDeviceNumberSortKey(deviceNumber, out _, out var number) ? number : int.MaxValue;
        }

        private static bool TryParseDeviceNumberSortKey(string deviceNumber, out string prefix, out int number, out int subNumber)
        {
            prefix = "";
            number = 0;
            subNumber = 0;
            if (string.IsNullOrWhiteSpace(deviceNumber)) return false;
            var s = deviceNumber.Trim();
            var i = 0;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            if (i <= 0 || i >= s.Length) return false;
            var prefixPart = s.Substring(0, i);
            var suffixPart = s.Substring(i);
            var hyphenPos = suffixPart.IndexOf('-');
            var numberPart = hyphenPos >= 0 ? suffixPart.Substring(0, hyphenPos) : suffixPart;
            if (!numberPart.All(char.IsDigit)) return false;
            if (!int.TryParse(numberPart, out var parsed)) return false;
            var parsedSub = 0;
            if (hyphenPos >= 0)
            {
                var subPart = suffixPart.Substring(hyphenPos + 1);
                if (string.IsNullOrWhiteSpace(subPart) || !subPart.All(char.IsDigit)) return false;
                if (!int.TryParse(subPart, out parsedSub)) return false;
            }
            prefix = prefixPart;
            number = parsed;
            subNumber = parsedSub;
            return true;
        }

        private static bool TryParseDeviceNumberSortKey(string deviceNumber, out string prefix, out int number)
        {
            return TryParseDeviceNumberSortKey(deviceNumber, out prefix, out number, out _);
        }

        private static void WriteSummarySheet(ExcelWorksheet ws, StatisticsResult result)
        {
            const int colCount = 5; // 编号前缀、主设备编号、设备名称、型号、数量
            const int headerRow = 1;

            ws.Cells[headerRow, 1].Value = "编号前缀";
            ws.Cells[headerRow, 2].Value = "主设备编号";
            ws.Cells[headerRow, 3].Value = "设备名称";
            ws.Cells[headerRow, 4].Value = "型号";
            ws.Cells[headerRow, 5].Value = "数量";

            if (result.Details == null || !result.Details.Any())
            {
                ws.View.FreezePanes(2, 1);
                using (var headerRange = ws.Cells[headerRow, 1, headerRow, colCount])
                {
                    headerRange.Style.Font.Bold = true;
                    headerRange.Style.Fill.PatternType = ExcelFillStyle.Solid;
                    headerRange.Style.Fill.BackgroundColor.SetColor(Color.FromArgb(217, 225, 242));
                    headerRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                }
                AutoFitColumnsWithMin(ws, 1, colCount, 1);
                return;
            }

            // 按（编号前缀、主设备编号、设备名称、型号）累加 Quantity；附带项归并到主设备编号。
            var sums = new Dictionary<(string Prefix, string MainDeviceNumber, string Name, string Model), int>();
            // 对“附带生成内容”汇总行：收集涉及到的主设备编号（A02、A09...），用于输出显示
            var involvedMainNumbers = new Dictionary<(string Prefix, string MainDeviceNumber, string Name, string Model), HashSet<string>>();

            foreach (var d in DetailDisplayOrder.OrderForUi(result.Details))
            {
                var k = GetSummarySheetRowKey(d);
                var qty = d.Quantity;
                if (!sums.ContainsKey(k))
                    sums[k] = 0;
                sums[k] += qty;

                if (!involvedMainNumbers.TryGetValue(k, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    involvedMainNumbers[k] = set;
                }
                var raw = (d.DeviceNumber ?? "").Trim();
                var main = GetMainDeviceNumber(raw);
                if (!string.IsNullOrWhiteSpace(main))
                    set.Add(main);
            }

            var orderedSummaryRows = BuildOrderedSummaryRows(sums);

            int dataStartRow = headerRow + 1;
            int excelRow = dataStartRow;
            for (int i = 0; i < orderedSummaryRows.Count; )
            {
                var groupPrefix = orderedSummaryRows[i].Prefix ?? "";
                var groupStartRow = excelRow;
                var firstInGroup = true;
                while (i < orderedSummaryRows.Count && string.Equals((orderedSummaryRows[i].Prefix ?? ""), groupPrefix, StringComparison.Ordinal))
                {
                    var r = orderedSummaryRows[i];
                    ws.Cells[excelRow, 1].Value = firstInGroup ? groupPrefix : "";
                    // 若该行“主设备编号”不是可解析的编号（通常为附带行的 ParentMainName），则显示涉及到的主设备编号列表（如 A02,A09）
                    if (involvedMainNumbers.TryGetValue((r.Prefix ?? "", r.MainDeviceNumber ?? "", r.Name ?? "", r.Model ?? ""), out var mains)
                        && mains != null && mains.Count > 0
                        && !TryParseDeviceNumberSortKey(r.MainDeviceNumber ?? "", out _, out _))
                    {
                        var list = mains.ToList();
                        list.Sort((a, b) =>
                        {
                            var ca = TryParseDeviceNumberSortKey(a, out var pa, out var na);
                            var cb = TryParseDeviceNumberSortKey(b, out var pb, out var nb);
                            if (ca != cb) return ca ? -1 : 1;
                            if (ca)
                            {
                                var c = string.CompareOrdinal(pa, pb);
                                if (c != 0) return c;
                                return na.CompareTo(nb);
                            }
                            return string.CompareOrdinal(a, b);
                        });
                        ws.Cells[excelRow, 2].Value = string.Join(",", list);
                    }
                    else
                    {
                        ws.Cells[excelRow, 2].Value = r.MainDeviceNumber;
                    }
                    ws.Cells[excelRow, 3].Value = r.Name;
                    ws.Cells[excelRow, 4].Value = r.Model;
                    ws.Cells[excelRow, 5].Value = r.Count;
                    excelRow++;
                    i++;
                    firstInGroup = false;
                }

                var groupEndRow = excelRow - 1;
                if (groupEndRow > groupStartRow)
                    ws.Cells[groupStartRow, 1, groupEndRow, 1].Merge = true;

                // 同编号前缀分组后增加一个空白分隔行（最后一组不加）
                if (i < orderedSummaryRows.Count)
                    excelRow++;
            }
            int dataEndRow = excelRow - 1;

            // 表头样式
            using (var headerRange = ws.Cells[headerRow, 1, headerRow, colCount])
            {
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.PatternType = ExcelFillStyle.Solid;
                headerRange.Style.Fill.BackgroundColor.SetColor(Color.FromArgb(217, 225, 242));
                headerRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            }
            if (dataEndRow >= dataStartRow)
            {
                using (var dataRange = ws.Cells[dataStartRow, 1, dataEndRow, colCount])
                    dataRange.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                ws.Cells[dataStartRow, 5, dataEndRow, 5].Style.Numberformat.Format = "0";
            }

            // 设备名称列不合并，每行一格；型号列、数量列不合并

            // 设备名称列（第3列）：表头保持居中；仅数据左对齐，垂直居中
            ws.Cells[dataStartRow, 3, dataEndRow, 3].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            ws.Cells[headerRow, 1, dataEndRow, colCount].Style.VerticalAlignment = ExcelVerticalAlignment.Center;

            ws.View.FreezePanes(2, 1);
            // 列宽自动自适应，并设最小列宽
            AutoFitColumnsWithMin(ws, 1, colCount, dataEndRow);
            if (ws.Column(3).Width < 30)
                ws.Column(3).Width = 30;
        }

    }
}
