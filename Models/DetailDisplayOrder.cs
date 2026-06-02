using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CadPlugins.Models
{
    /// <summary>
    /// 明细展示顺序：Excel 等仍可按编号排序（<see cref="OrderForDisplay"/>）；
    /// 统计窗口明细表使用 <see cref="OrderForUi"/> 与统计/投影编号顺序一致，避免同编号行因按号排序而误显为相邻。
    /// </summary>
    public static class DetailDisplayOrder
    {
        private static readonly Regex DeviceNumberKey = new Regex(
            @"^([A-Za-z]+)(\d+)(?:-(\d+))?$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// 界面明细表绑定顺序：与 <see cref="StatisticsResult.Details"/> 一致（统计产出顺序，或自动编号后按投影重排 NK 行的结果），不按设备编号重排。
        /// </summary>
        public static List<EquipmentModel> OrderForUi(IReadOnlyList<EquipmentModel> details)
        {
            if (details == null || details.Count == 0)
                return details == null ? new List<EquipmentModel>() : details.ToList();
            return details.ToList();
        }

        /// <summary>
        /// 返回新的列表，不修改入参集合。
        /// </summary>
        public static List<EquipmentModel> OrderForDisplay(IReadOnlyList<EquipmentModel> details)
        {
            if (details == null || details.Count == 0)
                return details == null ? new List<EquipmentModel>() : details.ToList();

            var clusters = new List<List<EquipmentModel>>();
            var clusterStarts = new List<int>();
            for (var i = 0; i < details.Count; i++)
            {
                var d = details[i];
                if (string.IsNullOrWhiteSpace(d.DeviceNumber))
                {
                    if (clusters.Count == 0)
                    {
                        clusters.Add(new List<EquipmentModel> { d });
                        clusterStarts.Add(i);
                    }
                    else
                        clusters[clusters.Count - 1].Add(d);
                }
                else
                {
                    clusters.Add(new List<EquipmentModel> { d });
                    clusterStarts.Add(i);
                }
            }

            var indices = Enumerable.Range(0, clusters.Count).ToList();
            indices.Sort((a, b) =>
            {
                var ka = TryClusterSortKey(clusters[a], out var pa, out var na, out var sa);
                var kb = TryClusterSortKey(clusters[b], out var pb, out var nb, out var sb);
                var c = ka.CompareTo(kb);
                if (c != 0) return c;
                if (ka == 0)
                {
                    c = string.CompareOrdinal(pa, pb);
                    if (c != 0) return c;
                    c = na.CompareTo(nb);
                    if (c != 0) return c;
                    c = sa.CompareTo(sb);
                    if (c != 0) return c;
                }
                return clusterStarts[a].CompareTo(clusterStarts[b]);
            });

            var result = new List<EquipmentModel>(details.Count);
            foreach (var idx in indices)
                result.AddRange(clusters[idx]);
            return result;
        }

        /// <summary>0 = 有可解析编号；1 = 无（排在后面）</summary>
        private static int TryClusterSortKey(List<EquipmentModel> cluster, out string prefix, out int num, out int subNum)
        {
            prefix = "";
            num = 0;
            subNum = 0;
            foreach (var x in cluster)
            {
                if (string.IsNullOrWhiteSpace(x.DeviceNumber)) continue;
                var m = DeviceNumberKey.Match(x.DeviceNumber.Trim());
                if (!m.Success) continue;
                prefix = m.Groups[1].Value;
                num = int.Parse(m.Groups[2].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture);
                subNum = m.Groups[3].Success
                    ? int.Parse(m.Groups[3].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture)
                    : 0;
                return 0;
            }
            return 1;
        }
    }
}
