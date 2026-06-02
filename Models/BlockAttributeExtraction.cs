using System;
using System.Collections.Generic;

namespace CadPlugins.Models
{
    /// <summary>
    /// 单行块属性提取结果（仿 DATAEXTRACTION/DX：块名、图层、坐标 + 所有属性名/值）
    /// </summary>
    public class BlockAttributeExtractionRow
    {
        /// <summary>块名（含动态块显示名）</summary>
        public string BlockName { get; set; }

        /// <summary>图层</summary>
        public string Layer { get; set; }

        /// <summary>插入点 X</summary>
        public double PositionX { get; set; }

        /// <summary>插入点 Y</summary>
        public double PositionY { get; set; }

        /// <summary>属性名 → 属性值（块属性 + 动态块属性合并）</summary>
        public Dictionary<string, string> Attributes { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 块属性提取结果（仿 DATAEXTRACTION：图纸中所有块及其属性）
    /// </summary>
    public class BlockAttributeExtractionResult
    {
        /// <summary>图纸名称</summary>
        public string DrawingName { get; set; }

        /// <summary>提取时间</summary>
        public DateTime StatTime { get; set; } = DateTime.Now;

        /// <summary>提取到的块行（每行一个块参照）</summary>
        public List<BlockAttributeExtractionRow> Rows { get; set; } = new List<BlockAttributeExtractionRow>();

        /// <summary>所有出现过的属性名（用于 Excel 列顺序，去重）</summary>
        public List<string> AllAttributeTags { get; set; } = new List<string>();
    }
}
