using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using CadPlugins.Models;
using Newtonsoft.Json;

namespace CadPlugins.Services
{
    /// <summary>电机规则配置：列定义加载、JSON 序列化、摘要与电机台数解析</summary>
    public static class MotorRuleConfigService
    {
        /// <summary>允许的最大电机槽位数（手动「增加电机」上限）。</summary>
        public const int MaxMotorSlotCount = 8;

        /// <summary>兼容旧代码引用。</summary>
        public const int DefaultMotorSlotCount = MaxMotorSlotCount;

        public const string ReducerSeriesFieldKey = "reducerSeries";
        public const string GearboxFrameNoFieldKey = "gearboxFrameNo";

        private static MotorRuleColumnsFile _columns;
        private static MotorRuleSelectionFile _selection;
        private static readonly object ColumnLock = new object();
        private static readonly object SelectionLock = new object();

        public sealed class MotorRuleColumnsFile
        {
            public List<MotorRuleColumnDef> Rule1Columns { get; set; }
            public List<MotorRuleColumnDef> Rule2Columns { get; set; }
        }

        public sealed class MaterialGearboxInfo
        {
            public string ReducerSeries { get; set; } = "";
            public string GearboxFrameNo { get; set; } = "";
            public bool HasAnyValue =>
                !string.IsNullOrWhiteSpace(ReducerSeries) || !string.IsNullOrWhiteSpace(GearboxFrameNo);
        }

        public sealed class MotorRuleSelectionFile
        {
            public int DefaultRuleTab { get; set; }
            public MotorRuleExtractPatterns Extract { get; set; }
            public List<MotorRuleRouteEntry> Rule2Routes { get; set; }
        }

        public sealed class MotorRuleExtractPatterns
        {
            public List<string> ReducerSeriesPatterns { get; set; }
            public List<string> GearboxFrameNoPatterns { get; set; }
        }

        public sealed class MotorRuleRouteEntry
        {
            public string ReducerSeries { get; set; }
            public string GearboxFrameNo { get; set; }
        }

        public static IReadOnlyList<MotorRuleColumnDef> Rule1Columns => LoadColumns().Rule1Columns ?? new List<MotorRuleColumnDef>();
        public static IReadOnlyList<MotorRuleColumnDef> Rule2Columns => LoadColumns().Rule2Columns ?? new List<MotorRuleColumnDef>();

        private static MotorRuleColumnsFile LoadColumns()
        {
            lock (ColumnLock)
            {
                if (_columns != null) return _columns;
                var path = ResolveConfigPath();
                if (File.Exists(path))
                {
                    _columns = JsonConvert.DeserializeObject<MotorRuleColumnsFile>(File.ReadAllText(path))
                               ?? new MotorRuleColumnsFile();
                }
                else
                    _columns = new MotorRuleColumnsFile();
                if (_columns.Rule1Columns == null) _columns.Rule1Columns = new List<MotorRuleColumnDef>();
                if (_columns.Rule2Columns == null) _columns.Rule2Columns = new List<MotorRuleColumnDef>();
                return _columns;
            }
        }

        private static string ResolveConfigPath() =>
            Path.Combine(GetPluginDirectory(), "Config", "MotorRuleColumns.json");

        private static string ResolveSelectionConfigPath() =>
            Path.Combine(GetPluginDirectory(), "Config", "MotorRuleSelection.json");

        private static string GetPluginDirectory() =>
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";

        private static MotorRuleSelectionFile LoadSelection()
        {
            lock (SelectionLock)
            {
                if (_selection != null) return _selection;
                var path = ResolveSelectionConfigPath();
                if (File.Exists(path))
                {
                    _selection = JsonConvert.DeserializeObject<MotorRuleSelectionFile>(File.ReadAllText(path))
                                 ?? new MotorRuleSelectionFile();
                }
                else
                    _selection = new MotorRuleSelectionFile();

                if (_selection.Extract == null)
                    _selection.Extract = new MotorRuleExtractPatterns();
                if (_selection.Extract.ReducerSeriesPatterns == null)
                    _selection.Extract.ReducerSeriesPatterns = new List<string>();
                if (_selection.Extract.GearboxFrameNoPatterns == null)
                    _selection.Extract.GearboxFrameNoPatterns = new List<string>();
                if (_selection.Rule2Routes == null)
                    _selection.Rule2Routes = new List<MotorRuleRouteEntry>();

                return _selection;
            }
        }

        /// <summary>从物料名称/规格/编码中解析减速机系列与减速箱机座号。</summary>
        public static MaterialGearboxInfo ExtractGearboxFromMaterial(MaterialListItemDto material)
        {
            var info = new MaterialGearboxInfo();
            if (material == null) return info;

            var selection = LoadSelection();
            var sources = new[]
            {
                material.Specification ?? "",
                material.MaterialName ?? "",
                material.MaterialCode ?? ""
            };

            info.ReducerSeries = FirstMatchFromPatterns(sources, selection.Extract.ReducerSeriesPatterns);
            info.GearboxFrameNo = FirstMatchFromPatterns(sources, selection.Extract.GearboxFrameNoPatterns);
            return info;
        }

        private static string FirstMatchFromPatterns(IEnumerable<string> sources, IList<string> patterns)
        {
            if (patterns == null || patterns.Count == 0) return "";
            foreach (var src in sources)
            {
                if (string.IsNullOrWhiteSpace(src)) continue;
                foreach (var pattern in patterns)
                {
                    if (string.IsNullOrWhiteSpace(pattern)) continue;
                    try
                    {
                        var m = Regex.Match(src, pattern, RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        var g = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                        g = (g ?? "").Trim();
                        if (!string.IsNullOrEmpty(g)) return g;
                    }
                    catch
                    {
                        // 忽略无效正则
                    }
                }
            }
            return "";
        }

        /// <summary>根据减速机系列、机座号决定规则 Tab：0=配置1，1=配置2。</summary>
        public static int ResolveRuleTabIndex(string reducerSeries, string gearboxFrameNo)
        {
            var selection = LoadSelection();
            var series = (reducerSeries ?? "").Trim();
            var frame = (gearboxFrameNo ?? "").Trim();

            foreach (var route in selection.Rule2Routes)
            {
                if (route == null) continue;
                if (RouteMatches(route.ReducerSeries, series) && RouteMatches(route.GearboxFrameNo, frame))
                    return 1;
            }

            var def = selection.DefaultRuleTab;
            return def == 1 ? 1 : 0;
        }

        private static bool RouteMatches(string pattern, string value)
        {
            var p = (pattern ?? "").Trim();
            if (p.Length == 0 || p == "*") return true;
            return string.Equals(p, (value ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>打开弹窗时：有物料则解析并决定初始 Tab；否则沿用调用方传入值。</summary>
        public static int ResolveInitialTabForEquipment(
            EquipmentModel equipment,
            IMaterialApiService materialApi,
            int fallbackTabIndex = 0,
            int motorIndex = 0)
        {
            var info = TryGetGearboxInfoForEquipment(equipment, materialApi, motorIndex);
            if (!info.HasAnyValue) return fallbackTabIndex < 0 ? 0 : (fallbackTabIndex > 0 ? 1 : 0);
            return ResolveRuleTabIndex(info.ReducerSeries, info.GearboxFrameNo);
        }

        public static MaterialGearboxInfo TryGetGearboxInfoForEquipment(
            EquipmentModel equipment,
            IMaterialApiService materialApi,
            int motorIndex = 0)
        {
            if (equipment == null) return new MaterialGearboxInfo();

            var row = GetMotorRow(equipment.CustomConfig1, motorIndex);
            if (row != null)
            {
                var fromRow = new MaterialGearboxInfo
                {
                    ReducerSeries = row.Fields != null && row.Fields.TryGetValue(ReducerSeriesFieldKey, out var s) ? s : "",
                    GearboxFrameNo = row.Fields != null && row.Fields.TryGetValue(GearboxFrameNoFieldKey, out var f) ? f : ""
                };
                if (fromRow.HasAnyValue) return fromRow;
            }

            var code = (row?.MaterialCode ?? equipment.MaterialCode ?? "").Trim();
            if (!string.IsNullOrEmpty(code))
            {
                var dto = TryFetchMaterialDto(code, materialApi);
                if (dto != null)
                    return ExtractGearboxFromMaterial(dto);

                return ExtractGearboxFromMaterial(new MaterialListItemDto
                {
                    MaterialCode = code,
                    MaterialName = row?.MaterialName ?? equipment.MaterialName ?? "",
                    Specification = row?.MaterialSpecification ?? equipment.MaterialSpecification ?? ""
                });
            }

            return TryGetGearboxFromRuleSets(equipment);
        }

        private static MaterialGearboxInfo TryGetGearboxFromRuleSets(EquipmentModel equipment)
        {
            var info = new MaterialGearboxInfo();
            foreach (var isRule1 in new[] { true, false })
            {
                var set = ParseRuleSet(isRule1 ? equipment.CustomConfig1 : equipment.CustomConfig2, isRule1);
                foreach (var motor in set.Motors ?? new List<MotorRuleRow>())
                {
                    if (motor?.Fields == null) continue;
                    if (string.IsNullOrWhiteSpace(info.ReducerSeries) &&
                        motor.Fields.TryGetValue(ReducerSeriesFieldKey, out var s) &&
                        !string.IsNullOrWhiteSpace(s))
                        info.ReducerSeries = s.Trim();
                    if (string.IsNullOrWhiteSpace(info.GearboxFrameNo) &&
                        motor.Fields.TryGetValue(GearboxFrameNoFieldKey, out var f) &&
                        !string.IsNullOrWhiteSpace(f))
                        info.GearboxFrameNo = f.Trim();
                }
            }
            return info;
        }

        public static MaterialListItemDto TryFetchMaterialDto(string materialCode, IMaterialApiService materialApi)
        {
            var code = (materialCode ?? "").Trim();
            if (string.IsNullOrEmpty(code) || materialApi == null || !AuthService.IsLoggedIn)
                return null;

            try
            {
                var list = materialApi.SearchMaterials(code, 1, 30);
                if (list == null || list.Count == 0) return null;
                return list.FirstOrDefault(x =>
                           string.Equals((x.MaterialCode ?? "").Trim(), code, StringComparison.OrdinalIgnoreCase))
                       ?? list[0];
            }
            catch
            {
                return null;
            }
        }

        /// <summary>将物料解析出的系列/机座号写入两套规则的所有电机行。</summary>
        public static void ApplyGearboxToAllMotors(MotorRuleSet rule1, MotorRuleSet rule2, MaterialGearboxInfo info)
        {
            if (info == null || !info.HasAnyValue) return;
            ApplyGearboxToSet(rule1, info);
            ApplyGearboxToSet(rule2, info);
        }

        private static void ApplyGearboxToSet(MotorRuleSet set, MaterialGearboxInfo info)
        {
            if (set?.Motors == null) return;
            foreach (var motor in set.Motors)
            {
                if (motor?.Fields == null) motor.Fields = new Dictionary<string, string>();
                if (!string.IsNullOrWhiteSpace(info.ReducerSeries))
                    motor.Fields[ReducerSeriesFieldKey] = info.ReducerSeries.Trim();
                if (!string.IsNullOrWhiteSpace(info.GearboxFrameNo))
                    motor.Fields[GearboxFrameNoFieldKey] = info.GearboxFrameNo.Trim();
            }
        }

        public static int ResolveMotorCount(EquipmentModel equipment)
        {
            if (equipment == null) return 1;
            if (equipment.DriveCount.HasValue && equipment.DriveCount.Value > 0)
                return Math.Min(equipment.DriveCount.Value, 8);

            var t = (equipment.DriveCountText ?? "").Replace(" ", "");
            if (t.IndexOf("四驱", StringComparison.Ordinal) >= 0) return 4;
            if (t.IndexOf("三驱", StringComparison.Ordinal) >= 0) return 3;
            if (t.IndexOf("双驱", StringComparison.Ordinal) >= 0) return 2;
            if (t.IndexOf("单驱", StringComparison.Ordinal) >= 0 ||
                t.IndexOf("左驱", StringComparison.Ordinal) >= 0 ||
                t.IndexOf("右驱", StringComparison.Ordinal) >= 0)
                return 1;

            return 1;
        }

        public static string GetMotorLabel(int index)
        {
            var n = new[] { "一", "二", "三", "四", "五", "六", "七", "八" };
            if (index >= 0 && index < n.Length) return "电机" + n[index];
            return "电机" + (index + 1);
        }

        public static MotorRulePayload ParsePayload(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return new MotorRulePayload();

            var trimmed = stored.Trim();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal))
                return new MotorRulePayload();

            try
            {
                var payload = JsonConvert.DeserializeObject<MotorRulePayload>(trimmed);
                if (payload?.Data == null)
                    payload = new MotorRulePayload();
                if (payload.Data.Motors == null)
                    payload.Data.Motors = new List<MotorRuleRow>();
                return payload;
            }
            catch
            {
                return new MotorRulePayload();
            }
        }

        public static MotorRuleSet ParseRuleSet(string stored, bool isRule1)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return new MotorRuleSet();

            var trimmed = stored.Trim();
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    var payload = JsonConvert.DeserializeObject<MotorRulePayload>(trimmed);
                    if (payload?.Data != null)
                        return NormalizeSet(payload.Data, isRule1);
                }
                catch
                {
                    // fall through to legacy
                }
            }

            var legacy = new MotorRuleSet();
            var row = new MotorRuleRow { MotorLabel = GetMotorLabel(0) };
            var cols = isRule1 ? Rule1Columns : Rule2Columns;
            if (cols.Count > 0)
                row.Fields[cols[0].Key] = trimmed;
            legacy.Motors.Add(row);
            return legacy;
        }

        /// <summary>有效电机槽位：max(驱动数, 已存 SlotCount, 已存 Motors 条数)。</summary>
        public static int ResolveMotorSlotCount(EquipmentModel equipment)
        {
            if (equipment == null) return 1;
            var driveMin = ResolveMotorCount(equipment);
            var payload = ParsePayload(equipment.CustomConfig1);
            var motorRows = payload.Data?.Motors?.Count ?? 0;
            var slot = payload.SlotCount;
            var effective = Math.Max(driveMin, motorRows);
            if (slot > 0)
                effective = Math.Max(effective, slot);
            return Math.Max(1, Math.Min(effective, MaxMotorSlotCount));
        }

        /// <summary>将旧版设备级物料迁移到第 1 台电机（仅当电机 0 无物料时）。</summary>
        public static void MigrateEquipmentMaterialToMotor0(EquipmentModel equipment)
        {
            if (equipment == null) return;
            var code = (equipment.MaterialCode ?? "").Trim();
            if (string.IsNullOrEmpty(code)) return;

            var payload = ParsePayload(equipment.CustomConfig1);
            var slotCount = ResolveMotorSlotCount(equipment);
            payload.Data = EnsureMotorRows(payload.Data, slotCount, true);
            if (payload.Data.Motors.Count == 0) return;

            var m0 = payload.Data.Motors[0];
            if (!string.IsNullOrWhiteSpace(m0.MaterialCode)) return;

            m0.MaterialCode = code;
            m0.MaterialName = (equipment.MaterialName ?? "").Trim();
            m0.MaterialSpecification = (equipment.MaterialSpecification ?? "").Trim();
            equipment.CustomConfig1 = SerializeRuleSet(payload.Data, slotCount);
        }

        public static MotorRuleRow GetMotorRow(string customConfig1, int motorIndex)
        {
            if (motorIndex < 0) return null;
            var payload = ParsePayload(customConfig1);
            var need = Math.Max(payload.Data?.Motors?.Count ?? 0,
                Math.Max(payload.SlotCount > 0 ? payload.SlotCount : 0, motorIndex + 1));
            need = Math.Max(1, need);
            var set = EnsureMotorRows(payload.Data, need, true);
            return motorIndex < set.Motors.Count ? set.Motors[motorIndex] : null;
        }

        public static string BuildModelSummaryForMotor(string customConfig1, int motorIndex)
        {
            var row = GetMotorRow(customConfig1, motorIndex);
            if (row?.Fields == null) return "";
            var parts = new List<string>();
            foreach (var col in Rule1Columns)
            {
                if (row.Fields.TryGetValue(col.Key, out var v) && !string.IsNullOrWhiteSpace(v))
                    parts.Add(v.Trim());
            }
            if (parts.Count == 0) return "";
            var joined = string.Join(" / ", parts);
            if (joined.Length > 48) joined = joined.Substring(0, 45) + "...";
            return joined;
        }

        public static string FormatMotorNumberForMotor(string customConfig1, int motorIndex)
        {
            var row = GetMotorRow(customConfig1, motorIndex);
            return FormatMotorNumberFromRow(row);
        }

        public static string FormatMotorNumberFromRow(MotorRuleRow row)
        {
            if (row == null) return "";
            var code = (row.MaterialCode ?? "").Trim();
            if (string.IsNullOrEmpty(code)) return "";
            var name = (row.MaterialName ?? "").Trim();
            var spec = (row.MaterialSpecification ?? "").Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(spec)) return code;
            var specPart = string.IsNullOrEmpty(spec) ? "" : " | " + spec;
            return code + " | " + name + specPart;
        }

        public static bool IsMotorModelFilled(string customConfig1, int motorIndex)
        {
            var row = GetMotorRow(customConfig1, motorIndex);
            if (row?.Fields == null) return false;
            return row.Fields.Values.Any(v => !string.IsNullOrWhiteSpace(v));
        }

        public static bool IsMotorMaterialFilled(string customConfig1, int motorIndex)
        {
            var row = GetMotorRow(customConfig1, motorIndex);
            return row != null && !string.IsNullOrWhiteSpace(row.MaterialCode);
        }

        public static int CountConfiguredMotors(EquipmentModel equipment)
        {
            if (equipment == null) return 0;
            var n = ResolveMotorSlotCount(equipment);
            var count = 0;
            for (var i = 0; i < n; i++)
            {
                if (IsMotorModelFilled(equipment.CustomConfig1, i) ||
                    IsMotorMaterialFilled(equipment.CustomConfig1, i))
                    count++;
            }
            return count;
        }

        public static int CountTotalMotorSlots(IEnumerable<EquipmentModel> equipments)
        {
            if (equipments == null) return 0;
            return equipments.Sum(e => ResolveMotorSlotCount(e));
        }

        public static void SetMotorMaterial(MotorRuleRow row, MaterialListItemDto item)
        {
            if (row == null || item == null) return;
            row.MaterialCode = item.MaterialCode ?? "";
            row.MaterialName = item.MaterialName ?? "";
            row.MaterialSpecification = item.Specification ?? "";
        }

        public static void ApplyGearboxToMotor(MotorRuleSet set, int motorIndex, MaterialGearboxInfo info)
        {
            if (set?.Motors == null || info == null || !info.HasAnyValue) return;
            if (motorIndex < 0 || motorIndex >= set.Motors.Count) return;
            var motor = set.Motors[motorIndex];
            if (motor?.Fields == null) motor.Fields = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(info.ReducerSeries))
                motor.Fields[ReducerSeriesFieldKey] = info.ReducerSeries.Trim();
            if (!string.IsNullOrWhiteSpace(info.GearboxFrameNo))
                motor.Fields[GearboxFrameNoFieldKey] = info.GearboxFrameNo.Trim();
        }

        public static string SerializeRuleSet(MotorRuleSet set, int slotCount = 0)
        {
            var payload = new MotorRulePayload
            {
                Version = 2,
                SlotCount = slotCount > 0 ? slotCount : (set?.Motors?.Count ?? 0),
                Data = set ?? new MotorRuleSet()
            };
            return JsonConvert.SerializeObject(payload, Formatting.None);
        }

        public static MotorRuleSet EnsureMotorRows(MotorRuleSet set, int motorCount, bool isRule1)
        {
            set = set ?? new MotorRuleSet();
            if (set.Motors == null) set.Motors = new List<MotorRuleRow>();
            motorCount = Math.Max(1, Math.Min(motorCount, MaxMotorSlotCount));

            while (set.Motors.Count < motorCount)
            {
                set.Motors.Add(new MotorRuleRow
                {
                    MotorLabel = GetMotorLabel(set.Motors.Count),
                    Fields = new Dictionary<string, string>()
                });
            }

            while (set.Motors.Count > motorCount)
                set.Motors.RemoveAt(set.Motors.Count - 1);

            for (var i = 0; i < set.Motors.Count; i++)
            {
                if (set.Motors[i] == null)
                    set.Motors[i] = new MotorRuleRow();
                if (set.Motors[i].Fields == null)
                    set.Motors[i].Fields = new Dictionary<string, string>();
                set.Motors[i].MotorLabel = GetMotorLabel(i);
                foreach (var col in isRule1 ? Rule1Columns : Rule2Columns)
                {
                    if (!set.Motors[i].Fields.ContainsKey(col.Key))
                        set.Motors[i].Fields[col.Key] = "";
                }
            }

            return set;
        }

        private static MotorRuleSet NormalizeSet(MotorRuleSet set, bool isRule1)
        {
            if (set?.Motors == null) return new MotorRuleSet();
            foreach (var row in set.Motors)
            {
                if (row?.Fields == null) continue;
                var keys = row.Fields.Keys.ToList();
                foreach (var k in keys)
                    row.Fields[k] = row.Fields[k] ?? "";
            }
            return set;
        }

        public static bool IsRuleFilled(string stored, bool isRule1)
        {
            var set = ParseRuleSet(stored, isRule1);
            return set.Motors != null && set.Motors.Any(RowHasAnyValue);

            bool RowHasAnyValue(MotorRuleRow r) =>
                r?.Fields != null && r.Fields.Values.Any(v => !string.IsNullOrWhiteSpace(v));
        }

        /// <summary>明细表/弹窗摘要：有填写则拼接关键字段，未填返回空字符串（不显示星号）。</summary>
        public static string BuildDisplaySummary(string stored, bool isRule1)
        {
            var set = ParseRuleSet(stored, isRule1);
            var cols = isRule1 ? Rule1Columns : Rule2Columns;
            var parts = new List<string>();
            foreach (var motor in set.Motors ?? new List<MotorRuleRow>())
            {
                if (motor?.Fields == null) continue;
                foreach (var col in cols)
                {
                    if (motor.Fields.TryGetValue(col.Key, out var v) && !string.IsNullOrWhiteSpace(v))
                        parts.Add(v.Trim());
                }
            }

            if (parts.Count == 0)
                return "";

            var joined = string.Join(" / ", parts.Take(6));
            if (joined.Length > 48) joined = joined.Substring(0, 45) + "...";
            return joined;
        }

        /// <summary>明细表「电机型号」列：由规则配置1（列表字段）拼凑。</summary>
        public static string BuildModelSummaryFromStored(string customConfig1) =>
            BuildDisplaySummary(customConfig1, true);

        public static string BuildModelSummaryFromRuleSet(MotorRuleSet set)
        {
            if (set == null) return "";
            return BuildModelSummaryForMotor(SerializeRuleSet(set), 0);
        }

        /// <summary>明细表「电机编号」列：优先调用物料编码接口，失败时回退本地已绑定字段。</summary>
        public static string ResolveMotorNumberFromMaterialApi(EquipmentModel equipment, IMaterialApiService materialApi)
        {
            if (equipment == null) return "";
            var code = (equipment.MaterialCode ?? "").Trim();
            if (string.IsNullOrEmpty(code)) return "";

            if (materialApi == null || !AuthService.IsLoggedIn)
                return FormatMotorNumberLocal(equipment);

            try
            {
                var list = materialApi.SearchMaterials(code, 1, 30);
                if (list == null || list.Count == 0)
                    return FormatMotorNumberLocal(equipment);

                var hit = list.FirstOrDefault(x =>
                              string.Equals((x.MaterialCode ?? "").Trim(), code, StringComparison.OrdinalIgnoreCase))
                          ?? list[0];

                if (!string.IsNullOrWhiteSpace(hit.MaterialName))
                    equipment.MaterialName = hit.MaterialName.Trim();
                if (!string.IsNullOrWhiteSpace(hit.Specification))
                    equipment.MaterialSpecification = hit.Specification.Trim();

                return hit.DisplayText ?? FormatMotorNumberLocal(equipment);
            }
            catch
            {
                return FormatMotorNumberLocal(equipment);
            }
        }

        public static string FormatMotorNumberLocal(EquipmentModel equipment)
        {
            if (equipment == null) return "";
            var code = (equipment.MaterialCode ?? "").Trim();
            if (string.IsNullOrEmpty(code)) return "";
            var name = (equipment.MaterialName ?? "").Trim();
            var spec = (equipment.MaterialSpecification ?? "").Trim();
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(spec)) return code;
            var specPart = string.IsNullOrEmpty(spec) ? "" : " | " + spec;
            return code + " | " + name + specPart;
        }

        /// <summary>规则配置1 摘要；isRule1=false 时请用 <see cref="ResolveMotorNumberFromMaterialApi"/>。</summary>
        public static string BuildMaskedSummary(string stored, bool isRule1) =>
            isRule1 ? BuildModelSummaryFromStored(stored) : "";

        public static bool IsMaterialDerivedFieldKey(string fieldKey) =>
            string.Equals(fieldKey, ReducerSeriesFieldKey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fieldKey, GearboxFrameNoFieldKey, StringComparison.OrdinalIgnoreCase);
    }
}
