using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;

namespace CadPlugins.Rules
{
    /// <summary>
    /// 规则配置 DTO，与 EquipmentRules.json 结构对应
    /// </summary>
    public class RuleConfig
    {
        public System.Collections.Generic.Dictionary<string, string> LayerMappings { get; set; }
        public System.Collections.Generic.List<BlockAttributeRuleEntry> BlockAttributeRules { get; set; }
        /// <summary>表格「配置」列：下拉由接口按键拉取；写回可按配置写块属性、写动态参数，或二者同时。</summary>
        public System.Collections.Generic.List<CustomBlockPropertyColumnEntry> CustomBlockPropertyColumns { get; set; }
        public LengthAreaRuleConfig LengthAreaRules { get; set; }
    }

    /// <summary>与明细表「配置」列对应的写回目标：可同时配置块属性 Tag(AttributeTag) 与动态「自定义」(DynamicPropertyName)，编辑时将分别写入（两者可同时填）。</summary>
    public class CustomBlockPropertyColumnEntry
    {
        /// <summary>接口 <see cref="Services.ICustomColumnOptionProvider"/> 选项键（如 Custom1）</summary>
        public string Key { get; set; }

        /// <summary>表格列标题（如 配置1）</summary>
        public string HeaderText { get; set; }

        /// <summary>若填写：读写块参照上 <see cref="Gssoft.Gscad.DatabaseServices.AttributeReference"/> 的 Tag（块定义需含对应 ATTDEF）。</summary>
        public string AttributeTag { get; set; }

        /// <summary>动态块特性「自定义」中参数名；可与 <see cref="AttributeTag"/> 同时填写，写回时会一并更新。</summary>
        public string DynamicPropertyName { get; set; }
    }

    public class BlockAttributeRuleEntry
    {
        public string BlockNamePattern { get; set; }
        public string AttributeTagForModel { get; set; }
        public string AttributeTagForLocation { get; set; }
        public System.Collections.Generic.List<string> ValueKeywordsForLocation { get; set; }
    }

    public class LengthAreaRuleConfig
    {
        public System.Collections.Generic.List<string> LengthLayers { get; set; }
        public System.Collections.Generic.List<string> AreaLayers { get; set; }
        public bool MergeSegments { get; set; }
        public double MergeTolerance { get; set; }
        public double LengthMin { get; set; }
        public double LengthMax { get; set; }
        public double AreaMin { get; set; }
        public double AreaMax { get; set; }
    }

    /// <summary>
    /// 从 JSON 加载设备识别规则，支持从程序集目录或自定义路径读取
    /// </summary>
    public static class RuleConfigLoader
    {
        /// <summary>
        /// 从指定路径加载规则；若路径为空则尝试从程序集同目录下的 Config\EquipmentRules.json 读取
        /// </summary>
        public static RuleConfig Load(string configPath = null)
        {
            if (string.IsNullOrWhiteSpace(configPath))
            {
                // 优先使用插件程序集所在目录，再回退到 AppDomain.BaseDirectory
                var pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                var baseDir = !string.IsNullOrEmpty(pluginDir) ? pluginDir : AppDomain.CurrentDomain.BaseDirectory;
                configPath = Path.Combine(baseDir, "Config", "EquipmentRules.json");
            }

            if (!File.Exists(configPath))
                throw new FileNotFoundException("未找到规则配置文件：" + configPath);

            var json = File.ReadAllText(configPath);
            var config = JsonConvert.DeserializeObject<RuleConfig>(json);
            if (config?.LayerMappings == null)
                config = new RuleConfig { LayerMappings = new System.Collections.Generic.Dictionary<string, string>() };
            if (config.BlockAttributeRules == null)
                config.BlockAttributeRules = new System.Collections.Generic.List<BlockAttributeRuleEntry>();
            if (config.CustomBlockPropertyColumns == null)
                config.CustomBlockPropertyColumns = new System.Collections.Generic.List<CustomBlockPropertyColumnEntry>();
            if (config.LengthAreaRules == null)
                config.LengthAreaRules = new LengthAreaRuleConfig();
            return config;
        }
    }
}
