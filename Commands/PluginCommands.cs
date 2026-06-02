using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using CadPlugins.Export;
using CadPlugins.Models;
using CadPlugins.Rules;
using CadPlugins.Services;
using CadPlugins.UI;
// 浩辰 CAD 2025 .NET API（Gssoft.Gscad），见 GstarCAD2025_.NET_development.pdf
using Gssoft.Gscad.Runtime;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Application = Gssoft.Gscad.ApplicationServices.Application;

namespace CadPlugins.Commands
{
    /// <summary>
    /// 浩辰 CAD 自定义命令：WMS0SEL（框选）、WMS0STAT（全图）；WMSADDATT、WMSEXPT 为辅助命令。
    /// 主命令在 WMS 后接数字 0（ASCII 早于字母），输入 wms 时联想尽量排在 WMSADDATT/WMSEXPT 之前（以浩辰为准）。
    /// （Gssoft API 无 CommandFlags.Hidden。）
    /// </summary>
    public static class PluginCommands
    {
        /// <summary>
        /// 框选图纸中的区域，仅对选中图元执行统计，完成后自动打开统计窗口（同 WMS0STAT 全图统计）。
        /// 设备编号：对设备名称列含有 "NK-" 的块，可在弹窗中点击「自动编号」在图纸对应位置插入编号（如 A01、A02），
        /// 或在设备编号列手动输入后点击「确认编号」写回图纸。
        /// </summary>
        [CommandMethod("WMS0SEL")]
        public static void WmsSel()
        {
            if (!EnsureLoggedIn()) return;
            try
            {
                var doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    ShowError("当前没有打开的图纸，请先打开浩辰 CAD 图形文件。");
                    return;
                }
                var ed = doc.Editor;

                var opts = new PromptSelectionOptions();
                opts.MessageForAdding = "\n请框选要统计的区域: ";

                PromptSelectionResult res = ed.GetSelection(opts);
                if (res.Status != PromptStatus.OK || res.Value == null || res.Value.Count == 0)
                {
                    ed.WriteMessage("\n未选择任何图元，已取消。\n");
                    return;
                }

                var configPath = GetConfigPath();
                var config = RuleConfigLoader.Load(configPath);
                var rule = new RecognitionRule(config);
                var service = new StatisticsService(rule);
                var result = service.Run(res.Value);

                ed.WriteMessage("\n===== 框选区域统计 =====\n");
                ed.WriteMessage("图纸：{0}\n", result.DrawingName);
                ed.WriteMessage("选中图元数：{0}，明细条数：{1}，异常条数：{2}\n",
                    res.Value.Count, result.Details?.Count ?? 0, result.Anomalies?.Count ?? 0);
                if (result.SummaryByType != null)
                    foreach (var s in result.SummaryByType)
                        ed.WriteMessage("  {0}: 数量 {1}, 总长 {2:F2} m, 面积 {3:F2} m²\n",
                            s.EquipmentType, s.Count, s.TotalLength, s.TotalArea);
                ed.WriteMessage("========================\n");

                var form = new StatisticsForm();
                form.SetRule(rule);
                form.SetResult(result);
                FormHelper.ShowModelessOrModal(form);

                if (result.Anomalies != null && result.Anomalies.Count > 0)
                    StatisticsService.HighlightAnomalies(result);
            }
            catch (FileNotFoundException ex)
            {
                ShowError("未找到配置文件：" + ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ShowError(ex.Message);
            }
            catch (System.Exception ex)
            {
                ShowError("框选统计出错：" + ex.Message);
            }
        }

        /// <summary>
        /// 执行统计并在命令行输出、弹出 WinForm 展示；若有异常可高亮。
        /// 设备编号：对设备名称列含有 "NK-" 的块，可在弹窗中点击「自动编号」在图纸对应位置插入编号（如 A01、A02），
        /// 或在设备编号列手动输入后点击「确认编号」写回图纸。
        /// </summary>
        [CommandMethod("WMS0STAT")]
        public static void WmsStat()
        {
            if (!EnsureLoggedIn()) return;
            try
            {
                var configPath = GetConfigPath();
                var config = RuleConfigLoader.Load(configPath);
                var rule = new RecognitionRule(config);
                var service = new StatisticsService(rule);
                var result = service.Run();

                var ed = Application.DocumentManager.MdiActiveDocument?.Editor;
                if (ed != null)
                {
                    ed.WriteMessage("\n===== 物流设备统计 =====\n");
                    ed.WriteMessage("图纸：{0}\n", result.DrawingName);
                    ed.WriteMessage("明细条数：{0}\n", result.Details?.Count ?? 0);
                    ed.WriteMessage("异常条数：{0}\n", result.Anomalies?.Count ?? 0);
                    if (result.SummaryByType != null)
                        foreach (var s in result.SummaryByType)
                            ed.WriteMessage("  {0}: 数量 {1}, 总长 {2:F2} m, 面积 {3:F2} m²\n",
                                s.EquipmentType, s.Count, s.TotalLength, s.TotalArea);
                    ed.WriteMessage("========================\n");
                }

                // 弹出 WinForm 展示（改为非模态窗口，避免阻塞 CAD）
                var form = new StatisticsForm();
                form.SetRule(rule);
                form.SetResult(result);
                FormHelper.ShowModelessOrModal(form);

                if (result.Anomalies != null && result.Anomalies.Count > 0)
                    StatisticsService.HighlightAnomalies(result);
            }
            catch (FileNotFoundException ex)
            {
                ShowError("未找到配置文件：" + ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ShowError(ex.Message);
            }
            catch (System.Exception ex)
            {
                ShowError("统计过程出错：" + ex.Message);
            }
        }

        /// <summary>
        /// 为选中的块参照在块定义中新增属性标记(ATTDEF)，并补上可见的属性文字(ATT)。
        /// 动态块按各参照实际使用的块定义(BlockId)处理；同一标记已存在时仅同步缺失的参照。
        /// </summary>
        [CommandMethod("WMSADDATT")]
        public static void WmsAddAtt()
        {
            try
            {
                var doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    ShowError("当前没有打开的图纸，请先打开浩辰 CAD 图形文件。");
                    return;
                }
                var ed = doc.Editor;

                var selOpts = new PromptSelectionOptions
                {
                    MessageForAdding = "\n请选择要添加属性的块参照: "
                };
                var selRes = ed.GetSelection(selOpts);
                if (selRes.Status != PromptStatus.OK || selRes.Value == null || selRes.Value.Count == 0)
                {
                    ed.WriteMessage("\n已取消。\n");
                    return;
                }

                var tagOpts = new PromptStringOptions("\n请输入新属性标记(Tag): ")
                {
                    AllowSpaces = false
                };
                var tagRes = ed.GetString(tagOpts);
                if (tagRes.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\n已取消。\n");
                    return;
                }
                var tag = (tagRes.StringResult ?? "").Trim();
                if (string.IsNullOrEmpty(tag))
                {
                    ed.WriteMessage("\n标记不能为空。\n");
                    return;
                }

                var defOpts = new PromptStringOptions("\n默认属性文字(可回车留空): ")
                {
                    AllowSpaces = true
                };
                var defRes = ed.GetString(defOpts);
                if (defRes.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\n已取消。\n");
                    return;
                }

                var promptOpts = new PromptStringOptions("\n属性提示说明(可回车则与标记相同): ")
                {
                    AllowSpaces = true
                };
                var promptRes = ed.GetString(promptOpts);
                if (promptRes.Status != PromptStatus.OK)
                {
                    ed.WriteMessage("\n已取消。\n");
                    return;
                }

                var selIds = new System.Collections.Generic.List<ObjectId>();
                foreach (SelectedObject so in selRes.Value)
                {
                    if (so != null) selIds.Add(so.ObjectId);
                }

                var n = BlockAttributeAppendService.AppendTagToSelectedReferences(doc, selIds, tag,
                    defRes.StringResult, promptRes.StringResult, out var err);
                if (!string.IsNullOrEmpty(err))
                {
                    ShowError(err);
                    return;
                }
                if (n > 0)
                    ed.WriteMessage("\n已为 {0} 个块参照添加属性「{1}」。\n", n, tag);
                else
                    ed.WriteMessage("\n块定义中已有该标记且所选参照均已包含属性，未做更改。\n");

                doc.SendStringToExecute("REGEN ", true, false, false);
            }
            catch (System.Exception ex)
            {
                ShowError("添加块属性时出错：" + ex.Message);
            }
        }

        /// <summary>
        /// 执行统计并导出 Excel；保存路径可对话框选择
        /// </summary>
        [CommandMethod("WMSEXPT")]
        public static void WmsExpt()
        {
            if (!EnsureLoggedIn()) return;
            try
            {
                var configPath = GetConfigPath();
                var config = RuleConfigLoader.Load(configPath);
                var rule = new RecognitionRule(config);
                var service = new StatisticsService(rule);
                var result = service.Run();

                var defaultName = result.DrawingName + "_" + result.StatTime.ToString("yyyyMMdd_HHmmss") + ".xlsx";
                using (var dlg = new SaveFileDialog())
                {
                    dlg.Filter = "Excel 文件 (*.xlsx)|*.xlsx";
                    dlg.FileName = defaultName;
                    dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (dlg.ShowDialog() != DialogResult.OK) return;
                    var exporter = new ExcelExporter();
                    var savedPath = exporter.Export(result, dlg.FileName);
                    MessageBox.Show("导出成功：\n" + savedPath, "物流设备统计", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (FileNotFoundException ex)
            {
                ShowError("未找到配置文件：" + ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ShowError(ex.Message);
            }
            catch (System.Exception ex)
            {
                ShowError("导出过程出错：" + ex.Message);
            }
        }

        /// <summary>
        /// 登录模块暂时不用：直接放行。恢复登录时改回下方被注释的实现。
        /// </summary>
        private static bool EnsureLoggedIn()
        {
            return true;

            // if (AuthService.IsLoggedIn) return true;
            // using (var loginForm = new LoginForm())
            // {
            //     if (FormHelper.ShowDialog(loginForm) != DialogResult.OK)
            //         return false;
            // }
            // return AuthService.IsLoggedIn;
        }

        private static string GetConfigPath()
        {
            // 以插件 DLL 所在目录为基准查找 Config，避免在浩辰中 BaseDirectory 指向 CAD 安装目录导致找不到配置
            var pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var path = Path.Combine(pluginDir ?? "", "Config", "EquipmentRules.json");
            if (File.Exists(path)) return path;
            // 回退：程序域基目录（如插件与 Config 放在 CAD 支持路径下）
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            path = Path.Combine(baseDir, "Config", "EquipmentRules.json");
            return File.Exists(path) ? path : null;
        }

        private static void ShowError(string message)
        {
            try
            {
                Application.ShowAlertDialog(message);
            }
            catch
            {
                MessageBox.Show(message, "浩辰 CAD 插件", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    /// <summary>
    /// 在 CAD 进程中显示 WinForm：浩辰/AutoCAD 通常需在 STA 线程上显示窗体
    /// </summary>
    internal static class FormHelper
    {
        public static void ShowModelessOrModal(Form form)
        {
            if (form == null) return;
            try
            {
                Application.ShowModelessDialog(form);
            }
            catch
            {
                form.Show();
            }
        }

        /// <summary>
        /// 模态显示窗体，用于登录框等需等待用户操作再继续的场景。
        /// </summary>
        public static DialogResult ShowDialog(Form form)
        {
            if (form == null) return DialogResult.None;
            try
            {
                return Application.ShowModalDialog(form);
            }
            catch
            {
                return form.ShowDialog();
            }
        }
    }
}
