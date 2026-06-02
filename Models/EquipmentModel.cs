using System;
using System.Collections.Generic;

namespace CadPlugins.Models
{
    /// <summary>
    /// 单条物流设备记录（明细行）
    /// </summary>
    public class EquipmentModel
    {
        /// <summary>设备类型（如皮带机、提升机、风管、电控箱、风机）</summary>
        public string EquipmentType { get; set; }

        /// <summary>型号或规格（如 P1630、长声 227）</summary>
        public string Model { get; set; }

        /// <summary>位置区域（如洗鼓池、某楼层）</summary>
        public string Location { get; set; }

        /// <summary>数量（同类型同位置可汇总为 1 条时的数量）</summary>
        public int Quantity { get; set; }

        /// <summary>长度（米），仅对皮带机、风管等线性设备有效</summary>
        public double? Length { get; set; }

        /// <summary>面积（平方米），仅对风管等面状设备有效</summary>
        public double? Area { get; set; }

        /// <summary>单台参数或备注</summary>
        public string Remark { get; set; }

        /// <summary>对应 CAD 实体 ObjectId，用于高亮定位（浩辰 API 中 ObjectId 与 AutoCAD 兼容）</summary>
        public object EntityId { get; set; }

        /// <summary>块名或图元标识，用于异常检测（重复命名等）</summary>
        public string BlockOrEntityName { get; set; }

        /// <summary>是否被标记为异常（缺失属性、参数异常等）</summary>
        public bool IsAnomaly { get; set; }

        /// <summary>异常描述</summary>
        public string AnomalyMessage { get; set; }

        /// <summary>设备宽（NK 块，来自块属性或动态属性）</summary>
        public double? EquipmentWidth { get; set; }

        /// <summary>设备长（NK 块）</summary>
        public double? EquipmentLength { get; set; }

        /// <summary>驱动数（NK 块，数值）</summary>
        public int? DriveCount { get; set; }

        /// <summary>驱动数显示文本（如「双驱」「单驱」），优先于 DriveCount 显示</summary>
        public string DriveCountText { get; set; }

        /// <summary>位置 X 坐标（块插入点）</summary>
        public double? PositionX { get; set; }

        /// <summary>位置 Y 坐标（块插入点）</summary>
        public double? PositionY { get; set; }

        /// <summary>设备编号（可编辑，写回编号块 PNO/设备块 PNO；旧图编号块可能为 01，旧物料牌为 PNO）</summary>
        public string DeviceNumber { get; set; }

        /// <summary>旧版自动编号插入的编号块（可选）；兼容旧图 XData。</summary>
        public object LabelBlockId { get; set; }

        /// <summary>自动编号时关联的「编号块」或旧版「物料编码块」参照 ObjectId；不参与统计与数据提取。</summary>
        public object ParamBlockId { get; set; }

        /// <summary>
        /// 附带生成行的“父主设备名称”（用于汇总表按主设备名称合并，以及 UI 保持附带行跟随主行）。
        /// 仅对扩展生成的附带行赋值；普通行为空。
        /// </summary>
        public string ParentMainName { get; set; }

        /// <summary>
        /// 附带生成行的“父主设备型号”（可选用于更细粒度汇总；当前默认不参与合并键）。
        /// </summary>
        public string ParentMainModel { get; set; }

        /// <summary>
        /// 明细表「配置1」：来自块属性(Attribute Tag)或动态「自定义」（见 CustomBlockPropertyColumns）；可编辑写回图纸
        /// </summary>
        public string CustomConfig1 { get; set; }

        /// <summary>
        /// 明细表「配置2」：同上第二条配置列
        /// </summary>
        public string CustomConfig2 { get; set; }

        /// <summary>已绑定物料编码。</summary>
        public string MaterialCode { get; set; }

        /// <summary>已绑定物料名称。</summary>
        public string MaterialName { get; set; }

        /// <summary>已绑定物料规格。</summary>
        public string MaterialSpecification { get; set; }

        /// <summary>
        /// 设备名称展示格式：可选去除 "NK-" 前缀，并追加 (驱动数)。stripNkPrefix 为 true 时去掉 NK-（如导出 Excel），为 false 时保留（如 UI 显示）。
        /// </summary>
        public static string FormatEquipmentDisplayName(string equipmentType, string driveCountText, int? driveCount, bool stripNkPrefix = true)
        {
            var baseName = (equipmentType ?? "").Trim();
            if (stripNkPrefix && baseName.StartsWith("NK-", StringComparison.OrdinalIgnoreCase))
                baseName = baseName.Substring(3).Trim();
            var driveDisplay = !string.IsNullOrWhiteSpace(driveCountText)
                ? driveCountText.Trim()
                : (driveCount.HasValue ? driveCount.Value.ToString() : "");
            return string.IsNullOrEmpty(driveDisplay) ? baseName : baseName + "(" + driveDisplay + ")";
        }

        /// <summary>
        /// 型号显示规则：
        /// - 表头不变，始终输出字符串；
        /// - 默认：型号 = 设备宽*设备长（如 1730*3000）；
        /// - 若设备名称（EquipmentType）中包含“双节”，则型号 = 设备宽*设备长*2（如 1730*3000*2）；
        /// - 当宽或长缺失时，回退到原始 Model。
        /// </summary>
        public static string GetModelForDisplay(EquipmentModel d)
        {
            if (d == null) return "";
            // 激光定位、安全扫描仪、切长检测：型号列为空，不显示内容
            var type = d.EquipmentType ?? "";
            var needDoubleWidth = type.IndexOf("网带转盘", StringComparison.Ordinal) >= 0
                || type.IndexOf("移载转盘", StringComparison.Ordinal) >= 0;
            if (type.IndexOf("激光定位", StringComparison.Ordinal) >= 0 ||
                type.IndexOf("安全扫描仪", StringComparison.Ordinal) >= 0 ||
                type.IndexOf("切长检测", StringComparison.Ordinal) >= 0)
                return "";

            // 型号列显示规则：
            // - 仅有长：L=设备长
            // - 仅有宽：φ设备宽
            // - 长宽都有：保持原本规则（宽*长，双节则 *2）
            // - 都没有：回退到原始 Model
            var hasW = d.EquipmentWidth.HasValue;
            var hasL = d.EquipmentLength.HasValue;
            if (hasL && !hasW)
                return "L=" + d.EquipmentLength.Value.ToString("0");
            if (hasW && !hasL)
            {
                var widthOnly = needDoubleWidth ? d.EquipmentWidth.Value * 2.0 : d.EquipmentWidth.Value;
                return "φ" + widthOnly.ToString("0");
            }
            if (!hasW && !hasL)
                return d.Model ?? "";

            var name = d.EquipmentType ?? "";
            var widthValue = d.EquipmentWidth.Value;
            if (needDoubleWidth)
                widthValue *= 2.0;
            var w = widthValue.ToString("0");
            var l = d.EquipmentLength.Value.ToString("0");
            var baseModel = w + "*" + l;

            // 设备名称（块名）中包含“双节”，型号需要乘以 2
            if (name.IndexOf("双节", StringComparison.Ordinal) >= 0)
                return baseModel + "*2";

            return baseModel;
        }

        /// <summary>
        /// 汇总表型号显示规则与明细一致：
        /// - 默认：设备宽*设备长；
        /// - 若设备名称中包含“双节”，则为 设备宽*设备长*2；
        /// - 宽或长缺失时回退到 Model。
        /// </summary>
        public static string GetModelForDisplay(SummaryByType s)
        {
            if (s == null) return "";

            var hasW = s.EquipmentWidth.HasValue;
            var hasL = s.EquipmentLength.HasValue;
            var name = s.EquipmentType ?? "";
            var needDoubleWidth = name.IndexOf("网带转盘", StringComparison.Ordinal) >= 0
                || name.IndexOf("移载转盘", StringComparison.Ordinal) >= 0;
            if (hasL && !hasW)
                return "L=" + s.EquipmentLength.Value.ToString("0");
            if (hasW && !hasL)
            {
                var widthOnly = needDoubleWidth ? s.EquipmentWidth.Value * 2.0 : s.EquipmentWidth.Value;
                return "φ" + widthOnly.ToString("0");
            }
            if (!hasW && !hasL)
                return s.Model ?? "";

            var widthValue = s.EquipmentWidth.Value;
            if (needDoubleWidth)
                widthValue *= 2.0;
            var w = widthValue.ToString("0");
            var l = s.EquipmentLength.Value.ToString("0");
            var baseModel = w + "*" + l;

            if (name.IndexOf("双节", StringComparison.Ordinal) >= 0)
                return baseModel + "*2";

            return baseModel;
        }

        private static bool HasDriveTypeForModel(string driveCountText, int? driveCount)
        {
            var s = !string.IsNullOrWhiteSpace(driveCountText) ? driveCountText.Trim() : (driveCount?.ToString() ?? "");
            return s.IndexOf("单驱", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf("双驱", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf("左驱", StringComparison.Ordinal) >= 0 ||
                   s.IndexOf("右驱", StringComparison.Ordinal) >= 0;
        }
    }

    /// <summary>
    /// 按设备类型汇总（分组键：设备名称+型号+长+宽+驱动数，五元组一致才合并）
    /// </summary>
    public class SummaryByType
    {
        public string EquipmentType { get; set; }
        public string Model { get; set; }
        public double? EquipmentWidth { get; set; }
        public double? EquipmentLength { get; set; }
        public string DriveCountText { get; set; }
        public int Count { get; set; }
        public double TotalLength { get; set; }
        public double TotalArea { get; set; }
    }

    /// <summary>
    /// 按位置区域汇总
    /// </summary>
    public class SummaryByLocation
    {
        public string Location { get; set; }
        public int Count { get; set; }
        public double TotalLength { get; set; }
        public double TotalArea { get; set; }
    }

    /// <summary>
    /// 统计结果 DTO：明细 + 按类型/区域汇总 + 异常列表
    /// </summary>
    public class StatisticsResult
    {
        /// <summary>设备明细列表</summary>
        public List<EquipmentModel> Details { get; set; } = new List<EquipmentModel>();

        /// <summary>按类型汇总</summary>
        public List<SummaryByType> SummaryByType { get; set; } = new List<SummaryByType>();

        /// <summary>按区域汇总</summary>
        public List<SummaryByLocation> SummaryByLocation { get; set; } = new List<SummaryByLocation>();

        /// <summary>异常项（缺失属性、重复块名、参数异常等）</summary>
        public List<EquipmentModel> Anomalies { get; set; } = new List<EquipmentModel>();

        /// <summary>图纸名称（用于 Excel 文件名等）</summary>
        public string DrawingName { get; set; }

        /// <summary>统计时间</summary>
        public DateTime StatTime { get; set; } = DateTime.Now;

        /// <summary>
        /// 为 true 表示本次统计仅针对框选图元（WMS0SEL）；用于自动编号时「相同规格共用一个编号」等逻辑。
        /// </summary>
        public bool IsSelectionScoped { get; set; }
    }
}
