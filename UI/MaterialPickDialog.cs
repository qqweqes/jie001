using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CadPlugins.Services;

namespace CadPlugins.UI
{
    /// <summary>
    /// 从物料编码接口查询并选取一条物料（电机编号等场景，非默认带出）。
    /// </summary>
    public sealed class MaterialPickDialog : Form
    {
        private readonly IMaterialApiService _api;
        private readonly TextBox _txtKeyword;
        private readonly ListBox _lstResults;
        private List<MaterialListItemDto> _results = new List<MaterialListItemDto>();

        public MaterialListItemDto Selected { get; private set; }

        public MaterialPickDialog(IMaterialApiService api, string initialKeyword = null)
        {
            _api = api ?? new MaterialApiService();
            Text = "选取物料（电机编号）";
            StartPosition = FormStartPosition.CenterParent;
            Font = UiFontProvider.CreateFont(9F);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(520, 360);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 3,
                Padding = new Padding(12)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

            layout.Controls.Add(new Label
            {
                Text = "关键字：",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight
            }, 0, 0);

            _txtKeyword = new TextBox { Dock = DockStyle.Fill };
            if (!string.IsNullOrWhiteSpace(initialKeyword))
                _txtKeyword.Text = initialKeyword.Trim();
            _txtKeyword.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    RunSearch();
                }
            };
            layout.Controls.Add(_txtKeyword, 1, 0);

            var btnSearch = new Button { Text = "查询", Dock = DockStyle.Fill };
            btnSearch.Click += (_, __) => RunSearch();
            layout.Controls.Add(btnSearch, 2, 0);

            _lstResults = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false
            };
            _lstResults.DoubleClick += (_, __) => ConfirmSelection();
            layout.SetColumnSpan(_lstResults, 3);
            layout.Controls.Add(_lstResults, 0, 1);

            var btnPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft
            };
            var btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 80 };
            var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 80 };
            btnOk.Click += (_, __) =>
            {
                if (!ConfirmSelection())
                {
                    DialogResult = DialogResult.None;
                }
            };
            btnPanel.Controls.Add(btnCancel);
            btnPanel.Controls.Add(btnOk);
            layout.SetColumnSpan(btnPanel, 3);
            layout.Controls.Add(btnPanel, 0, 2);

            Controls.Add(layout);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private void RunSearch()
        {
            var keyword = (_txtKeyword.Text ?? "").Trim();
            if (string.IsNullOrEmpty(keyword))
            {
                MessageBox.Show("请输入物料编码、名称或规格关键字。", "查询物料",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                _results = _api.SearchMaterials(keyword, 1, 50).ToList();
                _lstResults.Items.Clear();
                foreach (var item in _results)
                    _lstResults.Items.Add(item.DisplayText);
                if (_lstResults.Items.Count == 0)
                    MessageBox.Show("未找到匹配的物料。", "查询物料", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "查询物料", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool ConfirmSelection()
        {
            var idx = _lstResults.SelectedIndex;
            if (idx < 0 || idx >= _results.Count)
            {
                MessageBox.Show("请先在列表中选择一条物料。", "选取物料",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            Selected = _results[idx];
            return true;
        }
    }
}
