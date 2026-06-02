using System;
using System.Collections.Generic;
using System.Linq;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.Geometry;

namespace CadPlugins.Services
{
    /// <summary>
    /// 为当前选中的块参照在其实际使用的块定义上新增属性定义(ATTDEF)，并补上缺失的属性引用(ATT)。
    /// 明细存储类属性（物料编码、电机型号/编码）创建为不可见；设备编号等保持图面可见。
    /// </summary>
    public static class BlockAttributeAppendService
    {
        /// <summary>
        /// 在已提交的画图环境中执行；返回新挂上属性参照的数量，失败时 <paramref name="error"/> 非空。
        /// </summary>
        public static int AppendTagToSelectedReferences(Document doc, IEnumerable<ObjectId> blockReferenceIds,
            string tag, string defaultText, string promptText, out string error)
        {
            error = null;
            if (doc == null) { error = "当前没有活动文档。"; return 0; }
            var tagNorm = (tag ?? "").Trim();
            if (string.IsNullOrEmpty(tagNorm)) { error = "属性标记(Tag)不能为空。"; return 0; }

            var pr = (promptText ?? "").Trim();
            if (string.IsNullOrEmpty(pr)) pr = tagNorm;
            var defTxt = defaultText ?? "";

            var ids = blockReferenceIds?.Where(id => !id.IsNull).Distinct().ToList()
                      ?? new List<ObjectId>();
            if (ids.Count == 0) { error = "没有有效的块参照。"; return 0; }

            var db = doc.Database;
            int appendedRefs = 0;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var byDef = new Dictionary<ObjectId, List<BlockReference>>();
                foreach (var rid in ids)
                {
                    var br = tr.GetObject(rid, OpenMode.ForRead, false) as BlockReference;
                    if (br == null || br.IsErased) continue;
                    if (br.BlockId.IsNull) continue;

                    if (!byDef.TryGetValue(br.BlockId, out var list))
                    {
                        list = new List<BlockReference>();
                        byDef[br.BlockId] = list;
                    }
                    list.Add(br);
                }

                if (byDef.Count == 0)
                {
                    tr.Commit();
                    error = "所选图元中没有块参照。";
                    return 0;
                }

                foreach (var kv in byDef)
                {
                    var defId = kv.Key;
                    var refs = kv.Value;
                    BlockTableRecord btr;
                    try
                    {
                        btr = (BlockTableRecord)tr.GetObject(defId, OpenMode.ForWrite);
                    }
                    catch (Exception ex)
                    {
                        error = "无法打开块定义进行写入（是否 xref 或锁定？）：" + ex.Message;
                        tr.Abort();
                        return 0;
                    }

                    AttributeDefinition attDef = FindAttributeDefinitionByTag(tr, btr, tagNorm);
                    if (attDef == null)
                    {
                        try
                        {
                            attDef = CreateNewAttributeDefinition(tr, btr, tagNorm, pr, defTxt);
                        }
                        catch (Exception ex)
                        {
                            error = "添加属性定义失败：" + ex.Message;
                            tr.Abort();
                            return 0;
                        }
                    }
                    else
                    {
                        try
                        {
                            var attDefWrite = (AttributeDefinition)tr.GetObject(attDef.ObjectId, OpenMode.ForWrite);
                            EnsureAttributeDefinitionVisibility(attDefWrite, tagNorm);
                            attDef = attDefWrite;
                        }
                        catch { }
                    }

                    foreach (var br in refs)
                    {
                        if (ReferenceHasAttributeTag(tr, br, tagNorm)) continue;
                        try
                        {
                            if (attDef.Constant) continue;
                        }
                        catch { }

                        var brw = (BlockReference)tr.GetObject(br.ObjectId, OpenMode.ForWrite);
                        if (AppendOneAttributeReference(tr, brw, attDef, tagNorm)) appendedRefs++;
                    }
                }

                tr.Commit();
            }

            return appendedRefs;
        }

        private static bool TryParseMotorSuffixIndex(string tagNorm, string prefix, out int index)
        {
            index = 0;
            if (string.IsNullOrEmpty(tagNorm) || string.IsNullOrEmpty(prefix)) return false;
            if (!tagNorm.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var suffix = tagNorm.Substring(prefix.Length);
            return int.TryParse(suffix, out index) && index >= 1;
        }

        private static AttributeDefinition FindAttributeDefinitionByTag(Transaction tr, BlockTableRecord btr, string tagNorm)
        {
            foreach (ObjectId eid in btr)
            {
                var ad = tr.GetObject(eid, OpenMode.ForRead) as AttributeDefinition;
                if (ad == null) continue;
                if (string.Equals((ad.Tag ?? "").Trim(), tagNorm, StringComparison.OrdinalIgnoreCase))
                    return ad;
            }
            return null;
        }

        private static AttributeDefinition CreateNewAttributeDefinition(Transaction tr, BlockTableRecord btr,
            string tagNorm, string prompt, string defaultText)
        {
            var hidden = EquipmentDetailAttributeSync.IsHiddenStorageTag(tagNorm);
            var h = GuessAttributeTextHeight(tr, btr);
            double y = 0;
            if (!hidden)
            {
                if (string.Equals(tagNorm, "PNO", StringComparison.OrdinalIgnoreCase))
                    y = h * 1.55;
                else if (string.Equals(tagNorm, "PCFG1", StringComparison.OrdinalIgnoreCase))
                    y = h * 0.35;
                else if (string.Equals(tagNorm, "PCFG2", StringComparison.OrdinalIgnoreCase))
                    y = -h * 1.15;
                else if (string.Equals(tagNorm, EquipmentDetailAttributeSync.DeviceNumberTag, StringComparison.Ordinal))
                    y = h * 4.15;
            }

            var ad = new AttributeDefinition
            {
                Position = new Point3d(0, y, 0),
                Height = h,
                Tag = tagNorm,
                Prompt = prompt,
                TextString = defaultText
            };
            if (!hidden)
            {
                try { ad.ColorIndex = 1; }
                catch { }
            }

            EnsureAttributeDefinitionVisibility(ad, tagNorm);

            btr.AppendEntity(ad);
            tr.AddNewlyCreatedDBObject(ad, true);
            return ad;
        }

        private static void EnsureAttributeDefinitionVisibility(AttributeDefinition ad, string tagNorm)
        {
            if (ad == null) return;
            var hidden = EquipmentDetailAttributeSync.IsHiddenStorageTag(tagNorm);
            TrySetAttributeInvisible(ad, hidden);
        }

        private static void TrySetAttributeInvisible(object attributeEntity, bool invisible)
        {
            if (attributeEntity == null) return;
            try
            {
                var invisibleProp = attributeEntity.GetType().GetProperty("Invisible");
                if (invisibleProp != null && invisibleProp.PropertyType == typeof(bool) && invisibleProp.CanWrite)
                    invisibleProp.SetValue(attributeEntity, invisible, null);
            }
            catch { }
        }

        /// <summary>按明细存储规则设置属性实体是否隐藏（供写回后更新已有 ATT 使用）。</summary>
        public static void ApplyDetailStorageVisibility(object attributeEntity, string tagNorm)
        {
            TrySetAttributeInvisible(attributeEntity, EquipmentDetailAttributeSync.IsHiddenStorageTag(tagNorm));
        }

        private static double GuessAttributeTextHeight(Transaction tr, BlockTableRecord btr)
        {
            foreach (ObjectId eid in btr)
            {
                var sample = tr.GetObject(eid, OpenMode.ForRead) as AttributeDefinition;
                if (sample == null) continue;
                try
                {
                    if (sample.Height > 1e-6) return sample.Height;
                }
                catch { }
            }
            return 250.0;
        }

        private static bool ReferenceHasAttributeTag(Transaction tr, BlockReference br, string tagNorm)
        {
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null) continue;
                if (string.Equals((ar.Tag ?? "").Trim(), tagNorm, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool AppendOneAttributeReference(Transaction tr, BlockReference br, AttributeDefinition attDef, string tagNorm)
        {
            try
            {
                var ar = new AttributeReference();
                ar.SetAttributeFromBlock(attDef, br.BlockTransform);
                ar.TextString = attDef.TextString ?? "";
                TrySetAttributeInvisible(ar, EquipmentDetailAttributeSync.IsHiddenStorageTag(tagNorm));
                br.AttributeCollection.AppendAttribute(ar);
                tr.AddNewlyCreatedDBObject(ar, true);
                return true;
            }
            catch
            {
                try
                {
                    var hidden = EquipmentDetailAttributeSync.IsHiddenStorageTag(tagNorm);
                    var ar = new AttributeReference
                    {
                        Tag = attDef.Tag,
                        TextString = attDef.TextString ?? "",
                        Position = attDef.Position.TransformBy(br.BlockTransform),
                        Height = attDef.Height
                    };
                    if (!hidden)
                    {
                        try { ar.ColorIndex = attDef.ColorIndex; } catch { }
                    }
                    TrySetAttributeInvisible(ar, hidden);
                    br.AttributeCollection.AppendAttribute(ar);
                    tr.AddNewlyCreatedDBObject(ar, true);
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }
    }
}
