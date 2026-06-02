using System;
using System.IO;
using CadPlugins.Models;
using OfficeOpenXml;

namespace CadPlugins.Export
{
    /// <summary>
    /// 仿 DATAEXTRACTION/DX：将块属性提取结果导出为 Excel（块名、图层、X、Y + 各属性列）
    /// </summary>
    public class DataExtractionExcelExporter
    {
        /// <summary>
        /// 导出到指定路径；若路径为空则使用默认文件名
        /// </summary>
        public string Export(BlockAttributeExtractionResult result, string savePath = null)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));

            var fileName = string.IsNullOrWhiteSpace(savePath)
                ? result.DrawingName + "_块属性提取_" + result.StatTime.ToString("yyyyMMdd_HHmmss") + ".xlsx"
                : Path.GetFileName(savePath);
            var dir = string.IsNullOrWhiteSpace(savePath) ? "" : Path.GetDirectoryName(savePath);
            if (string.IsNullOrWhiteSpace(savePath) || string.IsNullOrEmpty(dir))
                savePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), fileName);

            using (var package = new ExcelPackage())
            {
                var ws = package.Workbook.Worksheets.Add("块属性提取");
                WriteSheet(ws, result);

                try
                {
                    var fi = new FileInfo(savePath);
                    package.SaveAs(fi);
                    return fi.FullName;
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new InvalidOperationException("无法写入该路径，请检查权限或选择其他保存位置。" + ex.Message, ex);
                }
                catch (IOException ex)
                {
                    throw new InvalidOperationException("保存文件时发生 IO 错误：" + ex.Message, ex);
                }
            }
        }

        private static void WriteSheet(ExcelWorksheet ws, BlockAttributeExtractionResult result)
        {
            int col = 1;
            ws.Cells[1, col++].Value = "块名";
            ws.Cells[1, col++].Value = "图层";
            ws.Cells[1, col++].Value = "X";
            ws.Cells[1, col++].Value = "Y";
            foreach (var tag in result.AllAttributeTags)
                ws.Cells[1, col++].Value = tag;

            int headerColCount = col - 1;
            int row = 2;
            foreach (var r in result.Rows)
            {
                col = 1;
                ws.Cells[row, col++].Value = r.BlockName;
                ws.Cells[row, col++].Value = r.Layer;
                ws.Cells[row, col++].Value = r.PositionX;
                ws.Cells[row, col++].Value = r.PositionY;
                foreach (var tag in result.AllAttributeTags)
                {
                    var val = r.Attributes != null && r.Attributes.TryGetValue(tag, out var v) ? v : "";
                    ws.Cells[row, col++].Value = val;
                }
                row++;
            }

            if (headerColCount > 0)
            {
                using (var range = ws.Cells[1, 1, 1, headerColCount])
                    range.Style.Font.Bold = true;
            }
        }
    }
}
