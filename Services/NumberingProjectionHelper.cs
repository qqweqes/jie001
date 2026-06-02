using System;
using System.Collections.Generic;
using System.Linq;
using CadPlugins.Models;
using Gssoft.Gscad.EditorInput;

namespace CadPlugins.Services
{
    /// <summary>
    /// 自动编号：图上两点定义方向，对 NK 明细按插入点投影排序；与界面明细顺序一致。
    /// </summary>
    public static class NumberingProjectionHelper
    {
        private const double EpsilonLen = 1e-10;

        /// <summary>与「自动编号」相同的 NK 行：名称含 NK 且有插入坐标。</summary>
        public static bool IsNkRowForAutoNumber(EquipmentModel d)
        {
            if (d == null) return false;
            var t = d.EquipmentType;
            if (string.IsNullOrEmpty(t) || t.IndexOf("NK", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return d.PositionX.HasValue && d.PositionY.HasValue;
        }

        /// <summary>
        /// 在编辑器中依次取两点，得到单位方向向量 (nx, ny)（第二点相对第一点）。
        /// </summary>
        public static bool TryGetDirectionUnitVector(Gssoft.Gscad.EditorInput.Editor ed, out double nx, out double ny)
        {
            nx = 1;
            ny = 0;
            if (ed == null) return false;

            var opt1 = new PromptPointOptions("\n指定编号递增方向 — 第一点: ");
            var r1 = ed.GetPoint(opt1);
            if (r1.Status != PromptStatus.OK)
                return false;

            var opt2 = new PromptPointOptions("\n第二点（沿此方向编号递增）: ")
            {
                BasePoint = r1.Value,
                UseBasePoint = true
            };
            var r2 = ed.GetPoint(opt2);
            if (r2.Status != PromptStatus.OK)
                return false;

            var dx = r2.Value.X - r1.Value.X;
            var dy = r2.Value.Y - r1.Value.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < EpsilonLen)
                return false;

            nx = dx / len;
            ny = dy / len;
            return true;
        }

        private static double Project(EquipmentModel d, double nx, double ny)
        {
            return d.PositionX.GetValueOrDefault() * nx + d.PositionY.GetValueOrDefault() * ny;
        }

        /// <summary>对 nk 列表按投影排序（就地）。</summary>
        public static void SortNkListByProjection(IList<EquipmentModel> nkList, double nx, double ny, bool reverse)
        {
            if (nkList == null || nkList.Count <= 1) return;

            var len = Math.Sqrt(nx * nx + ny * ny);
            if (len < EpsilonLen) return;
            nx /= len;
            ny /= len;

            var arr = nkList.ToArray();
            Array.Sort(arr, (a, b) => CompareNkProjection(a, b, nx, ny, reverse));
            nkList.Clear();
            foreach (var x in arr)
                nkList.Add(x);
        }

        private static int CompareNkProjection(EquipmentModel a, EquipmentModel b, double nx, double ny, bool reverse)
        {
            var sa = Project(a, nx, ny);
            var sb = Project(b, nx, ny);
            var c = sa.CompareTo(sb);
            if (c != 0) return reverse ? -c : c;
            c = a.PositionY.GetValueOrDefault().CompareTo(b.PositionY.GetValueOrDefault());
            if (c != 0) return c;
            return a.PositionX.GetValueOrDefault().CompareTo(b.PositionX.GetValueOrDefault());
        }

        /// <summary>
        /// 将明细中所有「自动编号用 NK 主行 + 紧随其后的附带生成行」作为簇抽出，
        /// 按主行插入点投影排序后整体插回「第一个 NK 主行」原位置，其余行相对顺序不变。
        /// </summary>
        public static void ReorderNkClustersInDetails(List<EquipmentModel> details, double nx, double ny, bool reverse)
        {
            if (details == null || details.Count <= 1) return;

            var len = Math.Sqrt(nx * nx + ny * ny);
            if (len < EpsilonLen) return;
            nx /= len;
            ny /= len;

            bool IsAccessoryOfCurrentMain(EquipmentModel row, string mainName)
            {
                if (row == null) return false;
                if (string.IsNullOrWhiteSpace(row.ParentMainName)) return false;
                if (!string.Equals(row.ParentMainName.Trim(), mainName ?? "", StringComparison.Ordinal)) return false;
                if (row.LabelBlockId != null) return false;
                if (row.PositionX.HasValue || row.PositionY.HasValue) return false;
                if (row.EntityId != null) return false;
                return true;
            }

            var clusters = new List<List<EquipmentModel>>();
            var firstMainIndex = -1;
            for (var i = 0; i < details.Count; i++)
            {
                var main = details[i];
                if (!IsNkRowForAutoNumber(main)) continue;
                if (firstMainIndex < 0) firstMainIndex = i;

                var mainName = EquipmentModel.FormatEquipmentDisplayName(main.EquipmentType, main.DriveCountText, main.DriveCount, stripNkPrefix: true);
                var cluster = new List<EquipmentModel> { main };
                var j = i + 1;
                while (j < details.Count && IsAccessoryOfCurrentMain(details[j], mainName))
                {
                    cluster.Add(details[j]);
                    j++;
                }
                clusters.Add(cluster);
                i = j - 1;
            }
            if (clusters.Count <= 1 || firstMainIndex < 0) return;

            clusters.Sort((a, b) => CompareNkProjection(a[0], b[0], nx, ny, reverse));

            var clusterItems = new HashSet<EquipmentModel>(clusters.SelectMany(x => x));
            details.RemoveAll(x => clusterItems.Contains(x));
            details.InsertRange(firstMainIndex, clusters.SelectMany(x => x));
        }
    }
}
