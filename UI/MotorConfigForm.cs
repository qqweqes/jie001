using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using CadPlugins.Models;
using CadPlugins.Services;

namespace CadPlugins.UI
{
    /// <summary>
    /// 电机规则配置弹窗：规则配置1/2 分 Tab；方框按钮切换电机；切换前写回内存保留修改。
    /// </summary>
    public sealed class MotorConfigForm : Form
    {
        private const int LabelColumnWidth = 96;
        private const int HeaderRowHeight = 36;
        private const int InputRowHeight = 32;
        private const int MotorButtonWidth = 72;
        private const int MotorButtonHeight = 30;
        private const int MotorButtonRowHeight = MotorButtonHeight + 24;

        private static readonly Color MotorBtnSelectedBack = Color.FromArgb(220, 235, 252);
        private static readonly Color MotorBtnNormalBack = Color.White;

        private readonly EquipmentModel _equipment;
        private readonly ICustomColumnOptionProvider _optionProvider;
        private readonly IMaterialApiService _materialApi;
        private readonly int _initialTabIndex;
        private readonly int _initialMotorIndex;
        private int _motorSlotCount;
        private int _driveMotorCount;
        private MotorRuleSet _rule1;
        private MotorRuleSet _rule2;

        private readonly TextBox _txtModelSummary;
        private readonly TextBox _txtNumberSummary;
        private readonly Button _btnPickMaterial;
        private readonly TabControl _tabs;

        private readonly TableLayoutPanel _panelRule1Host;
        private readonly TableLayoutPanel _panelRule2Host;
        private readonly FlowLayoutPanel _motorButtonsRule1;
        private readonly FlowLayoutPanel _motorButtonsRule2;
        private readonly Panel _gridHostRule1;
        private readonly Panel _gridHostRule2;
        private readonly TableLayoutPanel _gridRule1;
        private readonly TableLayoutPanel _gridRule2;

        private readonly List<Button> _motorBtnsRule1 = new List<Button>();
        private readonly List<Button> _motorBtnsRule2 = new List<Button>();
        private readonly Dictionary<string, ComboBox> _comboRule1 = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ComboBox> _comboRule2 = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);

        /// <summary>规则配置1、2 各自记住当前电机序号，避免切换电机时两套规则互相覆盖。</summary>
        private int _activeMotorRule1;
        private int _activeMotorRule2;
        private int _lastTabIndex;
        private bool _suppressTabChange;
        private bool _suppressFieldEvents;
        private int _resolvedRuleTab = -1;
        private bool _hasMaterialGearbox;

        public MotorConfigForm(
            EquipmentModel equipment,
            ICustomColumnOptionProvider optionProvider,
            IMaterialApiService materialApi,
            int initialTabIndex = 0,
            int initialMotorIndex = 0)
        {
            _equipment = equipment ?? throw new ArgumentNullException(nameof(equipment));
            _optionProvider = optionProvider ?? new EmptyCustomColumnOptionProvider();
            _materialApi = materialApi ?? new MaterialApiService();
            _initialTabIndex = initialTabIndex;
            _initialMotorIndex = Math.Max(0, initialMotorIndex);

            MotorRuleConfigService.MigrateEquipmentMaterialToMotor0(_equipment);
            _driveMotorCount = MotorRuleConfigService.ResolveMotorCount(_equipment);
            _motorSlotCount = MotorRuleConfigService.ResolveMotorSlotCount(_equipment);

            _rule1 = MotorRuleConfigService.EnsureMotorRows(
                MotorRuleConfigService.ParseRuleSet(_equipment.CustomConfig1, true), _motorSlotCount, true);
            _rule2 = MotorRuleConfigService.EnsureMotorRows(
                MotorRuleConfigService.ParseRuleSet(_equipment.CustomConfig2, false), _motorSlotCount, false);

            Text = "电机规则配置 — " + (equipment.EquipmentType ?? "设备");
            StartPosition = FormStartPosition.CenterParent;
            Font = UiFontProvider.CreateFont(9F);
            MinimumSize = new Size(960, 480);
            Size = new Size(1000, 520);
            MaximizeBox = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(12)
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

            root.Controls.Add(BuildSummaryRow("电机型号：", out _txtModelSummary), 0, 0);

            _tabs = new TabControl { Dock = DockStyle.Fill, Font = UiFontProvider.CreateFont(9F, FontStyle.Bold) };
            var tab1 = new TabPage("规则配置1") { Padding = new Padding(4) };
            var tab2 = new TabPage("规则配置2") { Padding = new Padding(4) };

            _panelRule1Host = BuildRuleTabHost(out _motorButtonsRule1, out _gridHostRule1, out _gridRule1, isRule1: true);
            _panelRule2Host = BuildRuleTabHost(out _motorButtonsRule2, out _gridHostRule2, out _gridRule2, isRule1: false);

            tab1.Controls.Add(_panelRule1Host);
            tab2.Controls.Add(_panelRule2Host);
            _tabs.TabPages.Add(tab1);
            _tabs.TabPages.Add(tab2);
            _tabs.SelectedIndexChanged += Tabs_SelectedIndexChanged;
            root.Controls.Add(_tabs, 0, 1);

            root.Controls.Add(BuildMotorNumberRow(out _txtNumberSummary, out _btnPickMaterial), 0, 2);

            var btnPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 8, 0, 0)
            };
            var btnOk = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 88, Height = 30 };
            var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 88, Height = 30 };
            btnPanel.Controls.Add(btnCancel);
            btnPanel.Controls.Add(btnOk);
            root.Controls.Add(btnPanel, 0, 3);

            Controls.Add(root);
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            BuildMotorButtons(_motorButtonsRule1, _motorBtnsRule1, true);
            BuildMotorButtons(_motorButtonsRule2, _motorBtnsRule2, false);
            AddMotorSlotButton(_motorButtonsRule1);
            AddMotorSlotButton(_motorButtonsRule2);
            BuildFieldGrid(_gridRule1, _comboRule1, MotorRuleConfigService.Rule1Columns, true);
            BuildFieldGrid(_gridRule2, _comboRule2, MotorRuleConfigService.Rule2Columns, false);

            Shown += OnFormShown;
        }

        private TableLayoutPanel BuildRuleTabHost(
            out FlowLayoutPanel motorButtons,
            out Panel gridHost,
            out TableLayoutPanel grid,
            bool isRule1)
        {
            var host = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(0)
            };
            host.RowStyles.Add(new RowStyle(SizeType.Absolute, MotorButtonRowHeight));
            host.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            motorButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(0, 4, 0, 4)
            };
            host.Controls.Add(motorButtons, 0, 0);

            gridHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 4, 0, 4)
            };
            grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                GrowStyle = TableLayoutPanelGrowStyle.FixedSize
            };
            gridHost.Controls.Add(grid);
            host.Controls.Add(gridHost, 0, 1);

            return host;
        }

        private static Control BuildSummaryRow(string labelText, out TextBox summaryBox)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LabelColumnWidth));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.Controls.Add(new Label
            {
                Text = labelText,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                AutoSize = false
            }, 0, 0);
            summaryBox = new TextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                TabStop = false,
                ShortcutsEnabled = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(245, 245, 245),
                ForeColor = Color.FromArgb(40, 40, 40)
            };
            row.Controls.Add(summaryBox, 1, 0);
            return row;
        }

        private Control BuildMotorNumberRow(out TextBox summaryBox, out Button pickButton)
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LabelColumnWidth));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            row.Controls.Add(new Label
            {
                Text = "电机编号：",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                AutoSize = false
            }, 0, 0);
            summaryBox = new TextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                TabStop = false,
                ShortcutsEnabled = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(245, 245, 245),
                ForeColor = Color.FromArgb(40, 40, 40)
            };
            row.Controls.Add(summaryBox, 1, 0);
            pickButton = new Button
            {
                Text = "选取物料",
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 0, 0, 0)
            };
            pickButton.Click += (_, __) => PickMaterialForMotorNumber();
            row.Controls.Add(pickButton, 2, 0);
            return row;
        }

        private void AddMotorSlotButton(FlowLayoutPanel panel)
        {
            var btn = new Button
            {
                Text = "增加电机",
                Size = new Size(MotorButtonWidth + 12, MotorButtonHeight),
                Margin = new Padding(8, 0, 0, 4),
                FlatStyle = FlatStyle.Standard,
                Cursor = Cursors.Hand
            };
            btn.Click += (_, __) => TryAddMotorSlot();
            panel.Controls.Add(btn);
        }

        private void TryAddMotorSlot()
        {
            if (_motorSlotCount >= MotorRuleConfigService.MaxMotorSlotCount)
            {
                MessageBox.Show(
                    "最多支持 " + MotorRuleConfigService.MaxMotorSlotCount + " 台电机。",
                    "电机规则配置",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            SyncAllMotorsToModel();
            _motorSlotCount++;
            _rule1 = MotorRuleConfigService.EnsureMotorRows(_rule1, _motorSlotCount, true);
            _rule2 = MotorRuleConfigService.EnsureMotorRows(_rule2, _motorSlotCount, false);
            RebuildMotorButtonBars();
            LoadAllMotorGrids();
            UpdateMotorButtonStyles();
        }

        private void RebuildMotorButtonBars()
        {
            BuildMotorButtons(_motorButtonsRule1, _motorBtnsRule1, true);
            BuildMotorButtons(_motorButtonsRule2, _motorBtnsRule2, false);
            AddMotorSlotButton(_motorButtonsRule1);
            AddMotorSlotButton(_motorButtonsRule2);
        }

        private int GetCurrentMaterialMotorIndex() =>
            _tabs.SelectedIndex == 0 ? _activeMotorRule1 : _activeMotorRule2;

        private MotorRuleRow GetRule1MotorRow(int motorIndex)
        {
            if (motorIndex < 0 || motorIndex >= _rule1.Motors.Count) return null;
            return _rule1.Motors[motorIndex];
        }

        private void PickMaterialForMotorNumber()
        {
            var motorIndex = GetCurrentMaterialMotorIndex();
            var existing = GetRule1MotorRow(motorIndex);
            var initialCode = existing?.MaterialCode ?? "";
            using (var dlg = new MaterialPickDialog(_materialApi, initialCode))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Selected == null) return;

                var row = GetRule1MotorRow(motorIndex);
                if (row == null) return;
                MotorRuleConfigService.SetMotorMaterial(row, dlg.Selected);
                _txtNumberSummary.Text = dlg.Selected.DisplayText ?? "";
                ApplyMaterialGearboxAndRoute(motorIndex, silentWhenNoMaterial: false, material: dlg.Selected);
            }
        }

        /// <summary>从物料解析系列/机座号写入当前电机，并按映射切换规则配置 Tab。</summary>
        private void ApplyMaterialGearboxAndRoute(
            int motorIndex,
            bool silentWhenNoMaterial,
            MaterialListItemDto material = null)
        {
            var row = GetRule1MotorRow(motorIndex);
            var code = (row?.MaterialCode ?? "").Trim();
            if (string.IsNullOrEmpty(code))
            {
                _hasMaterialGearbox = false;
                _resolvedRuleTab = -1;
                UpdateRuleTabAvailability();
                UpdateMaterialDerivedFieldReadOnly();
                return;
            }

            var info = material != null
                ? MotorRuleConfigService.ExtractGearboxFromMaterial(material)
                : MotorRuleConfigService.TryGetGearboxInfoForEquipment(_equipment, _materialApi, motorIndex);

            if (!info.HasAnyValue)
            {
                _hasMaterialGearbox = false;
                _resolvedRuleTab = -1;
                UpdateRuleTabAvailability();
                UpdateMaterialDerivedFieldReadOnly();
                if (!silentWhenNoMaterial)
                {
                    MessageBox.Show(
                        "已绑定物料，但未能从物料名称/规格中识别「减速机系列」或「减速箱机座号」。\n" +
                        "请检查物料规格描述，或调整 Config\\MotorRuleSelection.json 中的解析规则。",
                        "电机规则配置",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return;
            }

            MotorRuleConfigService.ApplyGearboxToMotor(_rule1, motorIndex, info);
            MotorRuleConfigService.ApplyGearboxToMotor(_rule2, motorIndex, info);
            _hasMaterialGearbox = true;
            _resolvedRuleTab = MotorRuleConfigService.ResolveRuleTabIndex(info.ReducerSeries, info.GearboxFrameNo);

            LoadAllMotorGrids();
            RefreshModelSummary();

            if (_tabs.SelectedIndex != _resolvedRuleTab)
            {
                _suppressTabChange = true;
                _tabs.SelectedIndex = _resolvedRuleTab;
                _lastTabIndex = _resolvedRuleTab;
                _suppressTabChange = false;
            }

            UpdateRuleTabAvailability();
            UpdateMaterialDerivedFieldReadOnly();
            UpdateMotorButtonStyles();
        }

        private void UpdateRuleTabAvailability()
        {
            if (_resolvedRuleTab < 0)
            {
                for (var i = 0; i < _tabs.TabCount; i++)
                    _tabs.TabPages[i].Enabled = true;
                return;
            }

            for (var i = 0; i < _tabs.TabCount; i++)
                _tabs.TabPages[i].Enabled = i == _resolvedRuleTab;
        }

        private void UpdateMaterialDerivedFieldReadOnly()
        {
            SetMaterialDerivedReadOnly(_comboRule1, _hasMaterialGearbox);
            SetMaterialDerivedReadOnly(_comboRule2, _hasMaterialGearbox);
        }

        private static void SetMaterialDerivedReadOnly(Dictionary<string, ComboBox> map, bool readOnly)
        {
            foreach (var pair in map)
            {
                if (!MotorRuleConfigService.IsMaterialDerivedFieldKey(pair.Key)) continue;
                if (!(pair.Value.Tag is string tag) || tag != "materialDerived") continue;
                pair.Value.Enabled = !readOnly;
                pair.Value.BackColor = readOnly
                    ? Color.FromArgb(245, 245, 245)
                    : SystemColors.Window;
            }
        }

        private void BuildMotorButtons(FlowLayoutPanel panel, List<Button> list, bool isRule1)
        {
            panel.Controls.Clear();
            list.Clear();
            var ruleSet = isRule1 ? _rule1 : _rule2;
            for (var i = 0; i < ruleSet.Motors.Count; i++)
            {
                var idx = i;
                var label = ruleSet.Motors[i].MotorLabel ?? MotorRuleConfigService.GetMotorLabel(i);
                var btn = new Button
                {
                    Text = label,
                    Size = new Size(MotorButtonWidth, MotorButtonHeight),
                    Margin = new Padding(0, 0, 8, 4),
                    FlatStyle = FlatStyle.Flat,
                    Tag = idx,
                    Cursor = Cursors.Hand
                };
                btn.FlatAppearance.BorderSize = 1;
                btn.FlatAppearance.BorderColor = Color.FromArgb(180, 180, 180);
                btn.Click += (_, __) => SelectMotor(idx, fromRule1Buttons: isRule1);
                list.Add(btn);
                panel.Controls.Add(btn);
            }
        }

        private void BuildFieldGrid(
            TableLayoutPanel gridHost,
            Dictionary<string, ComboBox> comboMap,
            IReadOnlyList<MotorRuleColumnDef> cols,
            bool isRule1)
        {
            comboMap.Clear();
            gridHost.Controls.Clear();
            gridHost.ColumnCount = cols.Count;
            gridHost.RowCount = 2;
            gridHost.RowStyles.Clear();
            gridHost.ColumnStyles.Clear();
            gridHost.RowStyles.Add(new RowStyle(SizeType.Absolute, HeaderRowHeight));
            gridHost.RowStyles.Add(new RowStyle(SizeType.Absolute, InputRowHeight));

            if (cols.Count == 0) return;

            var pct = 100F / cols.Count;
            for (var c = 0; c < cols.Count; c++)
                gridHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, pct));

            for (var c = 0; c < cols.Count; c++)
            {
                var col = cols[c];
                var lbl = new Label
                {
                    Text = col.Header,
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = UiFontProvider.CreateFont(8.25F, FontStyle.Bold),
                    Padding = new Padding(1)
                };
                gridHost.Controls.Add(lbl, c, 0);

                var cb = new ComboBox
                {
                    Dock = DockStyle.Fill,
                    DropDownStyle = ComboBoxStyle.DropDown,
                    Margin = new Padding(1, 2, 1, 2),
                    MinimumSize = new Size(40, InputRowHeight - 4),
                    IntegralHeight = false
                };
                comboMap[col.Key] = cb;
                if (MotorRuleConfigService.IsMaterialDerivedFieldKey(col.Key))
                    cb.Tag = "materialDerived";
                if (isRule1)
                    cb.TextChanged += (_, __) => OnRuleFieldChanged(true, col.Key, cb.Text);
                else
                    cb.TextChanged += (_, __) => OnRuleFieldChanged(false, col.Key, cb.Text);
                gridHost.Controls.Add(cb, c, 1);
            }
        }

        private void OnFormShown(object sender, EventArgs e)
        {
            var init = Math.Min(_initialMotorIndex, Math.Max(0, _motorSlotCount - 1));
            _activeMotorRule1 = init;
            _activeMotorRule2 = init;
            if (_initialTabIndex > 0 && _initialTabIndex < _tabs.TabCount)
                _tabs.SelectedIndex = _initialTabIndex;
            _lastTabIndex = _tabs.SelectedIndex;

            LoadAllMotorGrids();
            RefreshModelSummary();
            RefreshMotorNumberDisplay();
            UpdateMotorButtonStyles();
            ApplyMaterialGearboxAndRoute(GetCurrentMaterialMotorIndex(), silentWhenNoMaterial: true);
            _ = LoadOptionsAsync();
        }

        private void Tabs_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressTabChange) return;

            SyncCurrentMotorForRule(_lastTabIndex == 0);

            _lastTabIndex = _tabs.SelectedIndex;
            LoadAllMotorGrids();
            RefreshMotorNumberDisplay();
            UpdateMotorButtonStyles();
        }

        /// <param name="fromRule1Buttons">true=点击规则配置1上的电机按钮；false=规则配置2</param>
        private void SelectMotor(int motorIndex, bool fromRule1Buttons)
        {
            if (motorIndex < 0 || motorIndex >= _motorSlotCount) return;

            SyncCurrentMotorForRule(fromRule1Buttons);

            if (fromRule1Buttons)
                _activeMotorRule1 = motorIndex;
            else
                _activeMotorRule2 = motorIndex;

            var targetTab = fromRule1Buttons ? 0 : 1;
            if (_tabs.SelectedIndex != targetTab)
            {
                _suppressTabChange = true;
                SyncCurrentMotorForRule(_tabs.SelectedIndex == 0);
                _tabs.SelectedIndex = targetTab;
                _lastTabIndex = targetTab;
                _suppressTabChange = false;
            }

            LoadAllMotorGrids();
            RefreshMotorNumberDisplay();
            UpdateMotorButtonStyles();
        }

        private int GetActiveMotorIndex(bool isRule1) => isRule1 ? _activeMotorRule1 : _activeMotorRule2;

        private void LoadAllMotorGrids()
        {
            LoadMotorToGrid(true, _activeMotorRule1);
            LoadMotorToGrid(false, _activeMotorRule2);
        }

        private void UpdateMotorButtonStyles()
        {
            UpdateButtonList(_motorBtnsRule1, _tabs.SelectedIndex == 0, _activeMotorRule1);
            UpdateButtonList(_motorBtnsRule2, _tabs.SelectedIndex == 1, _activeMotorRule2);
        }

        private void UpdateButtonList(List<Button> buttons, bool isActiveTab, int activeMotorIndex)
        {
            for (var i = 0; i < buttons.Count; i++)
            {
                var selected = isActiveTab && i == activeMotorIndex;
                buttons[i].BackColor = selected ? MotorBtnSelectedBack : MotorBtnNormalBack;
                buttons[i].FlatAppearance.BorderSize = selected ? 2 : 1;
                buttons[i].FlatAppearance.BorderColor = selected
                    ? Color.FromArgb(70, 130, 200)
                    : Color.FromArgb(180, 180, 180);
                buttons[i].Font = selected
                    ? UiFontProvider.CreateFont(9F, FontStyle.Bold)
                    : UiFontProvider.CreateFont(9F, FontStyle.Regular);
            }
        }

        private void SyncCurrentMotorForRule(bool isRule1) =>
            SyncMotorToModel(isRule1, GetActiveMotorIndex(isRule1));

        private void SyncMotorToModel(bool isRule1, int motorIndex)
        {
            var ruleSet = isRule1 ? _rule1 : _rule2;
            var comboMap = isRule1 ? _comboRule1 : _comboRule2;
            var cols = isRule1 ? MotorRuleConfigService.Rule1Columns : MotorRuleConfigService.Rule2Columns;
            if (motorIndex < 0 || motorIndex >= ruleSet.Motors.Count) return;

            var motor = ruleSet.Motors[motorIndex];
            if (motor.Fields == null)
                motor.Fields = new Dictionary<string, string>();

            foreach (var col in cols)
            {
                if (!comboMap.TryGetValue(col.Key, out var cb)) continue;
                if (_hasMaterialGearbox && MotorRuleConfigService.IsMaterialDerivedFieldKey(col.Key))
                    continue;
                motor.Fields[col.Key] = cb.Text ?? "";
            }
        }

        private void LoadMotorToGrid(bool isRule1, int motorIndex)
        {
            var ruleSet = isRule1 ? _rule1 : _rule2;
            var comboMap = isRule1 ? _comboRule1 : _comboRule2;
            var cols = isRule1 ? MotorRuleConfigService.Rule1Columns : MotorRuleConfigService.Rule2Columns;
            if (motorIndex < 0 || motorIndex >= ruleSet.Motors.Count) return;

            var motor = ruleSet.Motors[motorIndex];
            _suppressFieldEvents = true;
            try
            {
                foreach (var col in cols)
                {
                    if (!comboMap.TryGetValue(col.Key, out var cb)) continue;
                    motor.Fields.TryGetValue(col.Key, out var val);
                    cb.Text = val ?? "";
                }
            }
            finally
            {
                _suppressFieldEvents = false;
            }
        }

        private void OnRuleFieldChanged(bool isRule1, string fieldKey, string text)
        {
            if (_suppressFieldEvents) return;

            var ruleSet = isRule1 ? _rule1 : _rule2;
            var motorIndex = GetActiveMotorIndex(isRule1);
            if (motorIndex < 0 || motorIndex >= ruleSet.Motors.Count) return;

            if (ruleSet.Motors[motorIndex].Fields == null)
                ruleSet.Motors[motorIndex].Fields = new Dictionary<string, string>();
            ruleSet.Motors[motorIndex].Fields[fieldKey] = text ?? "";

            if (isRule1)
                RefreshModelSummary();
        }

        private void RefreshSummaries()
        {
            RefreshModelSummary();
            RefreshMotorNumberDisplay();
        }

        private void RefreshModelSummary()
        {
            SyncCurrentMotorForRule(isRule1: true);
            _txtModelSummary.Text = MotorRuleConfigService.BuildModelSummaryFromRuleSet(_rule1);
        }

        /// <summary>仅显示当前电机已选取的物料。</summary>
        private void RefreshMotorNumberDisplay()
        {
            var row = GetRule1MotorRow(GetCurrentMaterialMotorIndex());
            _txtNumberSummary.Text = MotorRuleConfigService.FormatMotorNumberFromRow(row);
        }

        private async Task LoadOptionsAsync()
        {
            try
            {
                var opts1 = await _optionProvider.GetOptionsAsync("Rule1");
                var opts2 = await _optionProvider.GetOptionsAsync("Rule2");
                if (IsDisposed) return;
                ApplyOptionsToCombos(_comboRule1, opts1);
                ApplyOptionsToCombos(_comboRule2, opts2);
            }
            catch
            {
                // 无接口时仅手输
            }
        }

        private static void ApplyOptionsToCombos(Dictionary<string, ComboBox> map, IReadOnlyList<string> options)
        {
            if (options == null || options.Count == 0) return;
            foreach (var cb in map.Values)
            {
                var existing = cb.Text;
                cb.BeginUpdate();
                try
                {
                    foreach (var item in options)
                    {
                        if (!string.IsNullOrWhiteSpace(item) && !cb.Items.Contains(item))
                            cb.Items.Add(item);
                    }
                }
                finally
                {
                    cb.EndUpdate();
                }
                if (!string.IsNullOrEmpty(existing)) cb.Text = existing;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (DialogResult == DialogResult.OK)
            {
                SyncAllMotorsToModel();
                _equipment.CustomConfig1 = MotorRuleConfigService.SerializeRuleSet(_rule1, _motorSlotCount);
                _equipment.CustomConfig2 = MotorRuleConfigService.SerializeRuleSet(_rule2, _motorSlotCount);
            }
            base.OnFormClosing(e);
        }

        private void SyncAllMotorsToModel()
        {
            SyncCurrentMotorForRule(isRule1: true);
            SyncCurrentMotorForRule(isRule1: false);
        }
    }
}
