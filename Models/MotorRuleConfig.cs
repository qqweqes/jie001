using System.Collections.Generic;

namespace CadPlugins.Models
{
    /// <summary>规则配置列定义（与 MotorRuleColumns.json 对应）</summary>
    public class MotorRuleColumnDef
    {
        public string Key { get; set; }
        public string Header { get; set; }
    }

    /// <summary>单台电机的字段值（Key → 选中/输入文本）</summary>
    public class MotorRuleRow
    {
        public string MotorLabel { get; set; }
        public Dictionary<string, string> Fields { get; set; } = new Dictionary<string, string>();

        /// <summary>该台电机编号（物料编码，各自独立选取）。</summary>
        public string MaterialCode { get; set; }

        public string MaterialName { get; set; }
        public string MaterialSpecification { get; set; }
    }

    /// <summary>一套规则（配置1 或 配置2）下多台电机的数据</summary>
    public class MotorRuleSet
    {
        public List<MotorRuleRow> Motors { get; set; } = new List<MotorRuleRow>();
    }

    /// <summary>设备电机规则 JSON 根（存入 CustomConfig1 / CustomConfig2 前的包装，便于版本扩展）</summary>
    public class MotorRulePayload
    {
        public int Version { get; set; } = 2;

        /// <summary>电机槽位数；0 表示仅按驱动数。可大于驱动数（用户手动增加）。</summary>
        public int SlotCount { get; set; }

        public MotorRuleSet Data { get; set; } = new MotorRuleSet();
    }
}
