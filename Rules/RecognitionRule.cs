using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CadPlugins.Models;

namespace CadPlugins.Rules
{
    /// <summary>
    /// 识别规则层：根据 RuleConfig 提供按图层名、块属性、长度/面积规则的匹配与解析
    /// </summary>
    public class RecognitionRule
    {
        private readonly RuleConfig _config;
        private readonly Dictionary<string, string> _layerToType;

        public RecognitionRule(RuleConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _layerToType = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (config.LayerMappings != null)
            {
                foreach (var kv in config.LayerMappings)
                    _layerToType[kv.Key] = kv.Value;
            }
        }

        /// <summary>
        /// 根据图层名解析设备类型（支持关键字匹配：图层名包含键即视为该类型）
        /// </summary>
        public string GetEquipmentTypeByLayer(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return null;
            // 精确匹配
            if (_layerToType.TryGetValue(layerName, out var type)) return type;
            // 包含匹配
            foreach (var kv in _layerToType)
                if (layerName.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                    return kv.Value;
            return null;
        }

        /// <summary>
        /// 从块属性中解析型号、位置（根据 BlockAttributeRules）
        /// </summary>
        public void ParseBlockAttributes(string blockName, IReadOnlyDictionary<string, string> attributeTagToValue,
            out string model, out string location)
        {
            model = null;
            location = null;
            if (attributeTagToValue == null || attributeTagToValue.Count == 0) return;

            foreach (var rule in _config.BlockAttributeRules ?? Enumerable.Empty<BlockAttributeRuleEntry>())
            {
                if (!MatchBlockName(blockName, rule.BlockNamePattern)) continue;
                if (!string.IsNullOrEmpty(rule.AttributeTagForModel) &&
                    attributeTagToValue.TryGetValue(rule.AttributeTagForModel, out var m))
                    model = m?.Trim();
                if (!string.IsNullOrEmpty(rule.AttributeTagForLocation) &&
                    attributeTagToValue.TryGetValue(rule.AttributeTagForLocation, out var loc))
                    location = loc?.Trim();
                if (string.IsNullOrEmpty(location) && rule.ValueKeywordsForLocation != null)
                {
                    foreach (var kv in attributeTagToValue)
                    {
                        var v = kv.Value ?? "";
                        foreach (var kw in rule.ValueKeywordsForLocation)
                            if (v.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                location = v;
                                break;
                            }
                        if (!string.IsNullOrEmpty(location)) break;
                    }
                }
                break;
            }
        }

        private static bool MatchBlockName(string blockName, string pattern)
        {
            if (string.IsNullOrEmpty(pattern) || pattern == "*") return true;
            if (string.IsNullOrEmpty(blockName)) return false;
            try
            {
                var regex = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);
                return regex.IsMatch(blockName);
            }
            catch { return string.Equals(blockName, pattern, StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>
        /// 当前配置中参与长度统计的图层
        /// </summary>
        public bool IsLengthLayer(string layerName)
        {
            var layers = _config.LengthAreaRules?.LengthLayers;
            return layers != null && layers.Any(l =>
                string.Equals(l, layerName, StringComparison.OrdinalIgnoreCase) ||
                (layerName != null && layerName.IndexOf(l, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        /// <summary>配置表「配置1/2」列：块属性 Tag 与/或动态块参数定义</summary>
        public IReadOnlyList<CustomBlockPropertyColumnEntry> CustomBlockPropertyColumns =>
            (IReadOnlyList<CustomBlockPropertyColumnEntry>)(_config.CustomBlockPropertyColumns ??
                                                           new List<CustomBlockPropertyColumnEntry>());

        /// <summary>
        /// 从块属性(Attribute Tag)与动态块「自定义」合并字典填充 <see cref="EquipmentModel.CustomConfig1"/> / <see cref="EquipmentModel.CustomConfig2"/>。
        /// 每列同时尝试 <see cref="CustomBlockPropertyColumnEntry.AttributeTag"/> 与 <see cref="CustomBlockPropertyColumnEntry.DynamicPropertyName"/>（可都在 JSON 中配置）：
        /// 优先采用非空命中；仅块上有动态参数名「配置1」而无属性 PCFG1 时也能显示。
        /// </summary>
        public void FillCustomDynamicColumns(EquipmentModel eq, IReadOnlyDictionary<string, string> tagToValue)
        {
            if (eq == null) return;
            eq.CustomConfig1 = "";
            eq.CustomConfig2 = "";
            if (tagToValue == null || tagToValue.Count == 0) return;
            var cols = _config.CustomBlockPropertyColumns;
            if (cols == null || cols.Count == 0) return;
            if (cols.Count > 0 && cols[0] != null)
            {
                var v = GetCustomColumnMergedValue(cols[0], tagToValue);
                if (v != null) eq.CustomConfig1 = v.Trim();
            }
            if (cols.Count > 1 && cols[1] != null)
            {
                var v = GetCustomColumnMergedValue(cols[1], tagToValue);
                if (v != null) eq.CustomConfig2 = v.Trim();
            }
        }

        /// <summary>
        /// 从合并字典取一列配置：尝试 AttributeTag、再尝试 DynamicPropertyName；若有非空内容则优先返回。
        /// </summary>
        private static string GetCustomColumnMergedValue(CustomBlockPropertyColumnEntry col, IReadOnlyDictionary<string, string> tagToValue)
        {
            if (col == null || tagToValue == null || tagToValue.Count == 0) return null;
            string TryKey(string key)
            {
                if (string.IsNullOrWhiteSpace(key)) return null;
                return tagToValue.TryGetValue(key.Trim(), out var v) ? v : null;
            }
            var attr = (col.AttributeTag ?? "").Trim();
            var dyn = (col.DynamicPropertyName ?? "").Trim();
            var fromAttr = TryKey(attr);
            var fromDyn = TryKey(dyn);
            if (!string.IsNullOrWhiteSpace(fromAttr)) return fromAttr;
            if (!string.IsNullOrWhiteSpace(fromDyn)) return fromDyn;
            if (fromAttr != null) return fromAttr;
            if (fromDyn != null) return fromDyn;
            return null;
        }

        /// <summary>
        /// 当前配置中参与面积统计的图层
        /// </summary>
        public bool IsAreaLayer(string layerName)
        {
            var layers = _config.LengthAreaRules?.AreaLayers;
            return layers != null && layers.Any(l =>
                string.Equals(l, layerName, StringComparison.OrdinalIgnoreCase) ||
                (layerName != null && layerName.IndexOf(l, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        /// <summary>
        /// 是否启用多段线合并
        /// </summary>
        public bool MergeSegments => _config.LengthAreaRules?.MergeSegments ?? false;

        /// <summary>
        /// 合并容差
        /// </summary>
        public double MergeTolerance => _config.LengthAreaRules?.MergeTolerance ?? 0.01;

        /// <summary>
        /// 长度是否在合理范围内
        /// </summary>
        public bool IsLengthInRange(double length)
        {
            var r = _config.LengthAreaRules;
            if (r == null) return true;
            return length >= r.LengthMin && length <= r.LengthMax;
        }

        /// <summary>
        /// 面积是否在合理范围内
        /// </summary>
        public bool IsAreaInRange(double area)
        {
            var r = _config.LengthAreaRules;
            if (r == null) return true;
            return area >= r.AreaMin && area <= r.AreaMax;
        }
    }
}
