using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CadPlugins.Models;
using CadPlugins.Rules;
// 浩辰 CAD 2025 .NET API（Gssoft.Gscad），见 GstarCAD2025_.NET_development.pdf
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.Runtime;

namespace CadPlugins.Services
{
    /// <summary>
    /// 统计服务层：遍历当前图纸，应用识别规则，聚合统计并检测异常
    /// </summary>
    public class StatisticsService
    {
        private readonly RecognitionRule _rule;

        public StatisticsService(RecognitionRule rule)
        {
            _rule = rule ?? throw new ArgumentNullException(nameof(rule));
        }

        /// <summary>
        /// 对当前文档执行统计，返回明细、汇总与异常列表
        /// </summary>
        public StatisticsResult Run()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
                throw new InvalidOperationException("当前没有打开的图纸，请先打开浩辰 CAD 图形文件。");

            var db = doc.Database;
            var result = new StatisticsResult
            {
                DrawingName = System.IO.Path.GetFileNameWithoutExtension(doc.Name) ?? "未命名",
                StatTime = DateTime.Now,
                IsSelectionScoped = false
            };

            using (var tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    var (labelIndexByHandle, labelIndexByPosition) = BuildLabelBlockIndex(tr, btr);
                    var usedByPosition = new HashSet<ObjectId>();
                    ProcessModelSpace(tr, btr, result, null, labelIndexByHandle, labelIndexByPosition, usedByPosition);
                    tr.Commit();
                }
                catch (System.Exception ex)
                {
                    throw new InvalidOperationException("遍历图纸时发生错误：" + ex.Message, ex);
                }
            }

            ExpandTrackWithAccessoriesRows(result);
            BuildSummary(result);
            return result;
        }

        /// <summary>
        /// 对当前文档中选中的图元执行统计（框选区域），返回明细、汇总与异常列表
        /// </summary>
        public StatisticsResult Run(SelectionSet selectionSet)
        {
            if (selectionSet == null || selectionSet.Count == 0)
                throw new InvalidOperationException("未选择任何图元，请框选要统计的区域。");

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
                throw new InvalidOperationException("当前没有打开的图纸，请先打开浩辰 CAD 图形文件。");

            var allowedIds = new HashSet<ObjectId>();
            foreach (ObjectId id in selectionSet.GetObjectIds())
                allowedIds.Add(id);

            var db = doc.Database;
            var result = new StatisticsResult
            {
                DrawingName = System.IO.Path.GetFileNameWithoutExtension(doc.Name) ?? "未命名",
                StatTime = DateTime.Now,
                IsSelectionScoped = true
            };

            using (var tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var btr = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    var (labelIndexByHandle, labelIndexByPosition) = BuildLabelBlockIndex(tr, btr);
                    var usedByPosition = new HashSet<ObjectId>();
                    ProcessModelSpace(tr, btr, result, allowedIds, labelIndexByHandle, labelIndexByPosition, usedByPosition);
                    tr.Commit();
                }
                catch (System.Exception ex)
                {
                    throw new InvalidOperationException("遍历选中图元时发生错误：" + ex.Message, ex);
                }
            }

            ExpandTrackWithAccessoriesRows(result);
            BuildSummary(result);
            return result;
        }

        /// <summary>
        /// 扩展明细行顺序（紧跟主行）：原纸小车轨道(含纠正器)→5 行附件；上纸平台→气动纠正器；
        /// 轨道含附件→控制线含立柱横梁及附件、激光定位、安全扫描仪、切长检测（手推车轨道含附件除外，仅主行）。
        /// 界面与 Excel 明细/汇总均依赖此顺序。
        /// </summary>
        private static void ExpandTrackWithAccessoriesRows(StatisticsResult result)
        {
            if (result?.Details == null || result.Details.Count == 0) return;

            const string trackKeyword = "轨道含附件";
            const string yzTrackCorrectorKeyword = "原纸小车轨道(含纠正器)";
            var expanded = new List<EquipmentModel>();

            foreach (var d in result.Details)
            {
                var parentMainName = EquipmentModel.FormatEquipmentDisplayName(d.EquipmentType, d.DriveCountText, d.DriveCount, stripNkPrefix: true);
                var parentMainModel = EquipmentModel.GetModelForDisplay(d);

                // 单原纸小车轨道：主行与附带均 *2；附带仅包含进纸小车、液压纠正器
                var typeName = (d.EquipmentType ?? "").Replace(" ", "");
                var hitSingleYzTrack =
                    typeName.IndexOf("单原纸小车轨道", StringComparison.Ordinal) >= 0;
                if (hitSingleYzTrack)
                {
                    var baseQty = Math.Max(0, d.Quantity);
                    var qtyMainAndAccessories = baseQty * 2;
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = d.EquipmentType,
                        Model = d.Model,
                        Quantity = qtyMainAndAccessories,
                        EquipmentWidth = d.EquipmentWidth,
                        EquipmentLength = d.EquipmentLength,
                        DriveCount = d.DriveCount,
                        DriveCountText = d.DriveCountText,
                        Location = d.Location,
                        Remark = d.Remark,
                        PositionX = d.PositionX,
                        PositionY = d.PositionY,
                        DeviceNumber = d.DeviceNumber,
                        LabelBlockId = d.LabelBlockId,
                        CustomConfig1 = d.CustomConfig1,
                        CustomConfig2 = d.CustomConfig2,
                        EntityId = d.EntityId,
                        BlockOrEntityName = d.BlockOrEntityName,
                        IsAnomaly = d.IsAnomaly,
                        AnomalyMessage = d.AnomalyMessage
                    });
                    foreach (var name in new[] { "进纸小车", "液压纠正器" })
                    {
                        expanded.Add(new EquipmentModel
                        {
                            EquipmentType = name,
                            Quantity = qtyMainAndAccessories,
                            Model = null,
                            EquipmentWidth = null,
                            EquipmentLength = null,
                            DriveCount = null,
                            DriveCountText = null,
                            Location = null,
                            Remark = null,
                            PositionX = null,
                            PositionY = null,
                            DeviceNumber = null,
                            LabelBlockId = null,
                            ParentMainName = parentMainName,
                            ParentMainModel = parentMainModel,
                            EntityId = null,
                            BlockOrEntityName = null,
                            IsAnomaly = false,
                            AnomalyMessage = null
                        });
                    }
                    continue;
                }

                // 轨道(无纠正器)：按“含纠正器”同样数量规则生成 5 行附件
                var hitTrackNoCorrector =
                    typeName.IndexOf("轨道(无纠正器)", StringComparison.Ordinal) >= 0 ||
                    typeName.IndexOf("轨道（无纠正器）", StringComparison.Ordinal) >= 0 ||
                    (typeName.IndexOf("轨道", StringComparison.Ordinal) >= 0 && typeName.IndexOf("无纠正器", StringComparison.Ordinal) >= 0);
                if (hitTrackNoCorrector)
                {
                    var baseQty = Math.Max(0, d.Quantity);
                    var qtyMainAndFour = baseQty * 2;
                    var qtyAirbag = baseQty * 4;
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = d.EquipmentType,
                        Model = d.Model,
                        Quantity = qtyMainAndFour,
                        EquipmentWidth = d.EquipmentWidth,
                        EquipmentLength = d.EquipmentLength,
                        DriveCount = d.DriveCount,
                        DriveCountText = d.DriveCountText,
                        Location = d.Location,
                        Remark = d.Remark,
                        PositionX = d.PositionX,
                        PositionY = d.PositionY,
                        DeviceNumber = d.DeviceNumber,
                        LabelBlockId = d.LabelBlockId,
                        CustomConfig1 = d.CustomConfig1,
                        CustomConfig2 = d.CustomConfig2,
                        EntityId = d.EntityId,
                        BlockOrEntityName = d.BlockOrEntityName,
                        IsAnomaly = d.IsAnomaly,
                        AnomalyMessage = d.AnomalyMessage
                    });
                    foreach (var name in new[] { "进纸小车", "液压纠正器", "退纸小车", "转向轨迹器" })
                    {
                        expanded.Add(new EquipmentModel
                        {
                            EquipmentType = name,
                            Quantity = qtyMainAndFour,
                            Model = null,
                            EquipmentWidth = null,
                            EquipmentLength = null,
                            DriveCount = null,
                            DriveCountText = null,
                            Location = null,
                            Remark = null,
                            PositionX = null,
                            PositionY = null,
                            DeviceNumber = null,
                            LabelBlockId = null,
                            ParentMainName = parentMainName,
                            ParentMainModel = parentMainModel,
                            EntityId = null,
                            BlockOrEntityName = null,
                            IsAnomaly = false,
                            AnomalyMessage = null
                        });
                    }
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = "气囊退纸器",
                        Quantity = qtyAirbag,
                        Model = null,
                        EquipmentWidth = null,
                        EquipmentLength = null,
                        DriveCount = null,
                        DriveCountText = null,
                        Location = null,
                        Remark = null,
                        PositionX = null,
                        PositionY = null,
                        DeviceNumber = null,
                        LabelBlockId = null,
                        ParentMainName = parentMainName,
                        ParentMainModel = parentMainModel,
                        EntityId = null,
                        BlockOrEntityName = null,
                        IsAnomaly = false,
                        AnomalyMessage = null
                    });
                    continue;
                }

                // 当设备名称包含「原纸小车轨道(含纠正器)」时，在该行下方插入 5 行（仅数量有效）：
                // 主行及进纸小车、液压纠正器、退纸小车、转向轨迹器：数量=原数量*2；气囊退纸器：数量=原数量*4
                var hitYzTrackCorrector =
                    typeName.IndexOf(yzTrackCorrectorKeyword, StringComparison.Ordinal) >= 0 ||
                    typeName.IndexOf("原纸小车轨道（含纠正器）", StringComparison.Ordinal) >= 0 ||
                    (typeName.IndexOf("原纸小车轨道", StringComparison.Ordinal) >= 0 && typeName.IndexOf("纠正器", StringComparison.Ordinal) >= 0);
                if (hitYzTrackCorrector)
                {
                    var baseQty = Math.Max(0, d.Quantity);
                    var qtyMainAndFour = baseQty * 2;
                    var qtyAirbag = baseQty * 4;
                    // 主行数量按规则 *2，其它字段保持原值
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = d.EquipmentType,
                        Model = d.Model,
                        Quantity = qtyMainAndFour,
                        EquipmentWidth = d.EquipmentWidth,
                        EquipmentLength = d.EquipmentLength,
                        DriveCount = d.DriveCount,
                        DriveCountText = d.DriveCountText,
                        Location = d.Location,
                        Remark = d.Remark,
                        PositionX = d.PositionX,
                        PositionY = d.PositionY,
                        DeviceNumber = d.DeviceNumber,
                        LabelBlockId = d.LabelBlockId,
                        CustomConfig1 = d.CustomConfig1,
                        CustomConfig2 = d.CustomConfig2,
                        EntityId = d.EntityId,
                        BlockOrEntityName = d.BlockOrEntityName,
                        IsAnomaly = d.IsAnomaly,
                        AnomalyMessage = d.AnomalyMessage
                    });
                    foreach (var name in new[] { "进纸小车", "液压纠正器", "退纸小车", "转向轨迹器" })
                    {
                        expanded.Add(new EquipmentModel
                        {
                            EquipmentType = name,
                            Quantity = qtyMainAndFour,
                            Model = null,
                            EquipmentWidth = null,
                            EquipmentLength = null,
                            DriveCount = null,
                            DriveCountText = null,
                            Location = null,
                            Remark = null,
                            PositionX = null,
                            PositionY = null,
                            DeviceNumber = null,
                            LabelBlockId = null,
                            ParentMainName = parentMainName,
                            ParentMainModel = parentMainModel,
                            EntityId = null,
                            BlockOrEntityName = null,
                            IsAnomaly = false,
                            AnomalyMessage = null
                        });
                    }
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = "气囊退纸器",
                        Quantity = qtyAirbag,
                        Model = null,
                        EquipmentWidth = null,
                        EquipmentLength = null,
                        DriveCount = null,
                        DriveCountText = null,
                        Location = null,
                        Remark = null,
                        PositionX = null,
                        PositionY = null,
                        DeviceNumber = null,
                        LabelBlockId = null,
                        ParentMainName = parentMainName,
                        ParentMainModel = parentMainModel,
                        EntityId = null,
                        BlockOrEntityName = null,
                        IsAnomaly = false,
                        AnomalyMessage = null
                    });
                    // 新增：气动纠正器，数量跟随主行（*2 后的数量）
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = "气动纠正器",
                        Quantity = qtyMainAndFour,
                        Model = null,
                        EquipmentWidth = null,
                        EquipmentLength = null,
                        DriveCount = null,
                        DriveCountText = null,
                        Location = null,
                        Remark = null,
                        PositionX = null,
                        PositionY = null,
                        DeviceNumber = null,
                        LabelBlockId = null,
                        ParentMainName = parentMainName,
                        ParentMainModel = parentMainModel,
                        EntityId = null,
                        BlockOrEntityName = null,
                        IsAnomaly = false,
                        AnomalyMessage = null
                    });
                    continue;
                }

                expanded.Add(d);

                // 设备名称含「上纸平台」时，紧跟主行插入「气动纠正器」一行（数量=1，其余为空）
                if ((d.EquipmentType ?? "").IndexOf("上纸平台", StringComparison.Ordinal) >= 0)
                {
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = "气动纠正器",
                        Quantity = 1,
                        Model = null,
                        EquipmentWidth = null,
                        EquipmentLength = null,
                        DriveCount = null,
                        DriveCountText = null,
                        Location = null,
                        Remark = null,
                        PositionX = null,
                        PositionY = null,
                        DeviceNumber = null,
                        LabelBlockId = null,
                        EntityId = null,
                        BlockOrEntityName = null,
                        IsAnomaly = false,
                        AnomalyMessage = null
                    });
                }

                if (string.IsNullOrEmpty(d.EquipmentType) || d.EquipmentType.IndexOf(trackKeyword, StringComparison.Ordinal) < 0)
                    continue;

                // 手推车轨道含附件同样含「轨道含附件」，但只保留主行，不附带控制线及三项检测
                if (typeName.IndexOf("手推车轨道含附件", StringComparison.Ordinal) >= 0)
                    continue;

                // 1) 控制线含立柱横梁及附件：数据跟随当前轨道，无 x/y
                expanded.Add(new EquipmentModel
                {
                    EquipmentType = "控制线含立柱横梁及附件",
                    Model = d.Model,
                    Quantity = d.Quantity,
                    EquipmentWidth = d.EquipmentWidth,
                    EquipmentLength = d.EquipmentLength,
                    DriveCountText = d.DriveCountText,
                    DriveCount = d.DriveCount,
                    Location = d.Location,
                    Remark = d.Remark,
                    CustomConfig1 = d.CustomConfig1,
                    CustomConfig2 = d.CustomConfig2,
                    PositionX = null,
                    PositionY = null,
                    DeviceNumber = null,
                    LabelBlockId = null,
                    ParentMainName = parentMainName,
                    ParentMainModel = parentMainModel,
                    EntityId = null,
                    BlockOrEntityName = null,
                    IsAnomaly = false,
                    AnomalyMessage = null
                });

                // 2) 激光定位、安全扫描仪、切长检测：设备宽=设备长=数量=1，无型号、无 x/y
                foreach (var name in new[] { "激光定位", "安全扫描仪", "切长检测" })
                {
                    expanded.Add(new EquipmentModel
                    {
                        EquipmentType = name,
                        Quantity = 1,
                        EquipmentWidth = 1,
                        EquipmentLength = 1,
                        Model = null,
                        PositionX = null,
                        PositionY = null,
                        DeviceNumber = null,
                        LabelBlockId = null,
                        ParentMainName = parentMainName,
                        ParentMainModel = parentMainModel,
                        EntityId = null,
                        BlockOrEntityName = null,
                        IsAnomaly = false,
                        AnomalyMessage = null
                    });
                }
            }

            result.Details.Clear();
            result.Details.AddRange(expanded);
        }

        /// <summary>
        /// 扫描模型空间中的编号块：建立 设备Handle → (编号块ObjectId, 编号文字) 的索引；
        /// 无 EQUIP_HANDLE 的编号块放入按位置兜底列表，供按插入点最近邻匹配。
        /// </summary>
        private static (Dictionary<string, (ObjectId labelId, string number)> byHandle,
            List<(double x, double y, ObjectId labelId, string number)> byPosition) BuildLabelBlockIndex(Transaction tr, BlockTableRecord btr)
        {
            var byHandle = new Dictionary<string, (ObjectId, string)>(StringComparer.OrdinalIgnoreCase);
            var byPosition = new List<(double x, double y, ObjectId labelId, string number)>();
            if (tr == null || btr == null) return (byHandle, byPosition);
            foreach (ObjectId id in btr)
            {
                var ent = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (ent == null) continue;
                var blockName = GetBlockDefinitionName(tr, ent.BlockId);
                if (!string.Equals(blockName, "编号块", StringComparison.Ordinal)) continue;
                string equipHandle = null;
                string pnoAttr = null;
                string legacyNum = null;
                foreach (ObjectId aid in ent.AttributeCollection)
                {
                    var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                    if (ar == null) continue;
                    var tag = (ar.Tag ?? "").Trim();
                    var val = (ar.TextString ?? "").Trim();
                    if (string.Equals(tag, "EQUIP_HANDLE", StringComparison.OrdinalIgnoreCase))
                        equipHandle = val;
                    else if (string.Equals(tag, NumberLabelPnoAttributeTag, StringComparison.OrdinalIgnoreCase))
                        pnoAttr = val;
                    else if (string.Equals(tag, "01", StringComparison.Ordinal) ||
                             string.Equals(tag, "编号", StringComparison.OrdinalIgnoreCase))
                        legacyNum = legacyNum ?? val;
                }
                var number = !string.IsNullOrEmpty(pnoAttr) ? pnoAttr : legacyNum;
                var pos = ent.Position;
                var numStr = number ?? "";
                if (!string.IsNullOrEmpty(equipHandle))
                    byHandle[equipHandle] = (ent.ObjectId, numStr);
                else
                    byPosition.Add((pos.X, pos.Y, ent.ObjectId, numStr));
            }
            return (byHandle, byPosition);
        }

        private void ProcessModelSpace(Transaction tr, BlockTableRecord btr, StatisticsResult result,
            HashSet<ObjectId> allowedIds,
            Dictionary<string, (ObjectId labelId, string number)> labelIndexByHandle,
            List<(double x, double y, ObjectId labelId, string number)> labelIndexByPosition,
            HashSet<ObjectId> usedByPosition)
        {
            var blockNameCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (ObjectId id in btr)
            {
                if (allowedIds != null && !allowedIds.Contains(id)) continue;

                var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (ent == null) continue;

                var layerName = ent.Layer ?? "";

                        // 块参照：按图层+属性识别设备
                        if (ent is BlockReference br)
                        {
                            var eq = ProcessBlockReference(tr, br, layerName, blockNameCount, labelIndexByHandle, labelIndexByPosition, usedByPosition);
                            if (eq != null)
                            {
                                result.Details.Add(eq);
                                if (eq.IsAnomaly) result.Anomalies.Add(eq);
                            }
                            continue;
                        }

                        // 直线/多段线：按图层统计长度或面积
                        if (ent is Line line && _rule.IsLengthLayer(layerName))
                        {
                            var len = line.Length;
                            var lineType = NormalizeEquipmentType(_rule.GetEquipmentTypeByLayer(layerName), "线");
                            if (!_rule.IsLengthInRange(len))
                            {
                                result.Details.Add(new EquipmentModel
                                {
                                    EquipmentType = lineType,
                                    Length = len,
                                    BlockOrEntityName = "Line",
                                    EntityId = id,
                                    IsAnomaly = true,
                                    AnomalyMessage = "长度超出合理范围"
                                });
                                result.Anomalies.Add(result.Details[result.Details.Count - 1]);
                            }
                            else
                                result.Details.Add(new EquipmentModel
                                {
                                    EquipmentType = lineType,
                                    Location = layerName,
                                    Quantity = 1,
                                    Length = len,
                                    BlockOrEntityName = "Line",
                                    EntityId = id
                                });
                        }
                        else if (ent is Polyline pl)
                        {
                            if (_rule.IsLengthLayer(layerName))
                            {
                                var len = pl.Length;
                                var plLenType = NormalizeEquipmentType(_rule.GetEquipmentTypeByLayer(layerName), "多段线");
                                if (!_rule.IsLengthInRange(len))
                                {
                                    result.Details.Add(new EquipmentModel
                                    {
                                        EquipmentType = plLenType,
                                        Length = len,
                                        BlockOrEntityName = "Polyline",
                                        EntityId = id,
                                        IsAnomaly = true,
                                        AnomalyMessage = "长度超出合理范围"
                                    });
                                    result.Anomalies.Add(result.Details[result.Details.Count - 1]);
                                }
                                else
                                    result.Details.Add(new EquipmentModel
                                    {
                                        EquipmentType = plLenType,
                                        Location = layerName,
                                        Quantity = 1,
                                        Length = len,
                                        BlockOrEntityName = "Polyline",
                                        EntityId = id
                                    });
                            }
                            if (_rule.IsAreaLayer(layerName) && pl.Closed)
                            {
                                var area = pl.Area;
                                var plAreaType = NormalizeEquipmentType(_rule.GetEquipmentTypeByLayer(layerName), "风管");
                                if (!_rule.IsAreaInRange(area))
                                {
                                    result.Details.Add(new EquipmentModel
                                    {
                                        EquipmentType = plAreaType,
                                        Area = area,
                                        BlockOrEntityName = "Polyline",
                                        EntityId = id,
                                        IsAnomaly = true,
                                        AnomalyMessage = "面积超出合理范围"
                                    });
                                    result.Anomalies.Add(result.Details[result.Details.Count - 1]);
                                }
                                else
                                    result.Details.Add(new EquipmentModel
                                    {
                                        EquipmentType = plAreaType,
                                        Location = layerName,
                                        Quantity = 1,
                                        Area = area,
                                        BlockOrEntityName = "Polyline",
                                        EntityId = id
                                    });
                            }
                        }
                    }
        }

        private EquipmentModel ProcessBlockReference(Transaction tr, BlockReference br, string layerName,
            Dictionary<string, int> blockNameCount,
            Dictionary<string, (ObjectId labelId, string number)> labelIndexByHandle,
            List<(double x, double y, ObjectId labelId, string number)> labelIndexByPosition,
            HashSet<ObjectId> usedByPosition)
        {
            var blockName = br.Name ?? "";
            // 设备名称取 LIST 块名、不取匿名：动态块优先从 DynamicBlockTableRecord 取真实块名，再回退到块定义名/反射
            var defName = GetDynamicBlockDefinitionName(tr, br) ?? GetBlockDefinitionName(tr, br.BlockId);
            var displayName = GetBlockReferenceDisplayName(br);
            var originalBlockName = ResolveBlockDisplayName(defName, displayName, blockName);

            // 设备名称不能为模型/图纸空间名，此类块参照不加入明细
            if (string.IsNullOrWhiteSpace(originalBlockName))
                return null;
            // 不统计自动编号功能插入的“编号块”
            if (string.Equals(originalBlockName, "编号块", StringComparison.Ordinal))
                return null;
            if (string.Equals(originalBlockName, PluginMaterialCodeBlockBlockName, StringComparison.Ordinal))
                return null;
            // 只统计块名包含 "NK-" 的块，其它块名直接忽略
            if (originalBlockName.IndexOf("NK-", StringComparison.OrdinalIgnoreCase) < 0)
                return null;

            var displayBlockName = NormalizeIdlerRollerConveyorDisplayName(originalBlockName);

            var type = _rule.GetEquipmentTypeByLayer(layerName);

            var tagToValue = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar != null && !string.IsNullOrEmpty(ar.Tag))
                    tagToValue[ar.Tag] = ar.TextString ?? "";
            }
            // 特性-自定义 常存在于动态块属性中，合并到同一字典供后续读取
            MergeDynamicBlockProperties(br, tagToValue);

            _rule.ParseBlockAttributes(blockName, tagToValue, out var model, out var location);
            if (string.IsNullOrEmpty(type)) type = "块-" + displayBlockName;

            // 设备名称列：优先块定义名，兼容 特性-块参照-其他-名称
            var eq = new EquipmentModel
            {
                EquipmentType = displayBlockName,
                Model = model,
                Location = location ?? "",
                Quantity = 1,
                BlockOrEntityName = displayBlockName,
                EntityId = br.ObjectId
            };

            // 有 NK：按“特性”提取——设备名称(其他-名称)，设备宽/设备长/驱动数(自定义)，坐标
            var ins = br.Position;
            eq.PositionX = ins.X;
            eq.PositionY = ins.Y;
            double? w, len;
            int? drive;
            // 设备宽：只按精确键名提取
            TryGetDoubleExact(tagToValue, out w, "设备宽", "宽", "WIDTH", "直径");

            // 设备长：
            // - 若设备名称包含“模组式网带移载机”，且同时存在「窄条尺寸」「网带尺寸」，则 设备长 = 465 + 窄条尺寸 + 网带尺寸
            // - 若同时存在「头部尺寸」「尾部尺寸」，则最终设备长 = 头部尺寸 + 尾部尺寸（若设备名含“轨道(含纠正器)”则 +830）
            // - 否则保持原样：精确 + 包含匹配（设备长 / 长 / length / LENGTH，例如“轨道长”“设备长度”等）
            double? narrowSize, beltSize;
            TryGetDoubleWithContains(tagToValue, out narrowSize, "窄条尺寸");
            TryGetDoubleWithContains(tagToValue, out beltSize, "网带尺寸");
            double? headSize, tailSize;
            TryGetDoubleWithContains(tagToValue, out headSize, "头部尺寸");
            TryGetDoubleWithContains(tagToValue, out tailSize, "尾部尺寸");
            TryGetDoubleWithContains(tagToValue, out len, "设备长", "长", "length", "LENGTH");
            var nameForLen = (displayBlockName ?? "").Replace(" ", "");
            var isModularTransferMachine = nameForLen.IndexOf("模组式网带移载机", StringComparison.Ordinal) >= 0;
            if (isModularTransferMachine && narrowSize.HasValue && beltSize.HasValue)
            {
                len = 465.0 + narrowSize.Value + beltSize.Value;
            }
            else if (headSize.HasValue && tailSize.HasValue && nameForLen.IndexOf("单原纸小车轨道", StringComparison.Ordinal) >= 0)
            {
                len = headSize.Value + tailSize.Value + 1600.0;
            }
            else if (headSize.HasValue && tailSize.HasValue)
            {
                len = headSize.Value + tailSize.Value;
                var hitTrackCorrector =
                    nameForLen.IndexOf("轨道(含纠正器)", StringComparison.Ordinal) >= 0 ||
                    nameForLen.IndexOf("轨道（含纠正器）", StringComparison.Ordinal) >= 0 ||
                    (nameForLen.IndexOf("轨道", StringComparison.Ordinal) >= 0 && nameForLen.IndexOf("纠正器", StringComparison.Ordinal) >= 0);
                if (hitTrackCorrector)
                    len += 830.0;
            }
            TryGetInt(tagToValue, out drive, "驱动数", "驱动", "DRIVE");
            eq.EquipmentWidth = w;
            eq.EquipmentLength = len;
            eq.DriveCount = drive;
            TryGetString(tagToValue, out var driveText, "驱动数", "驱动", "DRIVE");
            // 驱动数文本仅保留「左驱」「右驱」「双驱」「单驱」关键字之一；无关键字则视为无驱动数
            eq.DriveCountText = NormalizeDriveText(driveText, drive);
            var dbEarly = Application.DocumentManager.MdiActiveDocument?.Database;
            if (dbEarly != null && TryGetParamBlockFromXData(tr, dbEarly, br, out var xdataParamEarly))
                eq.ParamBlockId = xdataParamEarly;
            MergeParamBlockPcfgIntoTagToValue(tr, dbEarly, br, eq, tagToValue);
            _rule.FillCustomDynamicColumns(eq, tagToValue);

            // 异常：缺失必要属性（若规则要求型号/位置则检查）
            var hasRequiredAttr = true;
            if (tagToValue.Count == 0 && (originalBlockName.IndexOf("皮带", StringComparison.OrdinalIgnoreCase) >= 0 ||
                originalBlockName.IndexOf("提升", StringComparison.OrdinalIgnoreCase) >= 0))
                hasRequiredAttr = false;
            if (!hasRequiredAttr)
            {
                eq.IsAnomaly = true;
                eq.AnomalyMessage = "缺失块属性";
            }

            // 重复块名计数（按原始块名统计，动态块多实例归为同一类）
            if (!blockNameCount.ContainsKey(originalBlockName)) blockNameCount[originalBlockName] = 0;
            blockNameCount[originalBlockName]++;

            // 若图纸中存在上次保存的编号块，恢复 LabelBlockId 与 DeviceNumber，便于确认编号时继续修改
            // 优先从设备块 XData 读取 LABEL_HANDLE（“反过来”存储）；无则按编号块 EQUIP_HANDLE 索引；再按插入点最近邻兜底
            var db = Application.DocumentManager.MdiActiveDocument?.Database;
            if (db != null && TryGetLabelBlockFromXData(tr, db, br, out var xdataLabelId, out var xdataNumber))
            {
                eq.LabelBlockId = xdataLabelId;
                if (!string.IsNullOrEmpty(xdataNumber)) eq.DeviceNumber = xdataNumber;
            }
            if (db != null && eq.ParamBlockId == null && TryGetParamBlockFromXData(tr, db, br, out var xdataParamId))
                eq.ParamBlockId = xdataParamId;
            if (labelIndexByHandle != null && eq.LabelBlockId == null)
            {
                var handleStr = GetEntityHandleString(tr, br.ObjectId);
                if (!string.IsNullOrEmpty(handleStr) && labelIndexByHandle.TryGetValue(handleStr, out var pair))
                {
                    eq.LabelBlockId = pair.labelId;
                    eq.DeviceNumber = string.IsNullOrEmpty(pair.number) ? eq.DeviceNumber : pair.number;
                }
            }
            const double positionTolerance = 1.0;
            if (eq.LabelBlockId == null && labelIndexByPosition != null && labelIndexByPosition.Count > 0 &&
                usedByPosition != null && eq.PositionX.HasValue && eq.PositionY.HasValue)
            {
                double bestDist = positionTolerance + 1;
                (ObjectId labelId, string number)? best = null;
                foreach (var item in labelIndexByPosition)
                {
                    if (usedByPosition.Contains(item.labelId)) continue;
                    var dx = eq.PositionX.Value - item.x;
                    var dy = eq.PositionY.Value - item.y;
                    var dist = Math.Sqrt(dx * dx + dy * dy);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = (item.labelId, item.number);
                    }
                }
                if (best.HasValue)
                {
                    eq.LabelBlockId = best.Value.labelId;
                    eq.DeviceNumber = string.IsNullOrEmpty(best.Value.number) ? eq.DeviceNumber : best.Value.number;
                    usedByPosition.Add(best.Value.labelId);
                }
            }

            TryFillDeviceNumberFromParamPno(tr, eq);
            TryFillDeviceNumberFromEquipmentPno(tr, eq);
            TryFillMaterialInfoFromEquipmentAttributes(tr, eq);

            return eq;
        }

        /// <summary>
        /// 设备名称取 LIST 块名、不取匿名。获取块参照的“块名”（如 NK-模组式网带输送机双幅），
        /// 而非“匿名”（*U59）。与 LIST 命令输出中的“块名”一致，与特性-块参照-其他-名称一致。
        /// 方案A：仅尝试已知“块名”候选属性，避免误取图层/样式等（如 颜色_5）。
        /// </summary>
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
                catch
                {
                    // 忽略单属性异常，继续尝试下一个
                }
            }
            return null;
        }

        /// <summary>
        /// 动态块真实块名：从 BlockReference.DynamicBlockTableRecord 取块定义名（如 NK-模组式网带输送机双幅），
        /// 与 LIST 中的“块名”一致；若取不到或非动态块则返回 null。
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

        /// <summary>
        /// 从块定义（BlockTableRecord）获取块名，避免使用到模型/图纸空间名
        /// </summary>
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

        /// <summary>
        /// 块参照是否为插件「编号块」或兼容旧版「物料编码块」「参数块」参照。
        /// </summary>
        private static bool IsParamBlockReference(Transaction tr, BlockReference br)
        {
            if (tr == null || br == null || br.IsErased) return false;
            var name = GetDynamicBlockDefinitionName(tr, br) ?? GetBlockDefinitionName(tr, br.BlockId);
            return string.Equals(name, PluginNumberLabelBlockName, StringComparison.Ordinal)
                || string.Equals(name, PluginMaterialCodeBlockBlockName, StringComparison.Ordinal)
                || string.Equals(name, LegacyPluginParamBlockBlockName, StringComparison.Ordinal);
        }

        /// <summary>
        /// 是否为容器块名（模型空间、图纸空间等），此类名称不应用作设备名称
        /// </summary>
        private static bool IsContainerBlockName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            var n = name.Trim();
            return string.Equals(n, BlockTableRecord.ModelSpace, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, BlockTableRecord.PaperSpace, StringComparison.OrdinalIgnoreCase)
                || (n.StartsWith("*", StringComparison.Ordinal) && n.IndexOf("Model_Space", StringComparison.OrdinalIgnoreCase) >= 0)
                || (n.StartsWith("*", StringComparison.Ordinal) && n.IndexOf("Paper_Space", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// 是否为匿名块名（动态块等，如 *U47、*U1），此类名称在设备名称列优先用“其他-名称”替代
        /// </summary>
        private static bool IsAnonymousBlockName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var n = name.Trim();
            return n.StartsWith("*U", StringComparison.OrdinalIgnoreCase) && n.Length > 2
                && n.Substring(2).All(c => char.IsDigit(c));
        }

        /// <summary>
        /// 解析设备名称：优先块定义名；若为匿名块名（*Uxx）则优先用“其他-名称”（displayName）
        /// </summary>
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

        /// <summary>
        /// 无动力滚筒输送机/无动力滚筒手推车：块名若以单排/双排/三排结尾则去掉该后缀（并去掉末尾多余 _、-），便于明细合并与展示。
        /// </summary>
        private static string NormalizeIdlerRollerConveyorDisplayName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var hitRollerConveyor = name.IndexOf("无动力滚筒输送机", StringComparison.Ordinal) >= 0;
            var hitRollerHandcart = name.IndexOf("无动力滚筒手推车", StringComparison.Ordinal) >= 0;
            if (!hitRollerConveyor && !hitRollerHandcart) return name;
            foreach (var suffix in new[] { "单排", "双排", "三排" })
            {
                if (!name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                var trimmed = name.Substring(0, name.Length - suffix.Length).TrimEnd('_', '-');
                return trimmed;
            }
            return name;
        }

        /// <summary>
        /// 若类型名为容器块名则退回 fallback，避免设备名称列显示 *Model_Space 等
        /// </summary>
        private static string NormalizeEquipmentType(string typeByLayer, string fallback)
        {
            if (string.IsNullOrWhiteSpace(typeByLayer)) return fallback ?? "";
            if (IsContainerBlockName(typeByLayer)) return fallback ?? "";
            return typeByLayer.Trim();
        }

        /// <summary>
        /// 将块参照的“动态块属性”（特性-自定义）合并到 tagToValue，便于与块属性统一读取
        /// </summary>
        private static void MergeDynamicBlockProperties(BlockReference br, Dictionary<string, string> tagToValue)
        {
            GstarDynamicBlockPropertyHelper.MergeInto(br, tagToValue);
        }

        /// <summary>
        /// 仅按精确键名提取 double，用于设备宽等场景。
        /// </summary>
        private static void TryGetDoubleExact(Dictionary<string, string> tagToValue, out double? value, params string[] keys)
        {
            value = null;
            if (tagToValue == null || tagToValue.Count == 0 || keys == null || keys.Length == 0) return;

            foreach (var k in keys)
            {
                if (tagToValue.TryGetValue(k, out var s) && !string.IsNullOrWhiteSpace(s) &&
                    double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                {
                    value = v;
                    return;
                }
            }
        }

        /// <summary>
        /// 先按精确键名提取，若未命中再按“键名包含关键字”（不区分大小写）提取 double，用于设备长等场景。
        /// </summary>
        private static void TryGetDoubleWithContains(Dictionary<string, string> tagToValue, out double? value, params string[] keys)
        {
            value = null;
            if (tagToValue == null || tagToValue.Count == 0 || keys == null || keys.Length == 0) return;

            // 1）先按原有逻辑：精确匹配指定键名
            foreach (var k in keys)
            {
                if (tagToValue.TryGetValue(k, out var s) && !string.IsNullOrWhiteSpace(s) &&
                    double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                {
                    value = v;
                    return;
                }
            }

            // 2）若精确匹配未命中，再按“键名包含关键字”的方式模糊匹配（不区分大小写）
            var kwList = keys
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.ToLowerInvariant())
                .ToArray();
            if (kwList.Length == 0) return;

            foreach (var kv in tagToValue)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                var keyLower = kv.Key.ToLowerInvariant();
                if (!kwList.Any(kw => keyLower.Contains(kw))) continue;

                var s = kv.Value;
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (double.TryParse(s.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                {
                    value = v;
                    return;
                }
            }
        }

        private static void TryGetInt(Dictionary<string, string> tagToValue, out int? value, params string[] keys)
        {
            value = null;
            foreach (var k in keys)
            {
                if (tagToValue.TryGetValue(k, out var s) && !string.IsNullOrWhiteSpace(s) &&
                    int.TryParse(s.Trim(), out var v))
                {
                    value = v;
                    return;
                }
            }
        }

        private static void TryGetString(Dictionary<string, string> tagToValue, out string value, params string[] keys)
        {
            value = null;
            foreach (var k in keys)
            {
                if (tagToValue.TryGetValue(k, out var s) && !string.IsNullOrWhiteSpace(s))
                {
                    value = s.Trim();
                    return;
                }
            }
        }

        /// <summary>
        /// 规范化驱动数显示文本：只保留「左驱」「右驱」「双驱」「单驱」四种关键字之一；
        /// 若原始文本中不包含任何关键字，则返回 null（视为无驱动数，不显示）。
        /// </summary>
        private static string NormalizeDriveText(string rawText, int? driveCount)
        {
            if (string.IsNullOrWhiteSpace(rawText))
                return null;

            var s = rawText.Trim();
            var keys = new[] { "左驱", "右驱", "双驱", "单驱" };
            foreach (var k in keys)
            {
                if (s.IndexOf(k, StringComparison.Ordinal) >= 0)
                    return k;
            }

            // 无关键字时，一律当作空
            return null;
        }

        private static void BuildSummary(StatisticsResult result)
        {
            var byType = result.Details
                .Where(x => !x.IsAnomaly || x.Length.HasValue || x.Area.HasValue)
                .GroupBy(x => new
                {
                    EquipmentType = x.EquipmentType ?? "",
                    Model = x.Model ?? "",
                    EquipmentWidth = x.EquipmentWidth,
                    EquipmentLength = x.EquipmentLength,
                    DriveKey = !string.IsNullOrWhiteSpace(x.DriveCountText) ? x.DriveCountText.Trim() : (x.DriveCount.HasValue ? x.DriveCount.Value.ToString() : "")
                })
                .Select(g => new SummaryByType
                {
                    EquipmentType = g.Key.EquipmentType,
                    Model = g.Key.Model,
                    EquipmentWidth = g.Key.EquipmentWidth,
                    EquipmentLength = g.Key.EquipmentLength,
                    DriveCountText = g.Key.DriveKey,
                    Count = g.Sum(x => x.Quantity),
                    TotalLength = g.Sum(x =>
                    {
                        if (x.Length.HasValue) return x.Length.Value;
                        if (x.EquipmentLength.HasValue && x.Quantity > 0)
                            return x.EquipmentLength.Value * x.Quantity;
                        return 0;
                    }),
                    TotalArea = g.Sum(x => x.Area ?? 0)
                }).ToList();
            result.SummaryByType = byType;

            var byLoc = result.Details
                .Where(x => !string.IsNullOrEmpty(x.Location) && (!x.IsAnomaly || x.Length.HasValue || x.Area.HasValue))
                .GroupBy(x => x.Location)
                .Select(g => new SummaryByLocation
                {
                    Location = g.Key,
                    Count = g.Sum(x => x.Quantity),
                    TotalLength = g.Sum(x => x.Length ?? 0),
                    TotalArea = g.Sum(x => x.Area ?? 0)
                }).ToList();
            result.SummaryByLocation = byLoc;
        }

        /// <summary>
        /// 在 CAD 中高亮异常实体（浩辰 API：将实体加入选择集或设置高亮显示）
        /// </summary>
        public static void HighlightAnomalies(StatisticsResult result)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null || result?.Anomalies == null || result.Anomalies.Count == 0) return;

            var ids = new ObjectIdCollection();
            foreach (var a in result.Anomalies)
            {
                if (a.EntityId is ObjectId oid && !oid.IsNull)
                    ids.Add(oid);
            }
            if (ids.Count == 0) return;

            try
            {
                var ed = doc.Editor;
                // 浩辰 API 的 SetImpliedSelection 需要 ObjectId[]，将 ObjectIdCollection 转为数组
                var idArray = new ObjectId[ids.Count];
                ids.CopyTo(idArray, 0);
                ed.SetImpliedSelection(idArray);
                ed.WriteMessage("\n已选中 {0} 个异常图元，可在图中查看。\n", ids.Count);
            }
            catch (System.Exception ex)
            {
                Application.ShowAlertDialog("高亮异常图元时出错：" + ex.Message);
            }
        }

        /// <summary>
        /// 若图中不存在「编号块」定义则创建：仅含红色编号属性（Tag=PNO）与隐藏 EQUIP_HANDLE，无外框圆。
        /// </summary>
        public static void EnsureNumberBlockExists(string blockName = "编号块")
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) throw new InvalidOperationException("当前没有打开的图纸。");
            var db = doc.Database;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                if (bt.Has(blockName))
                {
                    // 已有定义：检查是否含 EQUIP_HANDLE，若无则升级块定义，便于后续插入的编号块能持久关联设备
                    var btrExisting = (BlockTableRecord)tr.GetObject(bt[blockName], OpenMode.ForRead);
                    var hasEquipHandle = false;
                    foreach (ObjectId eid in btrExisting)
                    {
                        var ad = tr.GetObject(eid, OpenMode.ForRead) as AttributeDefinition;
                        if (ad != null && string.Equals((ad.Tag ?? "").Trim(), "EQUIP_HANDLE", StringComparison.OrdinalIgnoreCase))
                        {
                            hasEquipHandle = true;
                            break;
                        }
                    }
                    if (!hasEquipHandle)
                    {
                        btrExisting.UpgradeOpen();
                        var attDefEquipHandle = new AttributeDefinition
                        {
                            Position = new Point3d(0, 0, 0),
                            Tag = "EQUIP_HANDLE",
                            Prompt = "",
                            TextString = ""
                        };
                        try
                        {
                            var invisibleProp = attDefEquipHandle.GetType().GetProperty("Invisible");
                            if (invisibleProp != null && invisibleProp.PropertyType == typeof(bool))
                                invisibleProp.SetValue(attDefEquipHandle, true, null);
                        }
                        catch { }
                        btrExisting.AppendEntity(attDefEquipHandle);
                        tr.AddNewlyCreatedDBObject(attDefEquipHandle, true);
                    }
                    tr.Commit();
                    return;
                }

                bt.UpgradeOpen();
                var btr = new BlockTableRecord
                {
                    Name = blockName,
                    Origin = new Point3d(0, 0, 0)
                };

                var attDef = new AttributeDefinition
                {
                    Position = new Point3d(0, 0, 0),
                    Height = 500,
                    Tag = NumberLabelPnoAttributeTag,
                    Prompt = "请输入设备编号",
                    TextString = ""
                };
                try { attDef.ColorIndex = 1; }
                catch { }
                try { attDef.WidthFactor = 0.7; }
                catch { }
                try
                {
                    var justifyProp = attDef.GetType().GetProperty("Justify");
                    if (justifyProp != null)
                    {
                        var middleCenter = Enum.Parse(justifyProp.PropertyType, "MiddleCenter");
                        if (middleCenter != null) justifyProp.SetValue(attDef, middleCenter, null);
                    }
                }
                catch { }
                btr.AppendEntity(attDef);
                tr.AddNewlyCreatedDBObject(attDef, true);

                // 隐藏属性：存储对应设备块的 Handle，便于下次打开图纸时恢复编号块关联
                var attDefHandle = new AttributeDefinition
                {
                    Position = new Point3d(0, 0, 0),
                    Tag = "EQUIP_HANDLE",
                    Prompt = "",
                    TextString = ""
                };
                try
                {
                    var invisibleProp = attDefHandle.GetType().GetProperty("Invisible");
                    if (invisibleProp != null && invisibleProp.PropertyType == typeof(bool))
                        invisibleProp.SetValue(attDefHandle, true, null);
                }
                catch { }
                btr.AppendEntity(attDefHandle);
                tr.AddNewlyCreatedDBObject(attDefHandle, true);

                bt.Add(btr);
                tr.AddNewlyCreatedDBObject(btr, true);
                tr.Commit();
            }
        }

        /// <summary>
        /// 在当前图模型空间按 NK 明细位置批量插入编号块，并回写每条的 LabelBlockId。
        /// 插入前会确保块定义存在（无则自动创建）；插入后由调用方将编号（A01、A02…）写入块属性。
        /// </summary>
        /// <param name="nkDetails">设备名称含 NK 的明细（需有 PositionX、PositionY）</param>
        /// <param name="labelBlockName">块名，默认 编号块</param>
        /// <returns>成功插入数量</returns>
        public static int InsertDeviceLabelBlocks(List<EquipmentModel> nkDetails, string labelBlockName = "编号块")
        {
            if (nkDetails == null || nkDetails.Count == 0) return 0;
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) throw new InvalidOperationException("当前没有打开的图纸。");
            var db = doc.Database;

            EnsureNumberBlockExists(labelBlockName);

            int inserted = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                if (!bt.Has(labelBlockName))
                {
                    tr.Commit();
                    throw new InvalidOperationException("图中未找到块定义：" + labelBlockName + "。");
                }
                var labelBlockId = bt[labelBlockName];
                var btrDef = (BlockTableRecord)tr.GetObject(labelBlockId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                EnsureRegAppRegistered(tr, db);
                foreach (var d in nkDetails)
                {
                    if (!d.PositionX.HasValue || !d.PositionY.HasValue) continue;
                    var pos = new Point3d(d.PositionX.Value, d.PositionY.Value, 0);
                    var br = new BlockReference(pos, labelBlockId);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    AppendAttributeReferencesFromBlock(tr, btrDef, br);
                    d.LabelBlockId = br.ObjectId;
                    var equipHandleStr = GetEntityHandleString(tr, d.EntityId);
                    if (!string.IsNullOrEmpty(equipHandleStr))
                        SetLabelBlockAttributeValue(tr, br, "EQUIP_HANDLE", equipHandleStr);
                    var labelHandleStr = GetEntityHandleString(tr, br.ObjectId);
                    if (!string.IsNullOrEmpty(labelHandleStr))
                    {
                        string existingParamHandleStr = null;
                        if (d.EntityId is ObjectId eid && !eid.IsNull)
                        {
                            var equipEnt = tr.GetObject(eid, OpenMode.ForRead) as Entity;
                            if (equipEnt != null && TryGetParamBlockFromXData(tr, db, equipEnt, out var existingParamId) &&
                                !existingParamId.IsNull)
                                existingParamHandleStr = GetEntityHandleString(tr, existingParamId);
                        }
                        if (!string.IsNullOrEmpty(existingParamHandleStr))
                            SetEquipmentBlockXDataMerged(tr, d.EntityId, labelHandleStr, existingParamHandleStr);
                        else
                            SetEquipmentBlockXData(tr, d.EntityId, labelHandleStr);
                    }
                    inserted++;
                }
                tr.Commit();
            }
            return inserted;
        }

        /// <summary>
        /// 参数块「设备名称」行：与明细设备块名一致（保留 NK- 等前缀，不做剥离）。
        /// </summary>
        private static string GetParamBlockDisplayNameForEquipment(EquipmentModel d)
        {
            return (d?.EquipmentType ?? d?.BlockOrEntityName ?? "").Trim();
        }

        /// <summary>表格编号 → 参数块 PNO 显示值（空则返回空字符串）。</summary>
        private static string FormatPnoForParamBlock(string deviceNumber)
        {
            var s = (deviceNumber ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return "";
            if (!s.StartsWith("NO.", StringComparison.OrdinalIgnoreCase))
                s = "NO." + s;
            return s;
        }

        /// <summary>
        /// 读取块参照上指定 Tag 的属性文字（只读）。
        /// </summary>
        private static string GetBlockAttributeText(Transaction tr, BlockReference br, string tag)
        {
            if (tr == null || br == null || string.IsNullOrEmpty(tag)) return null;
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null) continue;
                if (!string.Equals(ar.Tag ?? "", tag, StringComparison.OrdinalIgnoreCase)) continue;
                return (ar.TextString ?? "").Trim();
            }
            return null;
        }

        /// <summary>读取编号块上可见编号文字：优先 PNO，兼容旧版 01/编号。</summary>
        private static string GetNumberLabelBlockVisibleNumberText(Transaction tr, BlockReference br)
        {
            if (tr == null || br == null) return null;
            string pno = null, legacy = null;
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null) continue;
                var tag = (ar.Tag ?? "").Trim();
                var val = (ar.TextString ?? "").Trim();
                if (string.Equals(tag, NumberLabelPnoAttributeTag, StringComparison.OrdinalIgnoreCase))
                    pno = val;
                else if (string.Equals(tag, "01", StringComparison.Ordinal) ||
                         string.Equals(tag, "编号", StringComparison.OrdinalIgnoreCase))
                    legacy = legacy ?? val;
            }
            if (!string.IsNullOrEmpty(pno)) return pno;
            if (!string.IsNullOrEmpty(legacy)) return legacy;
            return null;
        }

        /// <summary>写入编号块可见编号：参照上存在 PNO 则写 PNO，否则写旧版 01；均无则按 PNO 尝试写入。</summary>
        private static void SetNumberLabelBlockVisibleNumber(Transaction tr, BlockReference br, string labelText)
        {
            if (tr == null || br == null) return;
            var val = labelText ?? "";
            var usePno = false;
            var useLegacy = false;
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null) continue;
                var tag = (ar.Tag ?? "").Trim();
                if (string.Equals(tag, NumberLabelPnoAttributeTag, StringComparison.OrdinalIgnoreCase))
                    usePno = true;
                else if (string.Equals(tag, "01", StringComparison.Ordinal))
                    useLegacy = true;
            }
            if (usePno)
                SetLabelBlockAttributeValue(tr, br, NumberLabelPnoAttributeTag, val);
            else if (useLegacy)
                SetLabelBlockAttributeValue(tr, br, "01", val);
            else
                SetLabelBlockAttributeValue(tr, br, NumberLabelPnoAttributeTag, val);
        }

        /// <summary>编号写回事务提交后，在设备块上同步属性 PNO（NO.xxx），必要时自动补 ATTDEF。</summary>
        private static void ApplyDeviceNumberToEquipmentPnoAttribute(EquipmentModel d)
        {
            if (d == null) return;
            if (!(d.EntityId is ObjectId eid) || eid.IsNull) return;
            var txt = FormatPnoForParamBlock(d.DeviceNumber ?? "");
            if (string.IsNullOrEmpty(txt)) return;
            TryEnsureAndSetEquipmentBlockAttribute(eid, NumberLabelPnoAttributeTag, txt, "NO", out _);
        }

        private static void TryAssignDeviceNumberFromRawIfEmpty(EquipmentModel eq, string rawText)
        {
            if (eq == null || string.IsNullOrEmpty(rawText)) return;
            var dn = rawText.Trim();
            if (dn.StartsWith("NO.", StringComparison.OrdinalIgnoreCase))
                dn = dn.Substring(3).Trim();
            if (string.IsNullOrEmpty(eq.DeviceNumber))
                eq.DeviceNumber = dn;
        }

        /// <summary>将参数块/旧物料编码块上的 PCFG/物料/备注信息合并到字典，并回填模型。</summary>
        private static void MergeParamBlockPcfgIntoTagToValue(Transaction tr, Database db, BlockReference equipBr, EquipmentModel eq, Dictionary<string, string> tagToValue)
        {
            if (tr == null || equipBr == null || tagToValue == null) return;
            ObjectId pid = ObjectId.Null;
            if (eq != null && eq.ParamBlockId is ObjectId mem && !mem.IsNull)
                pid = mem;
            else if (db != null && TryGetParamBlockFromXData(tr, db, equipBr, out var fromX) && !fromX.IsNull)
                pid = fromX;

            // 未写 XData / 旧图：与插入物料编码块相同的 EQUIP_HANDLE、插入点逻辑查找参照，才能把 PCFG 读回表格
            if (pid.IsNull && db != null && eq != null &&
                (eq.PositionX.HasValue && eq.PositionY.HasValue || eq.EntityId is ObjectId e0 && !e0.IsNull))
            {
                var candidates = CollectParamBlockCandidatesForEquipment(tr, db, eq);
                if (candidates.Count > 0)
                {
                    pid = PickKeeperParamBlockId(tr, candidates, eq);
                }
            }

            if (pid.IsNull) return;
            var pbr = tr.GetObject(pid, OpenMode.ForRead) as BlockReference;
            if (pbr == null || !IsParamBlockReference(tr, pbr)) return;
            if (eq != null)
                eq.ParamBlockId = pid;
            foreach (ObjectId aid in pbr.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                if (ar == null) continue;
                var t = (ar.Tag ?? "").Trim();
                if (string.Equals(t, "PCFG1", StringComparison.OrdinalIgnoreCase))
                    tagToValue["PCFG1"] = ar.TextString ?? "";
                else if (string.Equals(t, "PCFG2", StringComparison.OrdinalIgnoreCase))
                    tagToValue["PCFG2"] = ar.TextString ?? "";
                else if (string.Equals(t, "PRMK", StringComparison.OrdinalIgnoreCase))
                {
                    var rmk = (ar.TextString ?? "").Trim();
                    tagToValue["PRMK"] = ar.TextString ?? "";
                    if (eq != null)
                        eq.Remark = rmk;
                }
                else if (string.Equals(t, MaterialCodeAttributeTag, StringComparison.OrdinalIgnoreCase))
                {
                    var raw = ar.TextString ?? "";
                    tagToValue[MaterialCodeAttributeTag] = raw;
                    if (eq != null && string.IsNullOrWhiteSpace(eq.MaterialCode))
                        eq.MaterialCode = raw.Trim();
                }
                else if (string.Equals(t, MaterialNameAttributeTag, StringComparison.OrdinalIgnoreCase))
                {
                    var raw = ar.TextString ?? "";
                    tagToValue[MaterialNameAttributeTag] = raw;
                    if (eq != null && string.IsNullOrWhiteSpace(eq.MaterialName))
                        eq.MaterialName = raw.Trim();
                }
                else if (string.Equals(t, MaterialSpecAttributeTag, StringComparison.OrdinalIgnoreCase))
                {
                    var raw = ar.TextString ?? "";
                    tagToValue[MaterialSpecAttributeTag] = raw;
                    if (eq != null && string.IsNullOrWhiteSpace(eq.MaterialSpecification))
                        eq.MaterialSpecification = raw.Trim();
                }
            }
        }

        /// <summary>从编号块属性 PNO（新）/01（旧）或旧物料牌 PNO 恢复 DeviceNumber（块上可为 NO.xxx，模型中存不带 NO. 前缀）。</summary>
        private static void TryFillDeviceNumberFromParamPno(Transaction tr, EquipmentModel eq)
        {
            if (eq == null || tr == null) return;
            if (!(eq.ParamBlockId is ObjectId pid) || pid.IsNull) return;
            var pb = tr.GetObject(pid, OpenMode.ForRead) as BlockReference;
            if (pb == null) return;
            var defName = GetDynamicBlockDefinitionName(tr, pb) ?? GetBlockDefinitionName(tr, pb.BlockId);
            if (string.Equals(defName, PluginNumberLabelBlockName, StringComparison.Ordinal))
            {
                var vis = GetNumberLabelBlockVisibleNumberText(tr, pb);
                if (!string.IsNullOrEmpty(vis))
                    TryAssignDeviceNumberFromRawIfEmpty(eq, vis);
                return;
            }
            var t01 = GetBlockAttributeText(tr, pb, "01");
            if (!string.IsNullOrEmpty(t01))
            {
                TryAssignDeviceNumberFromRawIfEmpty(eq, t01);
                return;
            }
            var pno = GetBlockAttributeText(tr, pb, "PNO");
            if (string.IsNullOrEmpty(pno)) return;
            TryAssignDeviceNumberFromRawIfEmpty(eq, pno);
        }

        private static void TryFillDeviceNumberFromEquipmentPno(Transaction tr, EquipmentModel eq)
        {
            if (eq == null || tr == null) return;
            if (!(eq.EntityId is ObjectId eid) || eid.IsNull) return;
            var br = tr.GetObject(eid, OpenMode.ForRead) as BlockReference;
            if (br == null) return;
            var fromCn = GetBlockAttributeText(tr, br, EquipmentDetailAttributeSync.DeviceNumberTag);
            if (!string.IsNullOrEmpty(fromCn))
            {
                TryAssignDeviceNumberFromRawIfEmpty(eq, fromCn);
                return;
            }
            var raw = GetBlockAttributeText(tr, br, NumberLabelPnoAttributeTag);
            if (string.IsNullOrEmpty(raw)) return;
            TryAssignDeviceNumberFromRawIfEmpty(eq, raw);
        }

        private static void TryFillMaterialInfoFromEquipmentAttributes(Transaction tr, EquipmentModel eq)
        {
            if (eq == null || tr == null) return;
            if (!(eq.EntityId is ObjectId eid) || eid.IsNull) return;
            var br = tr.GetObject(eid, OpenMode.ForRead) as BlockReference;
            if (br == null) return;

            if (string.IsNullOrWhiteSpace(eq.MaterialCode))
            {
                var fromCn = GetBlockAttributeText(tr, br, EquipmentDetailAttributeSync.MaterialCodeTag);
                var fromLegacy = GetBlockAttributeText(tr, br, MaterialCodeAttributeTag);
                eq.MaterialCode = (fromCn ?? fromLegacy ?? "").Trim();
            }
            if (string.IsNullOrWhiteSpace(eq.MaterialName))
                eq.MaterialName = (GetBlockAttributeText(tr, br, MaterialNameAttributeTag) ?? "").Trim();
            if (string.IsNullOrWhiteSpace(eq.MaterialSpecification))
                eq.MaterialSpecification = (GetBlockAttributeText(tr, br, MaterialSpecAttributeTag) ?? "").Trim();
        }

        /// <summary>
        /// 收集与当前设备可能关联的物料编码块参照：内存 ParamBlockId、EQUIP_HANDLE、理论插入点容差（与设备块包围盒中心一致）。
        /// </summary>
        private static HashSet<ObjectId> CollectParamBlockCandidatesForEquipment(Transaction tr, Database db, EquipmentModel d)
        {
            var ids = new HashSet<ObjectId>();
            if (tr == null || db == null || d == null) return ids;

            if (d.ParamBlockId is ObjectId memPid && !memPid.IsNull)
                ids.Add(memPid);

            string equipHNorm = null;
            if (d.EntityId is ObjectId eid && !eid.IsNull)
            {
                var hs = GetEntityHandleString(tr, eid);
                if (!string.IsNullOrEmpty(hs))
                    equipHNorm = hs.Trim().ToUpperInvariant();
            }

            Point3d? centerIns = null;
            Point3d? labelIns = null;
            if (d.PositionX.HasValue && d.PositionY.HasValue)
            {
                centerIns = GetExpectedParamBlockPlacementPoint(tr, d);
                labelIns = GetNumberLabelBlockPlacementPoint(tr, d);
            }

            var tol = ParamBlockErasePositionTolerance;
            var tolSq = tol * tol;

            if (string.IsNullOrEmpty(equipHNorm) && !centerIns.HasValue)
                return ids;

            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
            foreach (ObjectId entId in ms)
            {
                Entity ent;
                try
                {
                    ent = tr.GetObject(entId, OpenMode.ForRead, false) as Entity;
                }
                catch
                {
                    continue;
                }
                var br = ent as BlockReference;
                if (br == null || br.IsErased) continue;
                if (!IsParamBlockReference(tr, br)) continue;

                var matchHandle = false;
                if (!string.IsNullOrEmpty(equipHNorm))
                {
                    var ph = GetBlockAttributeText(tr, br, "EQUIP_HANDLE");
                    if (!string.IsNullOrEmpty(ph) &&
                        string.Equals(ph.Trim().ToUpperInvariant(), equipHNorm, StringComparison.Ordinal))
                        matchHandle = true;
                }

                var matchPos = false;
                if (centerIns.HasValue && labelIns.HasValue)
                {
                    var pos = br.Position;
                    var dx = pos.X - centerIns.Value.X;
                    var dy = pos.Y - centerIns.Value.Y;
                    var atCenter = dx * dx + dy * dy <= tolSq;
                    dx = pos.X - labelIns.Value.X;
                    dy = pos.Y - labelIns.Value.Y;
                    var atLabel = dx * dx + dy * dy <= tolSq;
                    matchPos = atCenter || atLabel;
                }

                if (matchHandle || matchPos)
                    ids.Add(br.ObjectId);
            }

            return ids;
        }

        /// <summary>
        /// 物料编码块插入点：设备块包围盒几何中心（WCS）；无法取得时回退为块参照插入点。
        /// 块定义为以中心为原点，故 Position 落在设备中心即整牌居中对齐设备。
        /// </summary>
        private static Point3d GetExpectedParamBlockPlacementPoint(Transaction tr, EquipmentModel d)
        {
            if (tr != null && d != null && d.EntityId is ObjectId eid && !eid.IsNull)
            {
                try
                {
                    var ent = tr.GetObject(eid, OpenMode.ForRead, false) as Entity;
                    if (ent != null && !ent.IsErased)
                    {
                        var ext = ent.GeometricExtents;
                        return new Point3d(
                            (ext.MinPoint.X + ext.MaxPoint.X) * 0.5,
                            (ext.MinPoint.Y + ext.MaxPoint.Y) * 0.5,
                            (ext.MinPoint.Z + ext.MaxPoint.Z) * 0.5);
                    }
                }
                catch
                {
                    // GeometricExtents 可能对部分图元无效
                }
            }
            return GetParamBlockInsertPoint(d?.PositionX ?? 0, d?.PositionY ?? 0);
        }

        /// <summary>
        /// 编号块插入点：相对设备包围盒中心沿 +Y 抬高，使纯文字编号位于设备块及 PCFG 上方。
        /// </summary>
        private static Point3d GetNumberLabelBlockPlacementPoint(Transaction tr, EquipmentModel d)
        {
            var c = GetExpectedParamBlockPlacementPoint(tr, d);
            var dy = NumberLabelBlockOffsetAboveCenter;
            return new Point3d(c.X, c.Y + dy, c.Z);
        }

        /// <summary>回退用：块参照插入点 <paramref name="px"/>,<paramref name="py"/>。</summary>
        private static Point3d GetParamBlockInsertPoint(double px, double py)
        {
            return new Point3d(px, py, 0);
        }

        /// <summary>
        /// 在候选中选一保留：优先明细中的 ParamBlockId；否则取与「设备中心 / 编号块理论插入点」距离最小者。
        /// </summary>
        private static ObjectId PickKeeperParamBlockId(Transaction tr, HashSet<ObjectId> candidates, EquipmentModel d)
        {
            if (candidates == null || candidates.Count == 0) return ObjectId.Null;

            if (d.ParamBlockId is ObjectId memId && !memId.IsNull && candidates.Contains(memId))
            {
                try
                {
                    var obj = tr.GetObject(memId, OpenMode.ForRead, false);
                    if (obj is BlockReference br && !br.IsErased && IsParamBlockReference(tr, br))
                        return memId;
                }
                catch { }
            }

            var centerIns = GetExpectedParamBlockPlacementPoint(tr, d);
            var labelIns = GetNumberLabelBlockPlacementPoint(tr, d);

            ObjectId bestId = ObjectId.Null;
            double bestDistSq = double.MaxValue;
            foreach (var oid in candidates)
            {
                try
                {
                    var obj = tr.GetObject(oid, OpenMode.ForRead, false) as BlockReference;
                    if (obj == null || obj.IsErased) continue;
                    if (!IsParamBlockReference(tr, obj))
                        continue;
                    var pos = obj.Position;
                    var dx = pos.X - centerIns.X;
                    var dy = pos.Y - centerIns.Y;
                    var dsq = dx * dx + dy * dy;
                    dx = pos.X - labelIns.X;
                    dy = pos.Y - labelIns.Y;
                    var dsq2 = dx * dx + dy * dy;
                    var dsqMin = dsq < dsq2 ? dsq : dsq2;
                    if (dsqMin < bestDistSq)
                    {
                        bestDistSq = dsqMin;
                        bestId = oid;
                    }
                }
                catch { }
            }
            if (!bestId.IsNull)
                return bestId;

            return candidates.OrderBy(oid => GetEntityHandleString(tr, oid) ?? "\uFFFF").First();
        }

        private static void TryEraseParamBlockReference(Transaction tr, ObjectId oid)
        {
            if (tr == null || oid.IsNull) return;
            try
            {
                var obj = tr.GetObject(oid, OpenMode.ForWrite, false);
                if (obj is BlockReference br && !br.IsErased && IsParamBlockReference(tr, br))
                    br.Erase();
            }
            catch { }
        }

        /// <summary>若当前保留参照为旧版矩形物料牌，则删除并清空 ParamBlockId，以便新建「编号块」。</summary>
        private static void ReplaceLegacyMaterialKeeperWithNull(Transaction tr, ref BlockReference keeperBr, ref ObjectId keeperId, EquipmentModel d)
        {
            if (keeperBr == null || tr == null) return;
            var kdef = GetDynamicBlockDefinitionName(tr, keeperBr) ?? GetBlockDefinitionName(tr, keeperBr.BlockId);
            var isLegacyRect = string.Equals(kdef, PluginMaterialCodeBlockBlockName, StringComparison.Ordinal)
                || string.Equals(kdef, LegacyPluginParamBlockBlockName, StringComparison.Ordinal);
            if (!isLegacyRect) return;
            TryEraseParamBlockReference(tr, keeperId);
            keeperBr = null;
            keeperId = ObjectId.Null;
            if (d != null) d.ParamBlockId = null;
        }

        private static RuleConfig TryLoadRuleConfigSilent()
        {
            try
            {
                return RuleConfigLoader.Load(null);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 将配置1/2（及动态参数）与备注以块属性方式写回设备块；属性 Tag 与 EquipmentRules.json 中 CustomBlockPropertyColumns 一致。
        /// </summary>
        private static void SyncCustomConfigAndRemarkToEquipmentAttributes(Transaction tr, EquipmentModel d, RuleConfig ruleCfg)
        {
            if (tr == null || d == null) return;
            if (!(d.EntityId is ObjectId eid) || eid.IsNull) return;
            var equipBr = tr.GetObject(eid, OpenMode.ForWrite) as BlockReference;
            if (equipBr == null) return;
            var cfg = ruleCfg?.CustomBlockPropertyColumns;
            var rmk = d.Remark ?? "";
            if (cfg != null && cfg.Count > 0)
            {
                for (var i = 0; i < cfg.Count && i < 2; i++)
                {
                    var col = cfg[i];
                    if (col == null) continue;
                    var val = i == 0 ? (d.CustomConfig1 ?? "") : (d.CustomConfig2 ?? "");
                    if (!string.IsNullOrWhiteSpace(col.AttributeTag))
                        SetLabelBlockAttributeValue(tr, equipBr, col.AttributeTag.Trim(), val);
                    if (!string.IsNullOrWhiteSpace(col.DynamicPropertyName))
                        TryAssignDynamicBlockReferenceProperty(equipBr, col.DynamicPropertyName.Trim(), val);
                }
            }
            else
            {
                SetLabelBlockAttributeValue(tr, equipBr, "PCFG1", d.CustomConfig1 ?? "");
                SetLabelBlockAttributeValue(tr, equipBr, "PCFG2", d.CustomConfig2 ?? "");
            }
            SetLabelBlockAttributeValue(tr, equipBr, "PRMK", rmk);
            SetLabelBlockAttributeValue(tr, equipBr, "备注", rmk);
            SetLabelBlockAttributeValue(tr, equipBr, MaterialCodeAttributeTag, d.MaterialCode ?? "");
            SetLabelBlockAttributeValue(tr, equipBr, MaterialNameAttributeTag, d.MaterialName ?? "");
            SetLabelBlockAttributeValue(tr, equipBr, MaterialSpecAttributeTag, d.MaterialSpecification ?? "");
            EquipmentDetailAttributeSync.ApplyToEquipmentBlockInTransaction(tr, d);
        }

        /// <summary>
        /// 写入参数块可见属性（复用已有块时调用，不新建 AttributeReference）。
        /// </summary>
        private static void ApplyParamBlockAttributes(Transaction tr, BlockReference br, EquipmentModel d, string pnoText, RuleConfig ruleCfg = null)
        {
            if (tr == null || br == null || d == null) return;
            var defName = GetDynamicBlockDefinitionName(tr, br) ?? GetBlockDefinitionName(tr, br.BlockId);
            var isNumberLabel = string.Equals(defName, PluginNumberLabelBlockName, StringComparison.Ordinal);

            var equipHandleStr = GetEntityHandleString(tr, d.EntityId);

            if (isNumberLabel)
            {
                var labelText = (pnoText ?? "").Trim();
                if (string.IsNullOrEmpty(labelText))
                    labelText = FormatPnoForParamBlock(d.DeviceNumber ?? "");
                SetNumberLabelBlockVisibleNumber(tr, br, labelText);
                if (!string.IsNullOrEmpty(equipHandleStr))
                    SetLabelBlockAttributeValue(tr, br, "EQUIP_HANDLE", equipHandleStr);
                SyncCustomConfigAndRemarkToEquipmentAttributes(tr, d, ruleCfg);
                return;
            }

            SetLabelBlockAttributeValue(tr, br, "PNO", pnoText ?? "");
            SetLabelBlockAttributeValue(tr, br, "PBLK", GetParamBlockDisplayNameForEquipment(d));
            SetLabelBlockAttributeValue(tr, br, "PCFG1", d.CustomConfig1 ?? "");
            SetLabelBlockAttributeValue(tr, br, "PCFG2", d.CustomConfig2 ?? "");
            SetLabelBlockAttributeValue(tr, br, "PRMK", d.Remark ?? "");
            SetLabelBlockAttributeValue(tr, br, MaterialCodeAttributeTag, d.MaterialCode ?? "");
            SetLabelBlockAttributeValue(tr, br, MaterialNameAttributeTag, d.MaterialName ?? "");
            SetLabelBlockAttributeValue(tr, br, MaterialSpecAttributeTag, d.MaterialSpecification ?? "");
            SetLabelBlockAttributeValue(tr, br, "PPWR", "");
            SetLabelBlockAttributeValue(tr, br, "PSPD", "");
            if (!string.IsNullOrEmpty(equipHandleStr))
                SetLabelBlockAttributeValue(tr, br, "EQUIP_HANDLE", equipHandleStr);
            SyncCustomConfigAndRemarkToEquipmentAttributes(tr, d, ruleCfg);
        }

        private static bool TryGetBlockAttributeText(Transaction tr, BlockReference br, string tag, out string value)
        {
            value = "";
            if (tr == null || br == null || string.IsNullOrEmpty(tag)) return false;
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForRead, false) as AttributeReference;
                if (ar == null) continue;
                if (!string.Equals(ar.Tag ?? "", tag, StringComparison.OrdinalIgnoreCase)) continue;
                value = ar.TextString ?? "";
                return true;
            }
            return false;
        }

        /// <summary>
        /// 写入后立刻读回属性；若期望有文本但图中无对应 ATTDEF 或值不一致，生成 ATTSYNC 相关提示。
        /// </summary>
        private static string BuildParamBlockAttributeSyncHintsAfterApply(Transaction tr, BlockReference br, EquipmentModel d, string pnoText)
        {
            if (tr == null || br == null || d == null) return null;
            var defName = GetDynamicBlockDefinitionName(tr, br) ?? GetBlockDefinitionName(tr, br.BlockId);
            if (string.Equals(defName, PluginNumberLabelBlockName, StringComparison.Ordinal))
            {
                var parts = new List<string>();
                var expectLabel = (pnoText ?? "").Trim();
                if (string.IsNullOrEmpty(expectLabel))
                    expectLabel = FormatPnoForParamBlock(d.DeviceNumber ?? "");
                if (!string.IsNullOrEmpty(expectLabel))
                {
                    var got = GetNumberLabelBlockVisibleNumberText(tr, br) ?? "";
                    if (!string.Equals(got.Trim(), expectLabel, StringComparison.Ordinal))
                        parts.Add(NumberLabelPnoAttributeTag + "（旧图可能为 01）");
                }
                if (parts.Count == 0) return null;
                return "编号块上以下属性未能写入或图中块参照缺少对应标记：" + string.Join("、", parts)
                       + "。\r\n请对块「" + PluginNumberLabelBlockName + "」执行 ATTSYNC，或检查块定义是否含属性标记 "
                       + NumberLabelPnoAttributeTag + "（旧图为 01）。";
            }

            var parts2 = new List<string>();
            var pno = (pnoText ?? "").Trim();
            if (!string.IsNullOrEmpty(pno))
            {
                if (!TryGetBlockAttributeText(tr, br, "PNO", out var pnoGot) ||
                    !string.Equals((pnoGot ?? "").Trim(), pno, StringComparison.Ordinal))
                    parts2.Add("PNO");
            }
            var c1 = (d.CustomConfig1 ?? "").Trim();
            if (!string.IsNullOrEmpty(c1))
            {
                if (!TryGetBlockAttributeText(tr, br, "PCFG1", out var got) ||
                    !string.Equals((got ?? "").Trim(), c1, StringComparison.Ordinal))
                    parts2.Add("PCFG1");
            }
            var c2 = (d.CustomConfig2 ?? "").Trim();
            if (!string.IsNullOrEmpty(c2))
            {
                if (!TryGetBlockAttributeText(tr, br, "PCFG2", out var got) ||
                    !string.Equals((got ?? "").Trim(), c2, StringComparison.Ordinal))
                    parts2.Add("PCFG2");
            }
            if (parts2.Count == 0) return null;
            return "物料编码块上以下属性未能写入或图中块参照缺少对应标记：" + string.Join("、", parts2)
                   + "。\r\n请对块「" + PluginMaterialCodeBlockBlockName + "」执行 ATTSYNC，或检查块定义是否包含 PCFG1/PCFG2/PNO 等属性定义。";
        }

        /// <summary>
        /// 在设备块旁插入或更新「编号块」（仅显示编号）；配置写在设备块属性。块上绑定 EQUIP_HANDLE，设备块 XData 写 PARAM_HANDLE。
        /// </summary>
        public static int InsertDeviceParamBlocks(List<EquipmentModel> nkDetails, string numberPrefix)
        {
            if (nkDetails == null || nkDetails.Count == 0) return 0;
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) throw new InvalidOperationException("当前没有打开的图纸。");
            var db = doc.Database;
            var prefix = string.IsNullOrWhiteSpace(numberPrefix) ? "A" : numberPrefix.Trim();

            EnsureNumberBlockExists(PluginNumberLabelBlockName);

            var inserted = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                if (!bt.Has(PluginNumberLabelBlockName))
                {
                    tr.Commit();
                    throw new InvalidOperationException("图中未找到块定义：" + PluginNumberLabelBlockName + "。");
                }
                var paramDefId = bt[PluginNumberLabelBlockName];
                var btrDef = (BlockTableRecord)tr.GetObject(paramDefId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                EnsureRegAppRegistered(tr, db);
                var ruleCfg = TryLoadRuleConfigSilent();

                for (var i = 0; i < nkDetails.Count; i++)
                {
                    var d = nkDetails[i];
                    if (!d.PositionX.HasValue || !d.PositionY.HasValue) continue;
                    if (!(d.EntityId is ObjectId eid) || eid.IsNull) continue;

                    var ins = GetNumberLabelBlockPlacementPoint(tr, d);
                    var noText = FormatPnoForParamBlock(d.DeviceNumber);
                    if (string.IsNullOrEmpty(noText))
                        noText = "NO." + prefix + (i + 1).ToString("D2", CultureInfo.InvariantCulture);

                    BlockReference keeperBr = null;
                    ObjectId keeperId = ObjectId.Null;

                    if (d.ParamBlockId is ObjectId pMem && !pMem.IsNull)
                    {
                        try
                        {
                            var rd = tr.GetObject(pMem, OpenMode.ForRead, false) as BlockReference;
                            if (rd != null && !rd.IsErased && IsParamBlockReference(tr, rd))
                            {
                                keeperId = pMem;
                                keeperBr = tr.GetObject(pMem, OpenMode.ForWrite, false) as BlockReference;
                            }
                        }
                        catch
                        {
                            keeperBr = null;
                        }
                    }

                    var candidates = CollectParamBlockCandidatesForEquipment(tr, db, d);
                    if (keeperBr == null && candidates.Count > 0)
                    {
                        keeperId = PickKeeperParamBlockId(tr, candidates, d);
                        try
                        {
                            var rd = tr.GetObject(keeperId, OpenMode.ForRead, false) as BlockReference;
                            if (rd != null && !rd.IsErased && IsParamBlockReference(tr, rd))
                                keeperBr = tr.GetObject(keeperId, OpenMode.ForWrite, false) as BlockReference;
                            else
                                keeperBr = null;
                        }
                        catch
                        {
                            keeperBr = null;
                        }
                    }

                    ReplaceLegacyMaterialKeeperWithNull(tr, ref keeperBr, ref keeperId, d);

                    if (keeperBr != null)
                    {
                        foreach (var oid in candidates)
                        {
                            if (oid == keeperId) continue;
                            TryEraseParamBlockReference(tr, oid);
                        }
                        ApplyParamBlockAttributes(tr, keeperBr, d, noText, ruleCfg);
                        try
                        {
                            keeperBr.Position = ins;
                        }
                        catch
                        {
                        }
                        d.ParamBlockId = keeperId;
                        var paramH = GetEntityHandleString(tr, keeperBr.ObjectId);
                        if (!string.IsNullOrEmpty(paramH))
                            WriteEquipmentParamBlockXData(tr, d, paramH);
                        inserted++;
                        continue;
                    }

                    var br = new BlockReference(ins, paramDefId);
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    AppendAttributeReferencesFromBlock(tr, btrDef, br);
                    ApplyParamBlockAttributes(tr, br, d, noText, ruleCfg);
                    d.ParamBlockId = br.ObjectId;
                    var paramH2 = GetEntityHandleString(tr, br.ObjectId);
                    if (!string.IsNullOrEmpty(paramH2))
                        WriteEquipmentParamBlockXData(tr, d, paramH2);
                    inserted++;
                }

                tr.Commit();
            }

            foreach (var d in nkDetails)
                ApplyDeviceNumberToEquipmentPnoAttribute(d);

            if (inserted > 0)
                doc.SendStringToExecute("REGEN ", true, false, false);
            return inserted;
        }

        /// <summary>
        /// 插入或更新设备旁的「编号块」并写编号（属性 PNO，旧图为 01）；设备块同步 PNO（NO.xxx）；配置写设备块属性。不依赖旧物料编码块。
        /// </summary>
        public static void InsertDeviceParamBlockForManualEdit(EquipmentModel d, string deviceNumber)
        {
            InsertDeviceParamBlockForManualEdit(d, deviceNumber, out _);
        }

        /// <param name="materialBlockAttributeHint">
        /// 非空时表示写入后读回校验失败（常见原因：块参照缺少 PCFG/PNO 的 ATTDEF 或需 ATTSYNC）。
        /// </param>
        public static void InsertDeviceParamBlockForManualEdit(EquipmentModel d, string deviceNumber, out string materialBlockAttributeHint)
        {
            materialBlockAttributeHint = null;
            if (d == null) return;
            if (!d.PositionX.HasValue || !d.PositionY.HasValue)
            {
                EquipmentDetailAttributeSync.SyncToEquipmentBlock(d, out materialBlockAttributeHint);
                return;
            }
            if (!(d.EntityId is ObjectId eid) || eid.IsNull) return;

            if (!string.IsNullOrWhiteSpace(deviceNumber))
                d.DeviceNumber = deviceNumber.Trim();

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var db = doc.Database;

            EnsureNumberBlockExists(PluginNumberLabelBlockName);

            var noText = FormatPnoForParamBlock(d.DeviceNumber);

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                if (!bt.Has(PluginNumberLabelBlockName))
                {
                    tr.Commit();
                    materialBlockAttributeHint = "图中未找到块定义「" + PluginNumberLabelBlockName + "」，无法写入编号。";
                    return;
                }
                var paramDefId = bt[PluginNumberLabelBlockName];
                var btrDef = (BlockTableRecord)tr.GetObject(paramDefId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                EnsureRegAppRegistered(tr, db);
                var ruleCfg = TryLoadRuleConfigSilent();

                var ins = GetNumberLabelBlockPlacementPoint(tr, d);

                BlockReference keeperBr = null;
                ObjectId keeperId = ObjectId.Null;

                if (d.ParamBlockId is ObjectId pMem && !pMem.IsNull)
                {
                    try
                    {
                        var rd = tr.GetObject(pMem, OpenMode.ForRead, false) as BlockReference;
                        if (rd != null && !rd.IsErased && IsParamBlockReference(tr, rd))
                        {
                            keeperId = pMem;
                            keeperBr = tr.GetObject(pMem, OpenMode.ForWrite, false) as BlockReference;
                        }
                    }
                    catch
                    {
                        keeperBr = null;
                    }
                }

                var candidates = CollectParamBlockCandidatesForEquipment(tr, db, d);
                if (keeperBr == null && candidates.Count > 0)
                {
                    keeperId = PickKeeperParamBlockId(tr, candidates, d);
                    try
                    {
                        var rd = tr.GetObject(keeperId, OpenMode.ForRead, false) as BlockReference;
                        if (rd != null && !rd.IsErased && IsParamBlockReference(tr, rd))
                            keeperBr = tr.GetObject(keeperId, OpenMode.ForWrite, false) as BlockReference;
                        else
                            keeperBr = null;
                    }
                    catch
                    {
                        keeperBr = null;
                    }
                }

                ReplaceLegacyMaterialKeeperWithNull(tr, ref keeperBr, ref keeperId, d);

                if (keeperBr != null)
                {
                    foreach (var oid in candidates)
                    {
                        if (oid == keeperId) continue;
                        TryEraseParamBlockReference(tr, oid);
                    }
                    ApplyParamBlockAttributes(tr, keeperBr, d, noText, ruleCfg);
                    try
                    {
                        keeperBr.Position = ins;
                    }
                    catch
                    {
                    }
                    d.ParamBlockId = keeperId;
                    var paramH = GetEntityHandleString(tr, keeperBr.ObjectId);
                    if (!string.IsNullOrEmpty(paramH))
                        WriteEquipmentParamBlockXData(tr, d, paramH);
                    materialBlockAttributeHint = BuildParamBlockAttributeSyncHintsAfterApply(tr, keeperBr, d, noText);
                    tr.Commit();
                    ApplyDeviceNumberToEquipmentPnoAttribute(d);
                    EquipmentDetailAttributeSync.SyncToEquipmentBlock(d, out var detailHintEarly);
                    if (!string.IsNullOrWhiteSpace(detailHintEarly))
                        materialBlockAttributeHint = string.IsNullOrWhiteSpace(materialBlockAttributeHint)
                            ? detailHintEarly
                            : materialBlockAttributeHint + "\r\n" + detailHintEarly;
                    doc.SendStringToExecute("REGEN ", true, false, false);
                    return;
                }

                var br = new BlockReference(ins, paramDefId);
                ms.AppendEntity(br);
                tr.AddNewlyCreatedDBObject(br, true);
                AppendAttributeReferencesFromBlock(tr, btrDef, br);
                ApplyParamBlockAttributes(tr, br, d, noText, ruleCfg);
                d.ParamBlockId = br.ObjectId;
                var paramH2 = GetEntityHandleString(tr, br.ObjectId);
                if (!string.IsNullOrEmpty(paramH2))
                    WriteEquipmentParamBlockXData(tr, d, paramH2);
                materialBlockAttributeHint = BuildParamBlockAttributeSyncHintsAfterApply(tr, br, d, noText);

                tr.Commit();
            }

            ApplyDeviceNumberToEquipmentPnoAttribute(d);
            EquipmentDetailAttributeSync.SyncToEquipmentBlock(d, out var detailAttrHint);
            if (!string.IsNullOrWhiteSpace(detailAttrHint))
                materialBlockAttributeHint = string.IsNullOrWhiteSpace(materialBlockAttributeHint)
                    ? detailAttrHint
                    : materialBlockAttributeHint + "\r\n" + detailAttrHint;
            doc.SendStringToExecute("REGEN ", true, false, false);
        }

        public static void SaveMaterialBinding(EquipmentModel d, out string warning)
        {
            warning = null;
            if (d == null) return;
            if (!(d.EntityId is ObjectId eid) || eid.IsNull)
            {
                warning = "当前设备缺少可写回的 CAD 块引用。";
                return;
            }

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                warning = "当前没有打开的图纸。";
                return;
            }

            var attrErrors = new List<string>();
            TryEnsureAndCollectAttrWarning(eid, MaterialNameAttributeTag, d.MaterialName, "物料名称", attrErrors);
            TryEnsureAndCollectAttrWarning(eid, MaterialSpecAttributeTag, d.MaterialSpecification, "物料规格", attrErrors);

            EquipmentDetailAttributeSync.SyncToEquipmentBlock(d, out var detailSyncWarning);
            if (!string.IsNullOrWhiteSpace(detailSyncWarning))
                attrErrors.Add(detailSyncWarning);

            string paramHint = null;
            if (d.PositionX.HasValue && d.PositionY.HasValue)
                InsertDeviceParamBlockForManualEdit(d, d.DeviceNumber ?? "", out paramHint);

            warning = string.Join("\r\n", attrErrors.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (!string.IsNullOrWhiteSpace(paramHint))
                warning = string.IsNullOrWhiteSpace(warning) ? paramHint : warning + "\r\n" + paramHint;
        }

        private static void TryEnsureAndCollectAttrWarning(ObjectId blockRefId, string tag, string value, string prompt, List<string> warnings)
        {
            if (blockRefId.IsNull || string.IsNullOrWhiteSpace(tag)) return;
            if (!TryEnsureAndSetEquipmentBlockAttribute(blockRefId, tag, value ?? "", prompt, out var appendErr))
            {
                if (!string.IsNullOrWhiteSpace(appendErr))
                    warnings?.Add(prompt + "写回失败：" + appendErr);
                else
                    warnings?.Add(prompt + "写回失败。");
            }
        }

        /// <summary>
        /// 根据块定义中的 AttributeDefinition 为块参照创建并挂上 AttributeReference，使插入后属性文字能显示。
        /// </summary>
        private static void AppendAttributeReferencesFromBlock(Transaction tr, BlockTableRecord btrDef, BlockReference br)
        {
            if (tr == null || btrDef == null || br == null) return;
            foreach (ObjectId id in btrDef)
            {
                var attDef = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                if (attDef == null) continue;
                try
                {
                    if (attDef.Constant) continue;
                }
                catch { }
                try
                {
                    var ar = new AttributeReference();
                    ar.SetAttributeFromBlock(attDef, br.BlockTransform);
                    ar.TextString = attDef.TextString ?? "";
                    br.AttributeCollection.AppendAttribute(ar);
                    tr.AddNewlyCreatedDBObject(ar, true);
                }
                catch (System.Exception)
                {
                    // 部分版本 API 可能无 SetAttributeFromBlock，则手动复制关键属性
                    try
                    {
                        var ar = new AttributeReference();
                        ar.Tag = attDef.Tag;
                        ar.TextString = attDef.TextString ?? "";
                        ar.Position = attDef.Position.TransformBy(br.BlockTransform);
                        ar.Height = attDef.Height;
                        try { ar.ColorIndex = attDef.ColorIndex; } catch { }
                        br.AttributeCollection.AppendAttribute(ar);
                        tr.AddNewlyCreatedDBObject(ar, true);
                    }
                    catch { }
                }
            }
        }

        /// <summary>
        /// 获取实体的 Handle 字符串，用于在编号块中持久化设备关联；下次打开图纸时可据此恢复 LabelBlockId。
        /// 浩辰 CAD：ObjectId.Handle 返回 Handle 对象，ToString() 为十六进制（如 C04），统一转为大写以便索引一致。
        /// </summary>
        private static string GetEntityHandleString(Transaction tr, object entityId)
        {
            if (tr == null || entityId == null) return null;
            if (!(entityId is ObjectId oid) || oid.IsNull) return null;
            string s = null;
            try
            {
                var handleProp = oid.GetType().GetProperty("Handle");
                s = GetHandleStringFromHandleObject(handleProp?.GetValue(oid));
                if (!string.IsNullOrEmpty(s)) return s.ToUpperInvariant();
            }
            catch { }
            try
            {
                var ent = tr.GetObject(oid, OpenMode.ForRead) as Entity;
                if (ent != null)
                {
                    var handleProp = ent.GetType().GetProperty("Handle");
                    s = GetHandleStringFromHandleObject(handleProp?.GetValue(ent));
                }
            }
            catch { }
            return string.IsNullOrEmpty(s) ? null : s.ToUpperInvariant();
        }

        /// <summary>
        /// 从 Handle 对象得到字符串：优先 ToString()，为空则尝试 Value 转十六进制。
        /// </summary>
        private static string GetHandleStringFromHandleObject(object handle)
        {
            if (handle == null) return null;
            var s = handle.ToString()?.Trim();
            if (!string.IsNullOrEmpty(s)) return s;
            try
            {
                var valProp = handle.GetType().GetProperty("Value");
                if (valProp != null)
                {
                    var val = valProp.GetValue(handle);
                    if (val is int i) return i.ToString("X");
                    if (val is long l) return l.ToString("X");
                    if (val is uint u) return u.ToString("X");
                }
            }
            catch { }
            return null;
        }

        // XData：新写入使用 WmsEquipment，与插件1 及本仓库旧版 RegApp「CadPlugins」区分；读取时兼容旧名。
        private const string XDataAppName = "WmsEquipment";
        private const string LegacyXDataAppName = "CadPlugins";
        private const string XDataKeyLabelHandle = "LABEL_HANDLE";
        private const string XDataKeyParamHandle = "PARAM_HANDLE";
        private const int DxfCodeRegAppName = 1001;
        private const int DxfCodeAsciiString = 1000;

        /// <summary>插件新建编号块定义名（无外框圆，仅 PNO 文字）；配置 PCFG 写在设备块属性上。</summary>
        private const string PluginNumberLabelBlockName = "编号块";

        /// <summary>编号块可见编号、设备块同步编号的属性标记（新图）；旧图块定义可能仍为 Tag=01，读写均兼容。</summary>
        private const string NumberLabelPnoAttributeTag = "PNO";
        private const string MaterialCodeAttributeTag = "MCODE";
        private const string MaterialNameAttributeTag = "MNAME";
        private const string MaterialSpecAttributeTag = "MSPEC";

        /// <summary>旧版矩形「物料编码块」；仅识别旧图参照。</summary>
        private const string PluginMaterialCodeBlockBlockName = "物料编码块";

        /// <summary>旧版插件曾使用「参数块」；仅用于识别已有参照。</summary>
        private const string LegacyPluginParamBlockBlockName = "参数块";

        /// <summary>独立「编号块」插入点：相对设备包围盒中心向上的偏移（无外框圆后仅需盖住 PCFG 行距）。</summary>
        private const double NumberLabelBlockOffsetAboveCenter = 780.0;

        /// <summary>参数块矩形宽、高（块定义坐标，原点为左下角）。</summary>
        private const double ParamBlockWidth = 4000.0;
        private const double ParamBlockHeight = 3200.0;

        /// <summary>参数块可见文字字高，与编号块编号属性一致。</summary>
        private const double ParamBlockTextHeight = 500.0;

        /// <summary>与参数块理论插入点（设备插入点）的匹配容差。</summary>
        private const double ParamBlockErasePositionTolerance = 400.0;

        private static ResultBuffer GetEquipmentXDataForParse(Entity equipEntity)
        {
            if (equipEntity == null) return null;
            try
            {
                var rb = equipEntity.GetXDataForApplication(XDataAppName);
                if (rb != null) return rb;
                return equipEntity.GetXDataForApplication(LegacyXDataAppName);
            }
            catch
            {
                return null;
            }
        }

        private static void ParseEquipmentXDataStrings(ResultBuffer rb, out string labelHandleStr, out string paramHandleStr)
        {
            labelHandleStr = null;
            paramHandleStr = null;
            if (rb == null) return;
            var strings = new List<string>();
            foreach (TypedValue tv in rb)
            {
                if (tv.TypeCode != DxfCodeAsciiString) continue;
                if (tv.Value is string s && !string.IsNullOrEmpty(s))
                    strings.Add(s);
            }
            for (var i = 0; i < strings.Count - 1; i++)
            {
                if (string.Equals(strings[i], XDataKeyLabelHandle, StringComparison.OrdinalIgnoreCase))
                {
                    labelHandleStr = strings[i + 1];
                    i++;
                }
                else if (string.Equals(strings[i], XDataKeyParamHandle, StringComparison.OrdinalIgnoreCase))
                {
                    paramHandleStr = strings[i + 1];
                    i++;
                }
            }
            if (string.IsNullOrEmpty(labelHandleStr) && strings.Count >= 2
                && string.Equals(strings[0], XDataKeyLabelHandle, StringComparison.OrdinalIgnoreCase))
                labelHandleStr = strings[1];
        }

        /// <summary>
        /// 在 RegAppTable 中注册 XData 应用名，写 XData 前必须调用。
        /// </summary>
        private static void EnsureRegAppRegistered(Transaction tr, Database db)
        {
            if (tr == null || db == null) return;
            try
            {
                var regAppTable = tr.GetObject(db.RegAppTableId, OpenMode.ForRead) as RegAppTable;
                if (regAppTable == null) return;
                if (regAppTable.Has(XDataAppName)) return;
                regAppTable.UpgradeOpen();
                var rec = new RegAppTableRecord { Name = XDataAppName };
                regAppTable.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }
            catch
            {
                // 部分版本 API 可能无 RegAppTable，忽略
            }
        }

        /// <summary>
        /// 在设备块上写入 XData：LABEL_HANDLE = 编号块 Handle 字符串（“反过来”存储）。
        /// </summary>
        private static void SetEquipmentBlockXData(Transaction tr, object entityId, string labelBlockHandleStr)
        {
            if (tr == null || entityId == null || string.IsNullOrEmpty(labelBlockHandleStr)) return;
            if (!(entityId is ObjectId oid) || oid.IsNull) return;
            try
            {
                var ent = tr.GetObject(oid, OpenMode.ForWrite) as Entity;
                if (ent == null) return;
                var rb = new ResultBuffer(
                    new TypedValue(DxfCodeRegAppName, XDataAppName),
                    new TypedValue(DxfCodeAsciiString, XDataKeyLabelHandle),
                    new TypedValue(DxfCodeAsciiString, labelBlockHandleStr.Trim().ToUpperInvariant()));
                try { ent.XData = rb; }
                catch
                {
                    var setXData = ent.GetType().GetMethod("SetXData", new[] { typeof(ResultBuffer) });
                    setXData?.Invoke(ent, new object[] { rb });
                }
            }
            catch
            {
                // XData API 不可用时忽略
            }
        }

        /// <summary>
        /// 设备块 XData：同时写入编号块与参数块 Handle（插入参数块后调用）。
        /// </summary>
        private static void SetEquipmentBlockXDataMerged(Transaction tr, object entityId, string labelBlockHandleStr, string paramBlockHandleStr)
        {
            if (tr == null || entityId == null) return;
            if (!(entityId is ObjectId oid) || oid.IsNull) return;
            var lh = (labelBlockHandleStr ?? "").Trim().ToUpperInvariant();
            var ph = (paramBlockHandleStr ?? "").Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(lh) && string.IsNullOrEmpty(ph)) return;
            try
            {
                var ent = tr.GetObject(oid, OpenMode.ForWrite) as Entity;
                if (ent == null) return;
                var rb = new ResultBuffer(
                    new TypedValue(DxfCodeRegAppName, XDataAppName),
                    new TypedValue(DxfCodeAsciiString, XDataKeyLabelHandle),
                    new TypedValue(DxfCodeAsciiString, lh),
                    new TypedValue(DxfCodeAsciiString, XDataKeyParamHandle),
                    new TypedValue(DxfCodeAsciiString, ph));
                try { ent.XData = rb; }
                catch
                {
                    var setXData = ent.GetType().GetMethod("SetXData", new[] { typeof(ResultBuffer) });
                    setXData?.Invoke(ent, new object[] { rb });
                }
            }
            catch
            {
            }
        }

        /// <summary>设备块 XData：仅绑定参数块（不使用编号块时）。</summary>
        private static void SetEquipmentBlockXDataParamOnly(Transaction tr, object entityId, string paramBlockHandleStr)
        {
            if (tr == null || entityId == null || string.IsNullOrEmpty(paramBlockHandleStr)) return;
            if (!(entityId is ObjectId oid) || oid.IsNull) return;
            var ph = paramBlockHandleStr.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(ph)) return;
            try
            {
                var ent = tr.GetObject(oid, OpenMode.ForWrite) as Entity;
                if (ent == null) return;
                var rb = new ResultBuffer(
                    new TypedValue(DxfCodeRegAppName, XDataAppName),
                    new TypedValue(DxfCodeAsciiString, XDataKeyParamHandle),
                    new TypedValue(DxfCodeAsciiString, ph));
                try { ent.XData = rb; }
                catch
                {
                    var setXData = ent.GetType().GetMethod("SetXData", new[] { typeof(ResultBuffer) });
                    setXData?.Invoke(ent, new object[] { rb });
                }
            }
            catch
            {
            }
        }

        private static void WriteEquipmentParamBlockXData(Transaction tr, EquipmentModel d, string paramBlockHandleStr)
        {
            if (tr == null || d == null || string.IsNullOrEmpty(paramBlockHandleStr)) return;
            var labelH = GetEntityHandleString(tr, d.LabelBlockId);
            if (!string.IsNullOrEmpty(labelH))
                SetEquipmentBlockXDataMerged(tr, d.EntityId, labelH, paramBlockHandleStr);
            else
                SetEquipmentBlockXDataParamOnly(tr, d.EntityId, paramBlockHandleStr);
        }

        /// <summary>
        /// 从设备块 XData 读取编号块 Handle，解析为 ObjectId 并读取编号文字；优先用此方式恢复关联。
        /// </summary>
        private static bool TryGetLabelBlockFromXData(Transaction tr, Database db, Entity equipEntity,
            out ObjectId labelBlockId, out string deviceNumber)
        {
            labelBlockId = ObjectId.Null;
            deviceNumber = null;
            if (tr == null || db == null || equipEntity == null) return false;
            try
            {
                var rb = GetEquipmentXDataForParse(equipEntity);
                if (rb == null) return false;
                ParseEquipmentXDataStrings(rb, out var labelHandleStr, out _);
                if (string.IsNullOrEmpty(labelHandleStr)) return false;
                var handleVal = Convert.ToInt64(labelHandleStr.Trim(), 16);
                var handle = new Handle(handleVal);
                var id = db.GetObjectId(false, handle, 0);
                if (id.IsNull) return false;
                labelBlockId = id;
                var labelBr = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (labelBr != null)
                    deviceNumber = GetNumberLabelBlockVisibleNumberText(tr, labelBr);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 从设备块 XData 读取参数块 Handle。
        /// </summary>
        private static bool TryGetParamBlockFromXData(Transaction tr, Database db, Entity equipEntity, out ObjectId paramBlockId)
        {
            paramBlockId = ObjectId.Null;
            if (tr == null || db == null || equipEntity == null) return false;
            try
            {
                var rb = GetEquipmentXDataForParse(equipEntity);
                if (rb == null) return false;
                ParseEquipmentXDataStrings(rb, out _, out var paramHandleStr);
                if (string.IsNullOrEmpty(paramHandleStr)) return false;
                var handleVal = Convert.ToInt64(paramHandleStr.Trim(), 16);
                var handle = new Handle(handleVal);
                var id = db.GetObjectId(false, handle, 0);
                if (id.IsNull) return false;
                var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (br == null || !IsParamBlockReference(tr, br))
                    return false;
                paramBlockId = id;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>在事务内向设备块参照写入指定 Tag 的属性文字（须已存在 AttributeReference）。</summary>
        public static void SetEquipmentBlockAttributeValueInTransaction(Transaction tr, BlockReference br, string tag, string value)
        {
            SetLabelBlockAttributeValue(tr, br, tag, value);
        }

        /// <summary>
        /// 设置编号块参照中指定 Tag 的属性值为 value（如 EQUIP_HANDLE）。
        /// </summary>
        private static void SetLabelBlockAttributeValue(Transaction tr, BlockReference br, string tag, string value)
        {
            if (tr == null || br == null || string.IsNullOrEmpty(tag)) return;
            foreach (ObjectId aid in br.AttributeCollection)
            {
                var ar = tr.GetObject(aid, OpenMode.ForWrite) as AttributeReference;
                if (ar == null) continue;
                if (!string.Equals(ar.Tag ?? "", tag, StringComparison.OrdinalIgnoreCase)) continue;
                ar.TextString = value ?? "";
                return;
            }
        }

        /// <summary>
        /// 在编号块中添加编号文字：将编号块中属性（Tag=PNO，兼容 01 等）更新为 value，使块内显示对应编号；可双击块在增强属性编辑器中修改。
        /// </summary>
        public static void UpdateLabelBlockAttribute(ObjectId labelBlockId, string value)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var db = doc.Database;
            var tags = new[] { NumberLabelPnoAttributeTag, "01", "编号", "NUM", "NO", "TAG" };
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var br = tr.GetObject(labelBlockId, OpenMode.ForWrite) as BlockReference;
                if (br == null) { tr.Commit(); doc.SendStringToExecute("REGEN ", true, false, false); return; }
                foreach (ObjectId aid in br.AttributeCollection)
                {
                    var ar = tr.GetObject(aid, OpenMode.ForWrite) as AttributeReference;
                    if (ar == null) continue;
                    var tag = ar.Tag ?? "";
                    foreach (var t in tags)
                    {
                        if (string.Equals(tag, t, StringComparison.OrdinalIgnoreCase))
                        {
                            ar.TextString = value ?? "";
                            try { ar.ColorIndex = 1; } catch { }
                            try { ar.Height = 500; } catch { }
                            try { ar.WidthFactor = 0.7; } catch { }
                            tr.Commit();
                            doc.SendStringToExecute("REGEN ", true, false, false);
                            return;
                        }
                    }
                }
                tr.Commit();
                doc.SendStringToExecute("REGEN ", true, false, false);
            }
        }

        /// <summary>
        /// 批量更新编号块属性（一次性事务，避免逐个更新导致的性能问题）
        /// </summary>
        public static void UpdateLabelBlockAttributesBatch(List<(ObjectId labelBlockId, string deviceNumber)> updates)
        {
            if (updates == null || updates.Count == 0) return;

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var db = doc.Database;
            var tags = new[] { NumberLabelPnoAttributeTag, "01", "编号", "NUM", "NO", "TAG" };

            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var (labelBlockId, value) in updates)
                {
                    if (labelBlockId.IsNull) continue;

                    var br = tr.GetObject(labelBlockId, OpenMode.ForWrite) as BlockReference;
                    if (br == null) continue;

                    foreach (ObjectId aid in br.AttributeCollection)
                    {
                        var ar = tr.GetObject(aid, OpenMode.ForWrite) as AttributeReference;
                        if (ar == null) continue;

                        var tag = ar.Tag ?? "";
                        foreach (var t in tags)
                        {
                            if (string.Equals(tag, t, StringComparison.OrdinalIgnoreCase))
                            {
                                ar.TextString = value ?? "";
                                try { ar.ColorIndex = 1; } catch { }
                                try { ar.Height = 500; } catch { }
                                try { ar.WidthFactor = 0.7; } catch { }
                                break;
                            }
                        }
                    }
                }

                tr.Commit();
            }

            // 只执行一次REGEN
            doc.SendStringToExecute("REGEN ", true, false, false);
        }

        /// <summary>
        /// 读取当前前置选择集（PickFirst / Implied），与 <see cref="HighlightSingle"/> 中 <c>SetImpliedSelection</c> 对应。
        /// </summary>
        public static bool TryGetImpliedSelectionObjectIds(out ObjectId[] objectIds)
        {
            objectIds = Array.Empty<ObjectId>();
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return false;
            try
            {
                var res = doc.Editor.SelectImplied();
                if (res.Status != PromptStatus.OK || res.Value == null)
                    return false;
                var ids = res.Value.GetObjectIds();
                if (ids == null || ids.Length == 0)
                    return false;
                objectIds = ids;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 必要时在设备块定义中新增指定 Tag 的 ATTDEF 并为当前参照补上 ATT，再将文字写入该属性（如 PCFG1/PCFG2）。
        /// 供配置1/2 确认写回时自动具备块属性标记。
        /// </summary>
        /// <param name="promptForNewAttdef">新建属性定义时的 Prompt；可传列标题（EquipmentRules 中 HeaderText）</param>
        /// <param name="appendOrOpenError">补充属性定义或打开块定义失败时的说明</param>
        public static bool TryEnsureAndSetEquipmentBlockAttribute(ObjectId blockRefId, string attributeTag, string text,
            string promptForNewAttdef, out string appendOrOpenError)
        {
            appendOrOpenError = null;
            if (blockRefId.IsNull || string.IsNullOrWhiteSpace(attributeTag)) return false;

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                appendOrOpenError = "当前没有打开的图纸。";
                return false;
            }

            var pr = (promptForNewAttdef ?? "").Trim();
            if (string.IsNullOrEmpty(pr)) pr = attributeTag.Trim();

            BlockAttributeAppendService.AppendTagToSelectedReferences(doc, new[] { blockRefId }, attributeTag.Trim(),
                text ?? "", pr, out var appendErr);
            if (!string.IsNullOrEmpty(appendErr))
                appendOrOpenError = appendErr;

            return TryUpdateEquipmentBlockAttribute(blockRefId, attributeTag, text);
        }

        /// <summary>
        /// 将文字写入设备块参照上 Tag 匹配的 <see cref="AttributeReference"/>。块定义须有对应 ATTDEF，必要时对图纸执行 ATTSYNC。
        /// </summary>
        public static bool TryUpdateEquipmentBlockAttribute(ObjectId blockRefId, string attributeTag, string text)
        {
            if (blockRefId.IsNull || string.IsNullOrWhiteSpace(attributeTag)) return false;

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return false;
            var db = doc.Database;
            bool ok = false;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var br = tr.GetObject(blockRefId, OpenMode.ForWrite) as BlockReference;
                if (br == null)
                    return false;

                var tagTrim = attributeTag.Trim();
                foreach (ObjectId aid in br.AttributeCollection)
                {
                    var ar = tr.GetObject(aid, OpenMode.ForWrite) as AttributeReference;
                    if (ar == null) continue;
                    if (string.Equals(ar.Tag ?? "", tagTrim, StringComparison.OrdinalIgnoreCase))
                    {
                        ar.TextString = text ?? "";
                        BlockAttributeAppendService.ApplyDetailStorageVisibility(ar, tagTrim);
                        ok = true;
                        break;
                    }
                }

                tr.Commit();
            }

            if (ok)
            {
                try
                {
                    doc.SendStringToExecute("REGEN ", true, false, false);
                }
                catch
                {
                    // ignore
                }
            }

            return ok;
        }

        /// <summary>
        /// 将字符串写入块参照「自定义」动态参数（特性面板与块定义中参数名一致）。成功返回 true。
        /// </summary>
        public static bool TryUpdateEquipmentDynamicProperty(ObjectId blockRefId, string dynamicPropertyName, string stringValue)
        {
            if (blockRefId.IsNull || string.IsNullOrWhiteSpace(dynamicPropertyName)) return false;

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return false;
            var db = doc.Database;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ent = tr.GetObject(blockRefId, OpenMode.ForWrite) as Entity;
                var br = ent as BlockReference;
                if (br == null)
                    return false;

                if (!TryAssignDynamicBlockReferenceProperty(br, dynamicPropertyName.Trim(), stringValue ?? ""))
                    return false;

                tr.Commit();
            }

            try
            {
                doc.SendStringToExecute("REGEN ", true, false, false);
            }
            catch
            {
                // ignore
            }

            return true;
        }

        private static bool TryAssignDynamicBlockReferenceProperty(BlockReference br, string propertyName, string stringValue)
        {
            return GstarDynamicBlockPropertyHelper.TrySet(br, propertyName, stringValue);
        }

        /// <summary>
        /// 在 CAD 中高亮单个设备对应块引用（仅 EntityId），不改变当前视图位置与比例。
        /// </summary>
        public static void HighlightSingle(EquipmentModel equipment)
        {
            if (equipment == null) return;

            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            try
            {
                if (!(equipment.EntityId is ObjectId oid) || oid.IsNull)
                    return;

                var ed = doc.Editor;
                ed.SetImpliedSelection(new[] { oid });
            }
            catch (System.Exception ex)
            {
                Application.ShowAlertDialog("定位图元时出错：" + ex.Message);
            }
        }
    }
}
