using System;
using System.Collections.Generic;
using CadPlugins.Models;
using Gssoft.Gscad.DatabaseServices;

namespace CadPlugins.Services
{
    /// <summary>
    /// 将明细表「设备编号 / 物料编码 / 电机型号 / 电机编码」列内容写回设备块属性（Tag 与列名一致；多电机后缀 1、2、3…）。
    /// </summary>
    public static class EquipmentDetailAttributeSync
    {
        public const string DeviceNumberTag = "设备编号";
        public const string MaterialCodeTag = "物料编码";
        public const string MotorModelTagPrefix = "电机型号";
        public const string MotorCodeTagPrefix = "电机编码";

        /// <summary>电机型号属性 Tag（motorIndex 从 0 起，显示为 1、2、3…）。</summary>
        public static string MotorModelTag(int motorIndex) =>
            MotorModelTagPrefix + (motorIndex + 1);

        /// <summary>电机编码属性 Tag（motorIndex 从 0 起，显示为 1、2、3…）。</summary>
        public static string MotorCodeTag(int motorIndex) =>
            MotorCodeTagPrefix + (motorIndex + 1);

        /// <summary>设备编号以外的明细属性：仅存数据，不在图面显示。</summary>
        public static bool IsHiddenStorageTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return false;
            if (string.Equals(tag.Trim(), DeviceNumberTag, StringComparison.Ordinal)) return false;
            if (string.Equals(tag.Trim(), MaterialCodeTag, StringComparison.Ordinal)) return true;
            var t = tag.Trim();
            if (t.StartsWith(MotorModelTagPrefix, StringComparison.Ordinal)) return true;
            if (t.StartsWith(MotorCodeTagPrefix, StringComparison.Ordinal)) return true;
            return false;
        }

        public static bool IsMotorConfigured(EquipmentModel equipment, int motorIndex)
        {
            if (equipment == null || motorIndex < 0) return false;
            return MotorRuleConfigService.IsMotorModelFilled(equipment.CustomConfig1, motorIndex)
                   || MotorRuleConfigService.IsMotorMaterialFilled(equipment.CustomConfig1, motorIndex);
        }

        /// <summary>与明细表单元格一致的属性列表（电机仅已配置台次；不预写空槽位）。</summary>
        public static IEnumerable<(string Tag, string Value, string Prompt)> CollectAttributes(EquipmentModel equipment)
        {
            if (equipment == null) yield break;

            var deviceNumber = (equipment.DeviceNumber ?? "").Trim();
            if (!string.IsNullOrEmpty(deviceNumber))
                yield return (DeviceNumberTag, deviceNumber, DeviceNumberTag);

            yield return (MaterialCodeTag, equipment.MaterialCode ?? "", MaterialCodeTag);

            for (var i = 0; i < MotorRuleConfigService.MaxMotorSlotCount; i++)
            {
                if (!IsMotorConfigured(equipment, i)) continue;
                yield return (
                    MotorModelTag(i),
                    MotorRuleConfigService.BuildModelSummaryForMotor(equipment.CustomConfig1, i) ?? "",
                    MotorModelTag(i));
                yield return (
                    MotorCodeTag(i),
                    MotorRuleConfigService.FormatMotorNumberForMotor(equipment.CustomConfig1, i) ?? "",
                    MotorCodeTag(i));
            }
        }

        /// <summary>在设备块上确保属性存在并写入明细列内容。</summary>
        public static void SyncToEquipmentBlock(EquipmentModel equipment, out string warning)
        {
            warning = null;
            if (equipment == null) return;
            if (!(equipment.EntityId is ObjectId eid) || eid.IsNull)
            {
                warning = "当前设备缺少可写回的 CAD 块引用。";
                return;
            }

            var errors = new List<string>();
            foreach (var (tag, value, prompt) in CollectAttributes(equipment))
            {
                if (!StatisticsService.TryEnsureAndSetEquipmentBlockAttribute(eid, tag, value, prompt, out var err))
                {
                    if (!string.IsNullOrWhiteSpace(err))
                        errors.Add(tag + "写回失败：" + err);
                    else
                        errors.Add(tag + "写回失败。");
                }
            }

            if (errors.Count > 0)
                warning = string.Join("\r\n", errors);
        }

        /// <summary>在已有事务内向设备块写入属性值（须已存在对应 ATTDEF/ATT）。</summary>
        public static void ApplyToEquipmentBlockInTransaction(Transaction tr, EquipmentModel equipment)
        {
            if (tr == null || equipment == null) return;
            if (!(equipment.EntityId is ObjectId eid) || eid.IsNull) return;
            var br = tr.GetObject(eid, OpenMode.ForWrite) as BlockReference;
            if (br == null) return;

            foreach (var (tag, value, _) in CollectAttributes(equipment))
                StatisticsService.SetEquipmentBlockAttributeValueInTransaction(tr, br, tag, value);
        }
    }
}
