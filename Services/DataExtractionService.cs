using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CadPlugins.Models;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.Geometry;

namespace CadPlugins.Services
{
    /// <summary>
    /// 仿 DATAEXTRACTION/DX：从当前图纸提取所有块/动态块的属性数据（块名、图层、坐标、属性名值）
    /// </summary>
    public class DataExtractionService
    {
        /// <summary>
        /// 对当前文档执行块属性提取，返回所有块参照及其属性（含动态块属性）
        /// </summary>
        public BlockAttributeExtractionResult Run()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
                throw new InvalidOperationException("当前没有打开的图纸，请先打开浩辰 CAD 图形文件。");

            var db = doc.Database;
            var result = new BlockAttributeExtractionResult
            {
                DrawingName = System.IO.Path.GetFileNameWithoutExtension(doc.Name) ?? "未命名",
                StatTime = DateTime.Now
            };

            var allTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                    foreach (ObjectId id in btr)
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || !(ent is BlockReference br))
                            continue;

                        var blockName = GetBlockDisplayName(tr, br);
                        if (string.IsNullOrWhiteSpace(blockName))
                            continue;
                        // 跳过自动编号功能插入的“编号块”，避免将编号标记块也作为设备块提取
                        if (string.Equals(blockName, "编号块", StringComparison.Ordinal))
                            continue;
                        if (string.Equals(blockName, "物料编码块", StringComparison.Ordinal))
                            continue;
                        // 只提取块名包含 "NK-" 的块；不含 "NK-" 的块不提取
                        if (blockName.IndexOf("NK-", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;

                        var tagToValue = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (ObjectId aid in br.AttributeCollection)
                        {
                            var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                            if (ar != null && !string.IsNullOrEmpty(ar.Tag))
                            {
                                tagToValue[ar.Tag] = ar.TextString ?? "";
                                allTags.Add(ar.Tag);
                            }
                        }
                        MergeDynamicBlockProperties(br, tagToValue);
                        foreach (var k in tagToValue.Keys)
                            allTags.Add(k);

                        var pos = br.Position;
                        result.Rows.Add(new BlockAttributeExtractionRow
                        {
                            BlockName = blockName,
                            Layer = br.Layer ?? "",
                            PositionX = pos.X,
                            PositionY = pos.Y,
                            Attributes = new Dictionary<string, string>(tagToValue, StringComparer.OrdinalIgnoreCase)
                        });
                    }

                    tr.Commit();
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("遍历图纸块时发生错误：" + ex.Message, ex);
                }
            }

            result.AllAttributeTags = allTags.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
            return result;
        }

        private static string GetBlockDisplayName(Transaction tr, BlockReference br)
        {
            var blockName = br.Name ?? "";
            var defName = GetDynamicBlockDefinitionName(tr, br) ?? GetBlockDefinitionName(tr, br.BlockId);
            var displayName = GetBlockReferenceDisplayName(br);
            return ResolveBlockDisplayName(defName, displayName, blockName);
        }

        /// <summary>
        /// 动态块真实块名：从 BlockReference.DynamicBlockTableRecord 取块定义名，与 LIST 中的“块名”一致
        /// </summary>
        private static string GetDynamicBlockDefinitionName(Transaction tr, BlockReference br)
        {
            if (tr == null || br == null) return null;
            try
            {
                var prop = br.GetType().GetProperty("DynamicBlockTableRecord");
                if (prop == null) return null;
                var dynamicBlockId = prop.GetValue(br);
                if (dynamicBlockId == null) return null;
                var id = (ObjectId)dynamicBlockId;
                if (id.IsNull) return null;
                var name = GetBlockDefinitionName(tr, id);
                if (string.IsNullOrWhiteSpace(name) || IsAnonymousBlockName(name) || IsContainerBlockName(name))
                    return null;
                return name.Trim();
            }
            catch
            {
                return null;
            }
        }

        private static string GetBlockDefinitionName(Transaction tr, ObjectId blockId)
        {
            if (tr == null || blockId.IsNull) return null;
            try
            {
                var btr = tr.GetObject(blockId, OpenMode.ForRead) as BlockTableRecord;
                var name = btr?.Name;
                return !string.IsNullOrWhiteSpace(name) ? name.Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        private static string GetBlockReferenceDisplayName(BlockReference br)
        {
            if (br == null) return null;
            var t = br.GetType();
            var namesToTry = new[]
            {
                "EffectiveName", "OriginalBlockName", "BlockName", "Name",
                "DisplayName", "RealName", "OriginalName", "TrueBlockName", "BlockDisplayName"
            };
            foreach (var propName in namesToTry)
            {
                try
                {
                    var prop = t.GetProperty(propName);
                    var name = prop?.GetValue(br) as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    name = name.Trim();
                    if (!IsAnonymousBlockName(name) && !IsContainerBlockName(name))
                        return name;
                }
                catch { }
            }
            return null;
        }

        private static bool IsContainerBlockName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            var n = name.Trim();
            return string.Equals(n, BlockTableRecord.ModelSpace, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, BlockTableRecord.PaperSpace, StringComparison.OrdinalIgnoreCase)
                || (n.StartsWith("*", StringComparison.Ordinal) && n.IndexOf("Model_Space", StringComparison.OrdinalIgnoreCase) >= 0)
                || (n.StartsWith("*", StringComparison.Ordinal) && n.IndexOf("Paper_Space", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool IsAnonymousBlockName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var n = name.Trim();
            return n.StartsWith("*U", StringComparison.OrdinalIgnoreCase) && n.Length > 2
                && n.Substring(2).All(c => char.IsDigit(c));
        }

        private static string ResolveBlockDisplayName(string defName, string displayName, string blockName)
        {
            var defOk = !string.IsNullOrWhiteSpace(defName) && !IsContainerBlockName(defName);
            var displayOk = !string.IsNullOrWhiteSpace(displayName) && !IsContainerBlockName(displayName);
            var blockOk = !string.IsNullOrWhiteSpace(blockName) && !IsContainerBlockName(blockName);
            if (defOk && !IsAnonymousBlockName(defName))
                return defName.Trim();
            if (displayOk)
                return displayName.Trim();
            if (defOk)
                return defName.Trim();
            return blockOk ? blockName.Trim() : null;
        }

        private static void MergeDynamicBlockProperties(BlockReference br, Dictionary<string, string> tagToValue)
        {
            GstarDynamicBlockPropertyHelper.MergeInto(br, tagToValue);
        }
    }
}
