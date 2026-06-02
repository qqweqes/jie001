using System;
using System.Collections.Generic;
using System.Linq;
using CadPlugins.Models;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;

namespace CadPlugins.Services
{
    /// <summary>
    /// 自动编号：多段线/直线作为路径，按插入点到路径的最近弧长排序（折线顶点间为直线段）。
    /// </summary>
    public static class NumberingPathHelper
    {
        private const double EpsilonLen = 1e-10;

        /// <summary>
        /// 选择一条多段线或直线，读取世界坐标顶点序列（至少 2 点）。
        /// </summary>
        public static bool TryPickPathPolyline(Editor ed, out List<(double X, double Y)> vertices)
        {
            vertices = null;
            if (ed == null) return false;

            var opt = new PromptEntityOptions("\n选择多段线或直线作为编号路径: ");
            opt.SetRejectMessage("\n需选择多段线或直线。");
            opt.AddAllowedClass(typeof(Polyline), true);
            opt.AddAllowedClass(typeof(Line), true);

            var res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK)
                return false;

            var db = ed.Document.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var obj = tr.GetObject(res.ObjectId, OpenMode.ForRead, false);
                vertices = ExtractVertices(obj);
                tr.Commit();
            }

            if (vertices == null || vertices.Count < 2)
                return false;
            DeduplicateShortSegments(vertices);
            return vertices.Count >= 2;
        }

        private static List<(double X, double Y)> ExtractVertices(DBObject obj)
        {
            switch (obj)
            {
                case Polyline pl:
                    return ExtractFromPolyline(pl);
                case Line ln:
                    return new List<(double, double)>
                    {
                        (ln.StartPoint.X, ln.StartPoint.Y),
                        (ln.EndPoint.X, ln.EndPoint.Y)
                    };
                default:
                    return null;
            }
        }

        private static List<(double X, double Y)> ExtractFromPolyline(Polyline pl)
        {
            var n = pl.NumberOfVertices;
            if (n < 2) return null;
            var list = new List<(double X, double Y)>(n);
            for (var i = 0; i < n; i++)
            {
                var p2 = pl.GetPoint2dAt(i);
                list.Add((p2.X, p2.Y));
            }
            return list;
        }

        private static void DeduplicateShortSegments(List<(double X, double Y)> vertices)
        {
            for (var i = vertices.Count - 1; i > 0; i--)
            {
                var dx = vertices[i].X - vertices[i - 1].X;
                var dy = vertices[i].Y - vertices[i - 1].Y;
                if (dx * dx + dy * dy < EpsilonLen * EpsilonLen)
                    vertices.RemoveAt(i);
            }
        }

        /// <summary>路径总长度（顶点间直线段之和）。</summary>
        public static double GetTotalPathLength(IReadOnlyList<(double X, double Y)> v)
        {
            if (v == null || v.Count < 2) return 0;
            double sum = 0;
            for (var i = 0; i < v.Count - 1; i++)
            {
                var dx = v[i + 1].X - v[i].X;
                var dy = v[i + 1].Y - v[i].Y;
                sum += Math.Sqrt(dx * dx + dy * dy);
            }
            return sum;
        }

        /// <summary>
        /// 点 (qx,qy) 到折线路径的最近点所对应的从起点沿路径的弧长；若多段同为最近，取较小弧长。
        /// </summary>
        public static double GetArcLengthAtNearestPoint(IReadOnlyList<(double X, double Y)> v, double qx, double qy)
        {
            if (v == null || v.Count < 2) return 0;

            double bestDistSq = double.PositiveInfinity;
            var bestS = 0.0;
            double prefix = 0;

            for (var i = 0; i < v.Count - 1; i++)
            {
                var ax = v[i].X;
                var ay = v[i].Y;
                var bx = v[i + 1].X;
                var by = v[i + 1].Y;
                var dx = bx - ax;
                var dy = by - ay;
                var segLenSq = dx * dx + dy * dy;
                double segLen;
                double t;
                if (segLenSq < EpsilonLen * EpsilonLen)
                {
                    segLen = 0;
                    t = 0;
                }
                else
                {
                    segLen = Math.Sqrt(segLenSq);
                    t = ((qx - ax) * dx + (qy - ay) * dy) / segLenSq;
                    if (t < 0) t = 0;
                    else if (t > 1) t = 1;
                }

                var cx = ax + t * dx;
                var cy = ay + t * dy;
                var ddx = qx - cx;
                var ddy = qy - cy;
                var distSq = ddx * ddx + ddy * ddy;
                var s = prefix + t * segLen;

                if (distSq < bestDistSq - 1e-18)
                {
                    bestDistSq = distSq;
                    bestS = s;
                }
                else if (Math.Abs(distSq - bestDistSq) < 1e-18 && s < bestS)
                {
                    bestS = s;
                }

                prefix += segLen;
            }

            return bestS;
        }

        private static double SortKeyForEquipment(EquipmentModel d, IReadOnlyList<(double X, double Y)> v, double totalLen, bool reverse)
        {
            var qx = d.PositionX.GetValueOrDefault();
            var qy = d.PositionY.GetValueOrDefault();
            var s = GetArcLengthAtNearestPoint(v, qx, qy);
            if (reverse && totalLen > EpsilonLen)
                return totalLen - s;
            return s;
        }

        private static int CompareNkPath(EquipmentModel a, EquipmentModel b, IReadOnlyList<(double X, double Y)> v, double totalLen, bool reverse)
        {
            var ka = SortKeyForEquipment(a, v, totalLen, reverse);
            var kb = SortKeyForEquipment(b, v, totalLen, reverse);
            var c = ka.CompareTo(kb);
            if (c != 0) return c;
            c = a.PositionY.GetValueOrDefault().CompareTo(b.PositionY.GetValueOrDefault());
            if (c != 0) return c;
            return a.PositionX.GetValueOrDefault().CompareTo(b.PositionX.GetValueOrDefault());
        }

        /// <summary>对 nk 列表按路径弧长排序（就地）。</summary>
        public static void SortNkListByPath(IList<EquipmentModel> nkList, IReadOnlyList<(double X, double Y)> vertices, bool reverse)
        {
            if (nkList == null || nkList.Count <= 1 || vertices == null || vertices.Count < 2) return;

            var totalLen = GetTotalPathLength(vertices);
            var arr = nkList.ToArray();
            Array.Sort(arr, (a, b) => CompareNkPath(a, b, vertices, totalLen, reverse));
            nkList.Clear();
            foreach (var x in arr)
                nkList.Add(x);
        }

        /// <summary>
        /// 将明细中 NK 主行簇按路径排序后插回（逻辑同 <see cref="NumberingProjectionHelper.ReorderNkClustersInDetails"/>）。
        /// </summary>
        public static void ReorderNkClustersInDetailsByPath(List<EquipmentModel> details, IReadOnlyList<(double X, double Y)> vertices, bool reverse)
        {
            if (details == null || details.Count <= 1 || vertices == null || vertices.Count < 2) return;

            var totalLen = GetTotalPathLength(vertices);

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
                if (!NumberingProjectionHelper.IsNkRowForAutoNumber(main)) continue;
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

            clusters.Sort((a, b) => CompareNkPath(a[0], b[0], vertices, totalLen, reverse));

            var clusterItems = new HashSet<EquipmentModel>(clusters.SelectMany(x => x));
            details.RemoveAll(x => clusterItems.Contains(x));
            details.InsertRange(firstMainIndex, clusters.SelectMany(x => x));
        }
    }
}
