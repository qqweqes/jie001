using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CadPlugins.Export;
using CadPlugins.Models;
using CadPlugins.Rules;
using CadPlugins.Services;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Application = Gssoft.Gscad.ApplicationServices.Application;
using FlowDirection = System.Windows.Forms.FlowDirection;

namespace CadPlugins.UI
{
    /// <summary>
    /// 统计结果可视化展示：设备明细表与异常列表（只读），顶部支持图纸快速切换
    /// </summary>
    public partial class StatisticsForm : Form
    {
        private StatisticsResult _result;
        private bool _uiInitialized;
        private Button _btnExport;
        private bool _isBinding;
        private RecognitionRule _rule;
        private ComboBox _comboDrawing;
        private bool _suppressComboChange;
        private string _detailSortColumnName;
        private bool _detailSortAscending = true;
        private Label _lblCurrentUser;
        private float _uiScale = 1F;
        private System.Windows.Forms.Timer _cadSelectionTimer;
        private bool _syncingSelectionFromCad;
        private string _lastCadSelectionSignature;
        private TextBox _txtNumberPrefix;
        /// <summary>编号递增方向（单位向量），由「指定方向」取两点得到。</summary>
        private double _projNx = 1, _projNy;
        private bool _projDirValid;
        /// <summary>编号路径顶点（世界坐标 XY），由「指定路径」选多段线/直线得到；与方向二选一。</summary>
        private List<(double X, double Y)> _pathVertices;
        private bool _pathValid;
        private CheckBox _chkProjReverse;
        private Button _btnPickDirection;
        private Button _btnPickPath;
        private Button _btnClearDirection;
        private Label _lblProjDir;
        private readonly IMaterialApiService _materialApiService = new MaterialApiService();
        private TextBox _txtSelectedDeviceInfo;
        private TextBox _txtSelectedMaterialInfo;
        private TextBox _txtMaterialSearch;
        private ListBox _lstMaterialResults;
        private Button _btnSearchMaterial;
        private Button _btnApplyMaterial;
        private Button _btnClearMaterial;
        private Label _lblMaterialStatus;
        private EquipmentModel _currentEquipment;
        private List<MaterialListItemDto> _currentMaterialResults = new List<MaterialListItemDto>();
        private ComboBox _cmbAreaFilter;
        private ComboBox _cmbDetailSearchColumn;
        private TextBox _txtDetailFilter;
        private Label _lblDetailFilterStatus;
        private bool _suppressAreaFilterChange;

        private readonly ICustomColumnOptionProvider _columnOptionProvider = new EmptyCustomColumnOptionProvider();

        public StatisticsForm()
        {
            InitializeComponent();
            AutoScaleMode = AutoScaleMode.Dpi;
            UiFontProvider.ApplyNormalizedFonts(this);
            InitializeUi();
            // 在窗体加载完成后再设置图标，确保覆盖资源文件中的默认图标
            this.Load += (s, e) => SetWindowIcon();
        }

        private void SetWindowIcon()
        {
            try
            {
                var pluginDir = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                var iconPath = System.IO.Path.Combine(pluginDir ?? "", "logos.ico");
                if (System.IO.File.Exists(iconPath))
                    this.Icon = new System.Drawing.Icon(iconPath);
            }
            catch { }
        }

        /// <summary>
        /// 设置统计结果并刷新绑定
        /// </summary>
        public void SetResult(StatisticsResult result)
        {
            _result = result;
            _projDirValid = false;
            _pathValid = false;
            _pathVertices = null;
            UpdateProjectionLabel();
            AssignAccessoryDeviceNumbers();
            BindData();
            ApplyCustomDynamicColumnHeaders();
        }

        /// <summary>
        /// 设置识别规则，用于切换图纸时重新执行统计
        /// </summary>
        public void SetRule(RecognitionRule rule)
        {
            _rule = rule;
            ApplyCustomDynamicColumnHeaders();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Enter || !dgvDetail.IsCurrentCellInEditMode)
                return base.ProcessCmdKey(ref msg, keyData);

            var cc = dgvDetail.CurrentCell;
            var colName = cc != null && dgvDetail.Columns.Count > cc.ColumnIndex
                ? dgvDetail.Columns[cc.ColumnIndex].Name
                : null;
            var commitEditableCombo = string.Equals(colName, "colDeviceNumber", StringComparison.Ordinal);
            if (commitEditableCombo)
            {
                var rowIndex = dgvDetail.CurrentCell.RowIndex;
                var colIndex = dgvDetail.CurrentCell.ColumnIndex;
                dgvDetail.EndEdit();  // 触发 CellEndEdit 更新图纸
                // 延迟设置 CurrentCell，让 CellEndEdit 先完成图纸更新
                BeginInvoke(new Action(() =>
                {
                    if (rowIndex >= 0 && rowIndex < dgvDetail.Rows.Count
                        && colIndex >= 0 && colIndex < dgvDetail.Columns.Count)
                        dgvDetail.CurrentCell = dgvDetail.Rows[rowIndex].Cells[colIndex];
                }));
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void InitializeUi()
        {
            if (_uiInitialized) return;
            _uiInitialized = true;
            _uiScale = ResolveUiScale();
            BackColor = Color.FromArgb(243, 246, 249);

            MaximizeBox = true;
            MinimizeBox = true;
            MinimumSize = new Size(ScalePx(980), ScalePx(640));

            lblDetail.AutoSize = true;
            lblAnomaly.AutoSize = true;

            ApplyGridStyle();
            SetGridHeaders();

            // 行选中联动 CAD 高亮
            dgvDetail.SelectionChanged += DgvDetail_SelectionChanged;
            dgvDetail.CellBeginEdit += DgvDetail_CellBeginEdit_CancelMotorColumns;
            dgvDetail.CellEndEdit += DgvDetail_CellEndEdit;
            dgvDetail.CellDoubleClick += DgvDetail_CellDoubleClick;
            dgvDetail.CurrentCellDirtyStateChanged += DgvDetail_CurrentCellDirtyStateChanged;
            dgvDetail.ColumnHeaderMouseClick += DgvDetail_ColumnHeaderMouseClick;
            dgvAnomaly.SelectionChanged += DgvAnomaly_SelectionChanged;

            _btnExport = new Button
            {
                Text = "导出 Excel",
                AutoSize = true,
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4)),
                Margin = new Padding(0, 0, 0, 0)
            };
            _btnExport.Click += (_, __) => ExportExcel();
            ApplyActionButtonStyle(_btnExport);

            var btnAutoNumber = new Button
            {
                Text = "自动编号",
                AutoSize = true,
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4)),
                Margin = new Padding(ScalePx(4), 0, 0, 0)
            };
            btnAutoNumber.Click += (_, __) => AutoNumber();
            ApplyActionButtonStyle(btnAutoNumber);
            var btnConfirmNumber = new Button
            {
                Text = "确认编号",
                AutoSize = true,
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4)),
                Margin = new Padding(ScalePx(4), 0, 0, 0)
            };
            btnConfirmNumber.Click += (_, __) => ConfirmNumber();
            ApplyActionButtonStyle(btnConfirmNumber);

            // 窗口最上方：图纸快速切换 ComboBox
            _comboDrawing = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = ScalePx(550),
                Font = UiFontProvider.CreateFont(9F)
            };
            _comboDrawing.SelectedIndexChanged += ComboDrawing_SelectedIndexChanged;

            var drawingSwitchPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = ScalePx(40),
                Padding = new Padding(ScalePx(12), ScalePx(8), ScalePx(32), ScalePx(4))  // 右边距32px
            };
            var lblDrawingSwitch = new Label
            {
                Text = "图纸：",
                AutoSize = true,
                Font = UiFontProvider.CreateFont(9F),
                Location = new Point(ScalePx(12), ScalePx(10))
            };
            _comboDrawing.Location = new Point(ScalePx(72), ScalePx(6));
            _comboDrawing.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            _comboDrawing.MaxDropDownItems = 12;

            // 当前用户显示（右对齐，距离窗口右边框32px）
            _lblCurrentUser = new Label
            {
                AutoSize = true,
                Font = UiFontProvider.CreateFont(9F),
                Dock = DockStyle.Right,
                Text = "当前用户：—"
            };

            drawingSwitchPanel.Controls.Add(lblDrawingSwitch);
            drawingSwitchPanel.Controls.Add(_comboDrawing);
            drawingSwitchPanel.Controls.Add(_lblCurrentUser);

            _txtNumberPrefix = new TextBox
            {
                Text = "A",
                Width = ScalePx(80),
                Font = UiFontProvider.CreateFont(9F)
            };

            _chkProjReverse = new CheckBox
            {
                Text = "反向排序",
                AutoSize = true,
                Font = UiFontProvider.CreateFont(9F)
            };
            _chkProjReverse.CheckedChanged += (_, __) => UpdateProjectionLabel();
            _btnPickDirection = new Button
            {
                Text = "指定方向",
                AutoSize = true,
                Padding = new Padding(ScalePx(8), ScalePx(4), ScalePx(8), ScalePx(4))
            };
            ApplyActionButtonStyle(_btnPickDirection);
            _btnPickDirection.Click += BtnPickDirection_Click;
            _btnPickPath = new Button
            {
                Text = "指定路径",
                AutoSize = true,
                Padding = new Padding(ScalePx(8), ScalePx(4), ScalePx(8), ScalePx(4))
            };
            ApplyActionButtonStyle(_btnPickPath);
            _btnPickPath.Click += BtnPickPath_Click;
            _btnClearDirection = new Button
            {
                Text = "清除",
                AutoSize = true,
                Padding = new Padding(ScalePx(8), ScalePx(4), ScalePx(8), ScalePx(4))
            };
            ApplyActionButtonStyle(_btnClearDirection);
            _btnClearDirection.Click += (_, __) =>
            {
                _projDirValid = false;
                _pathValid = false;
                _pathVertices = null;
                UpdateProjectionLabel();
            };
            _lblProjDir = new Label
            {
                Text = "方向/路径：未指定",
                AutoSize = true,
                Font = UiFontProvider.CreateFont(9F)
            };

            var menuBar = BuildMainMenu(btnAutoNumber, btnConfirmNumber, _btnExport);

            var headerLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(ScalePx(12), ScalePx(8), ScalePx(12), ScalePx(8))
            };
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            headerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var leftHeaderLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0)
            };
            leftHeaderLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            leftHeaderLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(132)));
            leftHeaderLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var overviewCard = BuildOverviewCard();
            var detailCard = BuildSelectedDeviceCard();
            var actionCard = BuildActionCard(btnAutoNumber, btnConfirmNumber, _btnExport);

            leftHeaderLayout.Controls.Add(overviewCard, 0, 0);
            leftHeaderLayout.Controls.Add(actionCard, 0, 1);

            headerLayout.Controls.Add(leftHeaderLayout, 0, 0);
            headerLayout.Controls.Add(detailCard, 1, 0);

            var bodyLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(ScalePx(12), 0, ScalePx(12), ScalePx(12))
            };
            bodyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(42)));
            bodyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 68F));
            bodyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(26)));
            bodyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 32F));

            var detailFilterPanel = BuildDetailFilterPanel();
            dgvDetail.Dock = DockStyle.Fill;

            lblAnomaly.Dock = DockStyle.Fill;
            lblAnomaly.TextAlign = ContentAlignment.MiddleLeft;
            dgvAnomaly.Dock = DockStyle.Fill;

            bodyLayout.Controls.Add(detailFilterPanel, 0, 0);
            bodyLayout.Controls.Add(dgvDetail, 0, 1);
            bodyLayout.Controls.Add(lblAnomaly, 0, 2);
            bodyLayout.Controls.Add(dgvAnomaly, 0, 3);

            var mainSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                FixedPanel = FixedPanel.None,
                SplitterWidth = ScalePx(6),
                BackColor = Color.FromArgb(222, 228, 235)
            };
            var headerSplitterInitialized = false;
            EventHandler adjustMainSplit = (_, __) =>
            {
                var available = mainSplit.Height - mainSplit.SplitterWidth;
                if (available <= ScalePx(120)) return;

                var min = Math.Min(ScalePx(320), Math.Max(ScalePx(60), available / 2));
                var max = mainSplit.Height - Math.Min(ScalePx(220), Math.Max(ScalePx(60), available - min)) - mainSplit.SplitterWidth;
                if (max < min) return;

                if (!headerSplitterInitialized)
                {
                    mainSplit.SplitterDistance = Math.Min(Math.Max(ScalePx(500), min), max);
                    headerSplitterInitialized = true;
                    return;
                }

                if (mainSplit.SplitterDistance < min)
                    mainSplit.SplitterDistance = min;
                else if (mainSplit.SplitterDistance > max)
                    mainSplit.SplitterDistance = max;
            };
            mainSplit.SizeChanged += adjustMainSplit;
            mainSplit.HandleCreated += adjustMainSplit;
            mainSplit.SplitterMoved += (_, __) => adjustMainSplit(mainSplit, EventArgs.Empty);
            mainSplit.Panel1.Controls.Add(headerLayout);
            mainSplit.Panel2.Controls.Add(bodyLayout);

            SuspendLayout();
            Controls.Clear();
            Controls.Add(mainSplit);
            Controls.Add(drawingSwitchPanel);
            Controls.Add(menuBar);
            ResumeLayout();

            Load += StatisticsForm_Load;
            FormClosed += StatisticsForm_FormClosed;

            _cadSelectionTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _cadSelectionTimer.Tick += CadSelectionTimer_Tick;
        }

        private Control BuildSelectedDeviceCard()
        {
            var card = CreateSoftCard("当前设备与物料", out var content);
            card.Margin = new Padding(ScalePx(6), 0, 0, 0);
            content.AutoScroll = true;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 5,
                Margin = new Padding(0)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(88)));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(30)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(30)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(32)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(126)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(32)));

            var lblDevice = new Label
            {
                Text = "设备信息：",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            };
            _txtSelectedDeviceInfo = new TextBox
            {
                ReadOnly = true,
                Dock = DockStyle.Fill,
                Font = UiFontProvider.CreateFont(9F),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White
            };

            var lblMaterial = new Label
            {
                Text = "已绑物料：",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            };
            _txtSelectedMaterialInfo = new TextBox
            {
                ReadOnly = true,
                Dock = DockStyle.Fill,
                Font = UiFontProvider.CreateFont(9F),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White
            };

            var lblSearch = new Label
            {
                Text = "搜索物料：",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            };
            _txtMaterialSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiFontProvider.CreateFont(9F),
                Width = ScalePx(160)
            };
            _txtMaterialSearch.KeyDown += TxtMaterialSearch_KeyDown;

            _btnSearchMaterial = new Button
            {
                Text = "查询",
                AutoSize = true,
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4)),
                Margin = new Padding(ScalePx(6), 0, 0, 0)
            };
            ApplyActionButtonStyle(_btnSearchMaterial);
            _btnSearchMaterial.Click += (_, __) => SearchMaterialCandidates();

            var searchPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            searchPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(110)));
            searchPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _txtMaterialSearch.Width = 0;
            _btnSearchMaterial.Dock = DockStyle.Fill;
            searchPanel.Controls.Add(_txtMaterialSearch, 0, 0);
            searchPanel.Controls.Add(_btnSearchMaterial, 1, 0);
            var lblResults = new Label
            {
                Text = "候选物料：",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            };

            _lstMaterialResults = new ListBox
            {
                Dock = DockStyle.Fill,
                Font = UiFontProvider.CreateFont(9F),
                IntegralHeight = false,
                BorderStyle = BorderStyle.FixedSingle,
                Height = ScalePx(126)
            };
            _lstMaterialResults.SelectedIndexChanged += (_, __) => RefreshMaterialResultPreview();
            _lstMaterialResults.DoubleClick += (_, __) => ApplySelectedMaterial();

            var actionPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0)
            };
            _btnApplyMaterial = new Button
            {
                Text = "写入物料",
                AutoSize = true,
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4))
            };
            ApplyActionButtonStyle(_btnApplyMaterial);
            _btnApplyMaterial.Click += (_, __) => ApplySelectedMaterial();
            _btnClearMaterial = new Button
            {
                Text = "清空物料",
                AutoSize = true,
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4)),
                Margin = new Padding(ScalePx(6), 0, 0, 0)
            };
            ApplyActionButtonStyle(_btnClearMaterial);
            _btnClearMaterial.Click += (_, __) => ClearSelectedMaterial();
            _lblMaterialStatus = new Label
            {
                AutoSize = true,
                Text = "请选择设备后再绑定物料。",
                Font = UiFontProvider.CreateFont(8.5F),
                Margin = new Padding(ScalePx(12), ScalePx(7), 0, 0)
            };
            actionPanel.Controls.Add(_btnApplyMaterial);
            actionPanel.Controls.Add(_btnClearMaterial);
            actionPanel.Controls.Add(_lblMaterialStatus);

            layout.Controls.Add(lblDevice, 0, 0);
            layout.Controls.Add(_txtSelectedDeviceInfo, 1, 0);

            layout.Controls.Add(lblMaterial, 0, 1);
            layout.Controls.Add(_txtSelectedMaterialInfo, 1, 1);

            layout.Controls.Add(lblSearch, 0, 2);
            layout.Controls.Add(searchPanel, 1, 2);

            layout.Controls.Add(lblResults, 0, 3);
            layout.Controls.Add(_lstMaterialResults, 1, 3);
            layout.Controls.Add(actionPanel, 1, 4);

            content.Controls.Add(layout);
            return card;
        }

        private Control BuildDetailFilterPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 10,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0, ScalePx(4), 0, ScalePx(4))
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(92)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(72)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(130)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(78)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(118)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(90)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(90)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(90)));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(150)));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            lblDetail.Dock = DockStyle.Fill;
            lblDetail.TextAlign = ContentAlignment.MiddleLeft;
            lblDetail.Font = UiFontProvider.CreateFont(9F, FontStyle.Bold);

            var lblArea = new Label
            {
                Text = "区域：",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Font = UiFontProvider.CreateFont(9F)
            };
            _cmbAreaFilter = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiFontProvider.CreateFont(9F),
                Margin = new Padding(0, 0, ScalePx(8), 0)
            };
            _cmbAreaFilter.SelectedIndexChanged += (_, __) =>
            {
                if (!_suppressAreaFilterChange)
                    BindData();
            };

            var lblCondition = new Label
            {
                Text = "搜索：",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Font = UiFontProvider.CreateFont(9F)
            };
            _cmbDetailSearchColumn = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = UiFontProvider.CreateFont(9F),
                Margin = new Padding(0, 0, ScalePx(8), 0)
            };
            _cmbDetailSearchColumn.Items.AddRange(new object[]
            {
                "全局搜索",
                "设备名称",
                "电机编号",
                "电机型号",
                "物料名称",
                "物料编码"
            });
            _cmbDetailSearchColumn.SelectedIndex = 0;
            _txtDetailFilter = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = UiFontProvider.CreateFont(9F),
                Margin = new Padding(0, 0, ScalePx(8), 0)
            };
            _txtDetailFilter.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.Handled = true;
                e.SuppressKeyPress = true;
                BindData();
            };

            var btnApplyFilter = new Button
            {
                Text = "筛选",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, ScalePx(8), 0)
            };
            ApplyActionButtonStyle(btnApplyFilter);
            btnApplyFilter.Click += (_, __) => BindData();

            var btnClearFilter = new Button
            {
                Text = "清空筛选",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, ScalePx(8), 0)
            };
            ApplyActionButtonStyle(btnClearFilter);
            btnClearFilter.Click += (_, __) =>
            {
                _suppressAreaFilterChange = true;
                try
                {
                    if (_cmbAreaFilter != null && _cmbAreaFilter.Items.Count > 0)
                        _cmbAreaFilter.SelectedIndex = 0;
                    if (_txtDetailFilter != null)
                        _txtDetailFilter.Clear();
                    if (_cmbDetailSearchColumn != null && _cmbDetailSearchColumn.Items.Count > 0)
                        _cmbDetailSearchColumn.SelectedIndex = 0;
                }
                finally
                {
                    _suppressAreaFilterChange = false;
                }
                BindData();
            };

            var btnReload = new Button
            {
                Text = "重新读取",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, ScalePx(8), 0)
            };
            ApplyActionButtonStyle(btnReload);
            btnReload.Click += (_, __) => ReloadCurrentDrawingStatistics();

            _lblDetailFilterStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = UiFontProvider.CreateFont(8.5F),
                ForeColor = Color.FromArgb(92, 105, 117)
            };

            panel.Controls.Add(lblDetail, 0, 0);
            panel.Controls.Add(lblArea, 1, 0);
            panel.Controls.Add(_cmbAreaFilter, 2, 0);
            panel.Controls.Add(lblCondition, 3, 0);
            panel.Controls.Add(_cmbDetailSearchColumn, 4, 0);
            panel.Controls.Add(_txtDetailFilter, 5, 0);
            panel.Controls.Add(btnApplyFilter, 6, 0);
            panel.Controls.Add(btnClearFilter, 7, 0);
            panel.Controls.Add(btnReload, 8, 0);
            panel.Controls.Add(_lblDetailFilterStatus, 9, 0);
            return panel;
        }

        private Control BuildOverviewCard()
        {
            var card = CreateSoftCard("统计概览", out var content);
            card.Margin = new Padding(0, 0, ScalePx(6), ScalePx(6));

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Margin = new Padding(0)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(28)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(28)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(28)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            lblDrawing.Margin = new Padding(0);
            lblTime.Margin = new Padding(0);
            lblSummary.Margin = new Padding(0);
            lblDrawing.Font = UiFontProvider.CreateFont(9.5F, FontStyle.Bold);
            lblTime.Font = UiFontProvider.CreateFont(9F);
            lblSummary.Font = UiFontProvider.CreateFont(9F);
            lblDrawing.Dock = DockStyle.Fill;
            lblTime.Dock = DockStyle.Fill;
            lblSummary.Dock = DockStyle.Fill;
            lblDrawing.AutoEllipsis = true;
            lblTime.AutoEllipsis = true;
            lblSummary.AutoSize = false;
            lblSummary.TextAlign = ContentAlignment.TopLeft;

            layout.Controls.Add(lblDrawing, 0, 0);
            layout.Controls.Add(lblTime, 0, 1);
            layout.Controls.Add(lblSummary, 0, 2);
            layout.SetRowSpan(lblSummary, 2);
            content.Controls.Add(layout);
            return card;
        }

        private Control BuildActionCard(Button btnAutoNumber, Button btnConfirmNumber, Button btnExport)
        {
            var card = CreateSoftCard("编号与排序", out var content);
            card.Margin = new Padding(0, ScalePx(6), ScalePx(6), 0);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 4,
                Margin = new Padding(0)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScalePx(96)));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(34)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(34)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, ScalePx(34)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var lblPrefix = new Label
            {
                Text = "编号前缀",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            };
            _txtNumberPrefix.Dock = DockStyle.Left;
            _txtNumberPrefix.Margin = new Padding(0);
            _txtNumberPrefix.Width = ScalePx(120);

            var lblReverse = new Label
            {
                Text = "排序设置",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            };

            _chkProjReverse.Margin = new Padding(0);
            _chkProjReverse.Anchor = AnchorStyles.Left;
            _lblProjDir.Margin = new Padding(0);
            _lblProjDir.Anchor = AnchorStyles.Left;
            _lblProjDir.MaximumSize = new Size(ScalePx(520), 0);

            var lblHint = new Label
            {
                Text = "批量操作和排序路径请使用上方菜单栏，顶部仅保留常用设置。",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(8.5F),
                ForeColor = Color.FromArgb(92, 105, 117)
            };

            layout.Controls.Add(lblPrefix, 0, 0);
            layout.Controls.Add(_txtNumberPrefix, 1, 0);
            layout.Controls.Add(lblReverse, 0, 1);
            layout.Controls.Add(_chkProjReverse, 1, 1);
            layout.Controls.Add(new Label
            {
                Text = "方向/路径",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = UiFontProvider.CreateFont(9F)
            }, 0, 2);
            layout.Controls.Add(_lblProjDir, 1, 2);
            layout.Controls.Add(lblHint, 1, 3);

            content.Controls.Add(layout);
            return card;
        }

        private MenuStrip BuildMainMenu(Button btnAutoNumber, Button btnConfirmNumber, Button btnExport)
        {
            var menuStrip = new MenuStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                BackColor = Color.FromArgb(247, 249, 252),
                Padding = new Padding(ScalePx(10), ScalePx(4), ScalePx(10), ScalePx(4)),
                Font = UiFontProvider.CreateFont(9F)
            };

            var menuAction = new ToolStripMenuItem("操作");
            menuAction.DropDownItems.Add("重新读取", null, (_, __) => ReloadCurrentDrawingStatistics());
            menuAction.DropDownItems.Add(new ToolStripSeparator());
            menuAction.DropDownItems.Add("自动编号", null, (_, __) => btnAutoNumber.PerformClick());
            menuAction.DropDownItems.Add("确认编号", null, (_, __) => btnConfirmNumber.PerformClick());
            menuAction.DropDownItems.Add(new ToolStripSeparator());
            menuAction.DropDownItems.Add("导出 Excel", null, (_, __) => btnExport.PerformClick());
            menuAction.DropDownItems.Add("导出图纸 DXF", null, (_, __) => ExportDrawingDxf());
            menuAction.DropDownItems.Add("导出图纸 SVG", null, (_, __) => ExportDrawingSvg());

            var menuSort = new ToolStripMenuItem("排序");
            menuSort.DropDownItems.Add("指定方向", null, (_, __) => _btnPickDirection.PerformClick());
            menuSort.DropDownItems.Add("指定路径", null, (_, __) => _btnPickPath.PerformClick());
            menuSort.DropDownItems.Add("清除方向/路径", null, (_, __) => _btnClearDirection.PerformClick());
            menuSort.DropDownItems.Add(new ToolStripSeparator());
            var reverseItem = new ToolStripMenuItem("反向排序")
            {
                CheckOnClick = true,
                Checked = _chkProjReverse.Checked
            };
            reverseItem.CheckedChanged += (_, __) =>
            {
                if (_chkProjReverse.Checked != reverseItem.Checked)
                    _chkProjReverse.Checked = reverseItem.Checked;
            };
            _chkProjReverse.CheckedChanged += (_, __) =>
            {
                if (reverseItem.Checked != _chkProjReverse.Checked)
                    reverseItem.Checked = _chkProjReverse.Checked;
            };
            menuSort.DropDownItems.Add(reverseItem);

            var menuMaterial = new ToolStripMenuItem("物料");
            menuMaterial.DropDownItems.Add("查询候选", null, (_, __) => SearchMaterialCandidates());
            menuMaterial.DropDownItems.Add("写入当前选择", null, (_, __) => ApplySelectedMaterial());
            menuMaterial.DropDownItems.Add("清空当前绑定", null, (_, __) => ClearSelectedMaterial());

            menuStrip.Items.Add(menuAction);
            menuStrip.Items.Add(menuSort);
            menuStrip.Items.Add(menuMaterial);
            return menuStrip;
        }

        private Panel CreateSoftCard(string title, out Panel contentPanel)
        {
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(ScalePx(14), ScalePx(10), ScalePx(14), ScalePx(12))
            };

            var titleLabel = new Label
            {
                Dock = DockStyle.Top,
                Height = ScalePx(24),
                Text = title,
                Font = UiFontProvider.CreateFont(9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(42, 53, 66)
            };

            contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0, ScalePx(6), 0, 0),
                BackColor = Color.White
            };

            card.Controls.Add(contentPanel);
            card.Controls.Add(titleLabel);
            return card;
        }

        private void ApplyActionButtonStyle(Button button)
        {
            if (button == null) return;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(196, 204, 213);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(229, 236, 244);
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(240, 245, 250);
            button.BackColor = Color.White;
            button.ForeColor = Color.FromArgb(42, 53, 66);
            button.MinimumSize = new Size(ScalePx(88), ScalePx(30));
        }

        private void StatisticsForm_Load(object sender, EventArgs e)
        {
            UpdateCurrentUserLabel();
            FillDrawingComboBox();
            _cadSelectionTimer?.Start();
        }

        private void StatisticsForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            if (_cadSelectionTimer != null)
            {
                _cadSelectionTimer.Stop();
                _cadSelectionTimer.Tick -= CadSelectionTimer_Tick;
                _cadSelectionTimer.Dispose();
                _cadSelectionTimer = null;
            }
        }

        private void CadSelectionTimer_Tick(object sender, EventArgs e)
        {
            if (!Visible || _isBinding || _result?.Details == null || dgvDetail.IsDisposed)
                return;
            try
            {
                if (!StatisticsService.TryGetImpliedSelectionObjectIds(out var ids) || ids.Length == 0)
                    return;
                var sig = BuildCadSelectionSignature(ids);
                if (sig == _lastCadSelectionSignature)
                    return;
                _lastCadSelectionSignature = sig;

                var rowIndex = FindDetailRowIndexForCadSelection(ids);
                if (rowIndex < 0)
                    return;

                var cur = dgvDetail.CurrentRow;
                if (cur != null && cur.Index == rowIndex && dgvDetail.Rows[rowIndex].Selected)
                {
                    _lastCadSelectionSignature = sig;
                    return;
                }

                if (InvokeRequired)
                {
                    BeginInvoke(new Action(() => SyncDetailGridRowFromCad(rowIndex)));
                    return;
                }
                SyncDetailGridRowFromCad(rowIndex);
            }
            catch
            {
                // 轮询失败时忽略，避免影响窗体
            }
        }

        private static string BuildCadSelectionSignature(ObjectId[] ids)
        {
            if (ids == null || ids.Length == 0) return "";
            try
            {
                return string.Join(";", ids.Select(id => id.Handle.ToString()));
            }
            catch
            {
                return string.Join(";", ids.Select(id => id.GetHashCode().ToString()));
            }
        }

        private int FindDetailRowIndexForCadSelection(ObjectId[] ids)
        {
            if (ids == null || dgvDetail.Rows.Count == 0) return -1;
            foreach (var oid in ids)
            {
                if (oid.IsNull) continue;
                for (var r = 0; r < dgvDetail.Rows.Count; r++)
                {
                    var eq = DetailRowContext.GetEquipment(dgvDetail.Rows[r].Tag);
                    if (eq == null) continue;
                    if (EquipmentMatchesObjectId(eq, oid))
                        return r;
                }
            }
            return -1;
        }

        private static bool EquipmentMatchesObjectId(EquipmentModel eq, ObjectId oid)
        {
            if (eq.EntityId is ObjectId eid && !eid.IsNull && eid == oid) return true;
            if (eq.LabelBlockId is ObjectId lid && !lid.IsNull && lid == oid) return true;
            if (eq.ParamBlockId is ObjectId pid && !pid.IsNull && pid == oid) return true;
            return false;
        }

        private void SyncDetailGridRowFromCad(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= dgvDetail.Rows.Count) return;
            _syncingSelectionFromCad = true;
            try
            {
                dgvDetail.ClearSelection();
                var row = dgvDetail.Rows[rowIndex];
                row.Selected = true;
                if (dgvDetail.Columns.Count > 0)
                    dgvDetail.CurrentCell = row.Cells[0];
                if (!row.Displayed)
                {
                    var first = Math.Max(0, rowIndex - 2);
                    if (first < dgvDetail.RowCount)
                        dgvDetail.FirstDisplayedScrollingRowIndex = first;
                }
            }
            finally
            {
                _syncingSelectionFromCad = false;
            }
        }

        private void UpdateCurrentUserLabel()
        {
            if (_lblCurrentUser == null) return;
            if (AuthService.IsLoggedIn)
            {
                var name = AuthService.CurrentUserName;
                var id = AuthService.CurrentUserID;
                _lblCurrentUser.Text = string.IsNullOrEmpty(id) ? "当前用户：" + name : "当前用户：" + name + " (" + id + ")";
            }
            else
            {
                _lblCurrentUser.Text = "当前用户：—";
            }
        }

        private void FillDrawingComboBox()
        {
            if (_comboDrawing == null) return;
            _suppressComboChange = true;
            try
            {
                _comboDrawing.Items.Clear();
                try
                {
                    var docMgr = Application.DocumentManager;
                    foreach (Document doc in docMgr)
                    {
                        string displayName = string.IsNullOrEmpty(doc.Name)
                            ? "未命名"
                            : Path.GetFileNameWithoutExtension(doc.Name);
                        _comboDrawing.Items.Add(new DocItem { DisplayName = displayName, Doc = doc });
                    }
                    _comboDrawing.DisplayMember = "DisplayName";
                    if (_comboDrawing.Items.Count > 0)
                    {
                        var current = Application.DocumentManager.MdiActiveDocument;
                        for (int i = 0; i < _comboDrawing.Items.Count; i++)
                        {
                            var item = (DocItem)_comboDrawing.Items[i];
                            if (item.Doc == current)
                            {
                                _comboDrawing.SelectedIndex = i;
                                break;
                            }
                        }
                        if (_comboDrawing.SelectedIndex < 0)
                            _comboDrawing.SelectedIndex = 0;
                    }
                }
                catch
                {
                    if (_result != null)
                        _comboDrawing.Items.Add(new DocItem { DisplayName = _result.DrawingName ?? "当前图纸", Doc = null });
                }
            }
            finally
            {
                _suppressComboChange = false;
            }
        }

        private void ComboDrawing_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_suppressComboChange || _comboDrawing?.SelectedItem == null || _rule == null) return;
            var item = _comboDrawing.SelectedItem as DocItem;
            if (item?.Doc == null) return;
            try
            {
                var docMgr = Application.DocumentManager;
                if (docMgr.MdiActiveDocument == item.Doc)
                    return;
                try
                {
                    if (docMgr.MdiActiveDocument != item.Doc)
                        docMgr.MdiActiveDocument = item.Doc;
                }
                catch
                {
                    MessageBox.Show("无法切换活动图纸，请先在 CAD 中手动切换后重试。", "图纸切换", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                var service = new StatisticsService(_rule);
                var result = service.Run();
                SetResult(result);
                if (result.Anomalies != null && result.Anomalies.Count > 0)
                    StatisticsService.HighlightAnomalies(result);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "统计", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("切换图纸统计时出错：" + ex.Message, "统计", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ReloadCurrentDrawingStatistics()
        {
            if (_rule == null)
            {
                MessageBox.Show("缺少识别规则，无法重新读取。", "重新读取", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                var service = new StatisticsService(_rule);
                var result = service.Run();
                SetResult(result);
                FillDrawingComboBox();
                if (result.Anomalies != null && result.Anomalies.Count > 0)
                    StatisticsService.HighlightAnomalies(result);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "重新读取", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("重新读取图纸时出错：" + ex.Message, "重新读取", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void ApplyGridStyle()
        {
            ConfigureGrid(dgvDetail, isAnomaly: false);
            ConfigureGrid(dgvAnomaly, isAnomaly: true);
        }

        private void ConfigureGrid(DataGridView grid, bool isAnomaly)
        {
            if (grid == null) return;

            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToOrderColumns = true;
            grid.ReadOnly = true;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;

            grid.RowHeadersVisible = false;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Color.FromArgb(230, 230, 230);

            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(245, 245, 245);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(40, 40, 40);
            grid.ColumnHeadersDefaultCellStyle.Font = UiFontProvider.CreateFont(9F, FontStyle.Bold);
            grid.ColumnHeadersHeight = ScalePx(34);
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

            grid.DefaultCellStyle.Font = UiFontProvider.CreateFont(9F, FontStyle.Regular);
            grid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 235, 252);
            grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(20, 20, 20);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 250, 250);

            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.AutoSizeRowsMode = isAnomaly ? DataGridViewAutoSizeRowsMode.DisplayedCells : DataGridViewAutoSizeRowsMode.None;
            grid.DefaultCellStyle.WrapMode = isAnomaly ? DataGridViewTriState.True : DataGridViewTriState.False;

            if (!isAnomaly)
                ApplyDetailGridGroupedSortSetup(grid);
        }

        /// <summary>列头可排序，但由自定义逻辑按「主行+附带行」成簇排序。</summary>
        private static void ApplyDetailGridGroupedSortSetup(DataGridView grid)
        {
            if (grid?.Columns == null) return;
            foreach (DataGridViewColumn col in grid.Columns)
            {
                col.SortMode = string.Equals(col.Name, "colSelected", StringComparison.Ordinal)
                    ? DataGridViewColumnSortMode.NotSortable
                    : DataGridViewColumnSortMode.Programmatic;
            }
        }

        private int ScalePx(int value)
        {
            return (int)Math.Round(value * _uiScale);
        }

        private float ResolveUiScale()
        {
            try
            {
                using (var g = CreateGraphics())
                {
                    var scale = g.DpiX / 96F;
                    if (scale > 0.1F)
                        return scale;
                }
            }
            catch
            {
                // Ignore and use default fallback.
            }

            return 1F;
        }

        private void SetGridHeaders()
        {
            AddIndexColumn(dgvDetail);
            AddIndexColumn(dgvAnomaly);

            EnsureDetailGridColumnsReplaceCoordsWithConfigs();
            EnsureDetailSelectionColumn();
            EnsureDetailAreaColumn();

            TrySetHeaders(dgvDetail, new[]
            {
                "选", "序号", "区域", "设备名称", "型号", "数量", "设备宽", "设备长", "驱动数",
                "电机型号", "电机编号", "设备编号", "物料编码", "物料名称", "物料规格"
            });
            ApplyCustomDynamicColumnHeaders();
            HideDetailObsoleteColumns();
            TrySetHeaders(dgvAnomaly, new[]
            {
                "序号", "设备类型", "图元/块名", "异常说明"
            });

            if (dgvDetail?.Columns != null && dgvDetail.Columns.Count >= 10)
            {
                for (var i = 0; i < dgvDetail.Columns.Count; i++)
                    dgvDetail.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

                SetColumnFillWeight("colSelected", 3);
                SetColumnFillWeight("colIndex", 5);
                SetColumnFillWeight("colArea", 6);
                SetColumnFillWeight("dataGridViewTextBoxColumn4", 18);
                SetColumnFillWeight("colCustomDynamic1", 12);
                SetColumnFillWeight("colCustomDynamic2", 12);
                SetColumnFillWeight("colDeviceNumber", 10);
                SetColumnFillWeight("colMaterialCode", 12);
                SetColumnFillWeight("colMaterialName", 14);
                SetColumnFillWeight("colMaterialSpec", 14);

                foreach (DataGridViewColumn col in dgvDetail.Columns)
                    col.ReadOnly = !string.Equals(col.Name, "colSelected", StringComparison.Ordinal)
                                   && !string.Equals(col.Name, "colDeviceNumber", StringComparison.Ordinal);
                if (dgvDetail.Columns.Contains("colCustomDynamic1"))
                    dgvDetail.Columns["colCustomDynamic1"].ReadOnly = true;
                if (dgvDetail.Columns.Contains("colCustomDynamic2"))
                    dgvDetail.Columns["colCustomDynamic2"].ReadOnly = true;
                dgvDetail.ReadOnly = false;
            }

            if (dgvAnomaly?.Columns != null && dgvAnomaly.Columns.Count >= 4)
            {
                for (var i = 0; i < dgvAnomaly.Columns.Count; i++)
                    dgvAnomaly.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvAnomaly.Columns[0].FillWeight = 5;
                dgvAnomaly.Columns[1].FillWeight = 18;
                dgvAnomaly.Columns[2].FillWeight = 22;
                dgvAnomaly.Columns[3].FillWeight = 55;
            }
        }

        private void ApplyCustomDynamicColumnHeaders()
        {
            if (dgvDetail?.Columns == null) return;
            var cols = _rule?.CustomBlockPropertyColumns;
            if (cols == null) return;
            if (dgvDetail.Columns.Contains("colCustomDynamic1") && cols.Count > 0 && !string.IsNullOrWhiteSpace(cols[0].HeaderText))
                dgvDetail.Columns["colCustomDynamic1"].HeaderText = cols[0].HeaderText.Trim();
            if (dgvDetail.Columns.Contains("colCustomDynamic2") && cols.Count > 1 && !string.IsNullOrWhiteSpace(cols[1].HeaderText))
                dgvDetail.Columns["colCustomDynamic2"].HeaderText = cols[1].HeaderText.Trim();
        }

        /// <summary>隐藏明细表中不再展示的列（型号、数量、设备宽/长、驱动数）；数据仍写入行，供 Excel 等使用。</summary>
        private void HideDetailObsoleteColumns()
        {
            if (dgvDetail?.Columns == null) return;
            foreach (var name in new[]
            {
                "dataGridViewTextBoxColumn5", "dataGridViewTextBoxColumn6",
                "dataGridViewTextBoxColumn7", "dataGridViewTextBoxColumn8",
                "dataGridViewTextBoxColumn9"
            })
            {
                if (dgvDetail.Columns.Contains(name))
                    dgvDetail.Columns[name].Visible = false;
            }
        }

        private string GetCustomDynamicColumnHeaderBase(int columnIndex, string fallback)
        {
            var cols = _rule?.CustomBlockPropertyColumns;
            if (cols != null && columnIndex >= 0 && columnIndex < cols.Count &&
                cols[columnIndex] != null && !string.IsNullOrWhiteSpace(cols[columnIndex].HeaderText))
                return cols[columnIndex].HeaderText.Trim();
            return fallback;
        }

        /// <summary>按当前筛选结果更新表头中的已填数量（按电机台数统计）。</summary>
        private void UpdateDetailColumnFillHeaders(IReadOnlyList<EquipmentModel> rows)
        {
            if (dgvDetail?.Columns == null) return;
            var list = rows ?? Array.Empty<EquipmentModel>();
            var totalMotors = MotorRuleConfigService.CountTotalMotorSlots(list);
            string Format(string title, int filled, int total) =>
                string.Format("{0} ({1}/{2})", title, filled, total);

            var filledModels = 0;
            var filledNumbers = 0;
            foreach (var d in list)
            {
                var slots = MotorRuleConfigService.ResolveMotorSlotCount(d);
                for (var i = 0; i < slots; i++)
                {
                    if (MotorRuleConfigService.IsMotorModelFilled(d.CustomConfig1, i)) filledModels++;
                    if (MotorRuleConfigService.IsMotorMaterialFilled(d.CustomConfig1, i)) filledNumbers++;
                }
            }

            if (dgvDetail.Columns.Contains("colCustomDynamic1"))
                dgvDetail.Columns["colCustomDynamic1"].HeaderText =
                    Format(GetCustomDynamicColumnHeaderBase(0, "电机型号"), filledModels, totalMotors);
            if (dgvDetail.Columns.Contains("colCustomDynamic2"))
                dgvDetail.Columns["colCustomDynamic2"].HeaderText =
                    Format(GetCustomDynamicColumnHeaderBase(1, "电机编号"), filledNumbers, totalMotors);
            if (dgvDetail.Columns.Contains("colMaterialCode"))
                dgvDetail.Columns["colMaterialCode"].HeaderText =
                    Format("物料编码", list.Count(d => !string.IsNullOrWhiteSpace(d.MaterialCode)), list.Count);
        }

        private void RefreshDetailFillHeaders()
        {
            if (_result?.Details == null)
            {
                UpdateDetailColumnFillHeaders(Array.Empty<EquipmentModel>());
                return;
            }
            UpdateDetailColumnFillHeaders(GetFilteredDetails().ToList());
        }

        private void EnsureDetailGridColumnsReplaceCoordsWithConfigs()
        {
            var g = dgvDetail;
            if (g?.Columns == null) return;

            while (g.Columns.Contains("colCustomDynamic1"))
                g.Columns.Remove(g.Columns["colCustomDynamic1"]);
            while (g.Columns.Contains("colCustomDynamic2"))
                g.Columns.Remove(g.Columns["colCustomDynamic2"]);

            if (g.Columns.Count == 9)
            {
                g.Columns.RemoveAt(8);
                g.Columns.RemoveAt(7);
            }
            else
            {
                for (var i = g.Columns.Count - 1; i >= 0; i--)
                {
                    var h = (g.Columns[i].HeaderText ?? "").Trim();
                    if (string.Equals(h, "x坐标", StringComparison.Ordinal) ||
                        string.Equals(h, "y坐标", StringComparison.Ordinal))
                        g.Columns.RemoveAt(i);
                }
            }

            if (!g.Columns.Contains("colDeviceNumber"))
            {
                g.Columns.Add(new DataGridViewTextBoxColumn
                {
                    Name = "colDeviceNumber",
                    HeaderText = "设备编号",
                    MinimumWidth = 80,
                    Width = ScalePx(90)
                });
            }

            if (!g.Columns.Contains("colMaterialCode"))
            {
                g.Columns.Add(new DataGridViewTextBoxColumn
                {
                    Name = "colMaterialCode",
                    HeaderText = "物料编码",
                    MinimumWidth = ScalePx(110),
                    Width = ScalePx(128),
                    ReadOnly = true
                });
            }
            if (!g.Columns.Contains("colMaterialName"))
            {
                g.Columns.Add(new DataGridViewTextBoxColumn
                {
                    Name = "colMaterialName",
                    HeaderText = "物料名称",
                    MinimumWidth = ScalePx(120),
                    Width = ScalePx(150),
                    ReadOnly = true
                });
            }
            if (!g.Columns.Contains("colMaterialSpec"))
            {
                g.Columns.Add(new DataGridViewTextBoxColumn
                {
                    Name = "colMaterialSpec",
                    HeaderText = "物料规格",
                    MinimumWidth = ScalePx(110),
                    Width = ScalePx(140),
                    ReadOnly = true
                });
            }

            if (g.Columns.Contains("colCustomDynamic1")) return;

            var deviceIdx = g.Columns["colDeviceNumber"].Index;
            var text1 = new DataGridViewTextBoxColumn
            {
                Name = "colCustomDynamic1",
                HeaderText = "电机型号",
                MinimumWidth = ScalePx(72),
                Width = ScalePx(96),
                ReadOnly = true
            };
            var text2 = new DataGridViewTextBoxColumn
            {
                Name = "colCustomDynamic2",
                HeaderText = "电机编号",
                MinimumWidth = ScalePx(72),
                Width = ScalePx(96),
                ReadOnly = true
            };
            g.Columns.Insert(deviceIdx, text2);
            g.Columns.Insert(deviceIdx, text1);
            ApplyDetailGridGroupedSortSetup(g);
        }

        private void EnsureDetailSelectionColumn()
        {
            var g = dgvDetail;
            if (g?.Columns == null || g.Columns.Contains("colSelected")) return;
            var col = new DataGridViewCheckBoxColumn
            {
                Name = "colSelected",
                HeaderText = "",
                MinimumWidth = ScalePx(34),
                Width = ScalePx(42),
                FillWeight = 3,
                ReadOnly = false,
                TrueValue = true,
                FalseValue = false,
                IndeterminateValue = false,
                ThreeState = false,
                ValueType = typeof(bool)
            };
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            col.DefaultCellStyle.NullValue = false;
            g.Columns.Insert(0, col);
        }

        private void EnsureDetailAreaColumn()
        {
            var g = dgvDetail;
            if (g?.Columns == null || g.Columns.Contains("colArea")) return;
            var col = new DataGridViewTextBoxColumn
            {
                Name = "colArea",
                HeaderText = "区域",
                MinimumWidth = ScalePx(48),
                Width = ScalePx(58),
                ReadOnly = true
            };
            var insertAt = g.Columns.Contains("colIndex") ? g.Columns["colIndex"].Index + 1 : 0;
            g.Columns.Insert(insertAt, col);
        }

        private void EnsureDetailCheckboxCell(DataGridViewRow row)
        {
            if (row == null || dgvDetail?.Columns == null || !dgvDetail.Columns.Contains("colSelected")) return;
            var idx = dgvDetail.Columns["colSelected"].Index;
            if (!(row.Cells[idx] is DataGridViewCheckBoxCell))
                row.Cells[idx] = new DataGridViewCheckBoxCell();
            row.Cells[idx].Value = false;
            row.Cells[idx].ReadOnly = false;
        }

        private static void AddIndexColumn(DataGridView grid)
        {
            if (grid?.Columns == null) return;
            if (grid.Columns.Contains("colIndex")) return;
            var col = new DataGridViewTextBoxColumn
            {
                Name = "colIndex",
                HeaderText = "序号",
                ReadOnly = true,
                MinimumWidth = 44,
                Width = 44
            };
            var insertAt = grid.Columns.Contains("colSelected") ? grid.Columns["colSelected"].Index + 1 : 0;
            grid.Columns.Insert(insertAt, col);
        }

        private static void TrySetHeaders(DataGridView grid, string[] headers)
        {
            if (grid?.Columns == null || headers == null) return;
            var count = Math.Min(grid.Columns.Count, headers.Length);
            for (var i = 0; i < count; i++)
                grid.Columns[i].HeaderText = headers[i];
        }

        private void BindData()
        {
            if (_result == null) return;

            _isBinding = true;
            try
            {
                lblDrawing.Text = "图纸： " + (_result.DrawingName ?? "");
                lblTime.Text = "统计时间： " + _result.StatTime.ToString("yyyy-MM-dd HH:mm:ss");
                lblSummary.Text = string.Format("共 {0} 条明细，{1} 条异常。",
                    _result.Details?.Count ?? 0, _result.Anomalies?.Count ?? 0);

                RefreshAreaFilterOptions();
                var filteredDetails = GetFilteredDetails().ToList();
                if (_lblDetailFilterStatus != null)
                    _lblDetailFilterStatus.Text = string.Format("显示 {0}/{1}", filteredDetails.Count, _result.Details?.Count ?? 0);

                dgvDetail.Rows.Clear();
                if (filteredDetails.Count > 0)
                {
                    var index = 1;
                    foreach (var d in filteredDetails)
                    {
                        MotorRuleConfigService.MigrateEquipmentMaterialToMotor0(d);
                        AddMainEquipmentDetailRow(d, ref index);
                        if (ShouldShowMotorSubRows(d))
                        {
                            var slotCount = MotorRuleConfigService.ResolveMotorSlotCount(d);
                            for (var m = 1; m < slotCount; m++)
                                AddMotorSubDetailRow(d, m, ref index);
                        }
                    }
                }

                EnsureAllMotorSubRowsContiguous();
                ApplyDetailGridGroupedSortSetup(dgvDetail);
                ClearDetailSortGlyphs();

                UpdateDetailColumnFillHeaders(filteredDetails);

                dgvAnomaly.Rows.Clear();
                if (_result.Anomalies != null)
                {
                    var index = 1;
                    foreach (var a in _result.Anomalies)
                    {
                        var uiDriveA = (a.DriveCountText ?? "").Replace("左驱", "单驱").Replace("右驱", "单驱");
                        var rowIndex = dgvAnomaly.Rows.Add(
                            index++, EquipmentModel.FormatEquipmentDisplayName(a.EquipmentType, uiDriveA, a.DriveCount, stripNkPrefix: false), a.BlockOrEntityName, a.AnomalyMessage);
                        dgvAnomaly.Rows[rowIndex].Tag = a;
                    }
                }
            }
            finally
            {
                _isBinding = false;
                _lastCadSelectionSignature = "";
            }

            if (dgvDetail.Rows.Count > 0)
                SyncCurrentEquipmentFromRow(dgvDetail.Rows[0]);
            else
                UpdateSelectedEquipmentCard(null);
        }

        private void AddMainEquipmentDetailRow(EquipmentModel d, ref int index)
        {
            var uiDrive = (d.DriveCountText ?? "").Replace("左驱", "单驱").Replace("右驱", "单驱");
            var rowIndex = dgvDetail.Rows.Add(
                false,
                index++,
                GetEquipmentArea(d),
                EquipmentModel.FormatEquipmentDisplayName(d.EquipmentType, uiDrive, d.DriveCount, stripNkPrefix: false),
                EquipmentModel.GetModelForDisplay(d),
                d.Quantity,
                d.EquipmentWidth.HasValue ? (object)d.EquipmentWidth.Value : null,
                d.EquipmentLength.HasValue ? (object)d.EquipmentLength.Value : null,
                (object)(d.DriveCountText ?? ""),
                MotorRuleConfigService.BuildModelSummaryForMotor(d.CustomConfig1, 0),
                MotorRuleConfigService.FormatMotorNumberForMotor(d.CustomConfig1, 0),
                d.DeviceNumber ?? "",
                d.MaterialCode ?? "",
                d.MaterialName ?? "",
                d.MaterialSpecification ?? "");
            var row = dgvDetail.Rows[rowIndex];
            row.Tag = DetailRowContext.Main(d);
            EnsureDetailCheckboxCell(row);
        }

        private void AddMotorSubDetailRow(EquipmentModel d, int motorIndex, ref int index)
        {
            var rowIndex = dgvDetail.Rows.Add(
                false,
                "",
                "",
                "  └ " + MotorRuleConfigService.GetMotorLabel(motorIndex),
                "",
                null,
                null,
                null,
                "",
                MotorRuleConfigService.BuildModelSummaryForMotor(d.CustomConfig1, motorIndex),
                MotorRuleConfigService.FormatMotorNumberForMotor(d.CustomConfig1, motorIndex),
                "",
                "",
                "",
                "");
            var row = dgvDetail.Rows[rowIndex];
            row.Tag = DetailRowContext.MotorSub(d, motorIndex);
            ApplyMotorSubRowStyle(row);
        }

        private static void ApplyMotorSubRowStyle(DataGridViewRow row)
        {
            if (row == null) return;
            row.DefaultCellStyle.BackColor = Color.FromArgb(248, 248, 252);
            row.DefaultCellStyle.ForeColor = Color.FromArgb(60, 60, 60);
            foreach (DataGridViewCell cell in row.Cells)
                cell.ReadOnly = true;
        }

        /// <summary>仅 CAD 主设备行展开电机附带行；ParentMainName 轨道附件等不参与。</summary>
        private static bool ShouldShowMotorSubRows(EquipmentModel d) =>
            d != null && string.IsNullOrWhiteSpace(d.ParentMainName);

        private void RebuildMotorSubRowsForEquipment(EquipmentModel equipment)
        {
            if (equipment == null || dgvDetail?.Rows == null) return;

            var mainIndex = -1;
            for (var i = 0; i < dgvDetail.Rows.Count; i++)
            {
                var ctx = DetailRowContext.FromTag(dgvDetail.Rows[i].Tag);
                if (ctx?.Equipment == equipment && ctx.MotorIndex == 0)
                {
                    mainIndex = i;
                    break;
                }
            }
            if (mainIndex < 0) return;

            RemoveMotorSubRowsForEquipment(equipment);

            RefreshMotorRowCells(dgvDetail.Rows[mainIndex], DetailRowContext.Main(equipment));

            if (!ShouldShowMotorSubRows(equipment)) return;

            var slotCount = MotorRuleConfigService.ResolveMotorSlotCount(equipment);

            for (var m = 1; m < slotCount; m++)
            {
                var insertAt = mainIndex + m;
                dgvDetail.Rows.Insert(insertAt, 1);
                var row = dgvDetail.Rows[insertAt];
                row.Tag = DetailRowContext.MotorSub(equipment, m);
                if (dgvDetail.Columns.Contains("colSelected"))
                    row.Cells["colSelected"].Value = false;
                SetCellValueIfColumnExists(row, "colIndex", "");
                SetCellValueIfColumnExists(row, "colArea", "");
                SetCellValueIfColumnExists(row, "colEquipmentName", "  └ " + MotorRuleConfigService.GetMotorLabel(m));
                SetCellValueIfColumnExists(row, "colModel", "");
                SetCellValueIfColumnExists(row, "colDeviceNumber", "");
                SetCellValueIfColumnExists(row, "colMaterialCode", "");
                SetCellValueIfColumnExists(row, "colMaterialName", "");
                SetCellValueIfColumnExists(row, "colMaterialSpec", "");
                RefreshMotorRowCells(row, DetailRowContext.MotorSub(equipment, m));
                ApplyMotorSubRowStyle(row);
            }
        }

        /// <summary>移除表格中该设备所有电机附带行（含因误排序跑到主行前的行）。</summary>
        private void RemoveMotorSubRowsForEquipment(EquipmentModel equipment)
        {
            if (equipment == null || dgvDetail?.Rows == null) return;
            for (var i = dgvDetail.Rows.Count - 1; i >= 0; i--)
            {
                var ctx = DetailRowContext.FromTag(dgvDetail.Rows[i].Tag);
                if (ctx?.Equipment == equipment && ctx.IsMotorSubRow)
                    dgvDetail.Rows.RemoveAt(i);
            }
        }

        /// <summary>校正全部电机附带行：紧跟各自主行，不参与全局排序。</summary>
        private void EnsureAllMotorSubRowsContiguous()
        {
            if (dgvDetail?.Rows == null || dgvDetail.Rows.Count == 0) return;

            var equipments = new List<EquipmentModel>();
            foreach (DataGridViewRow row in dgvDetail.Rows)
            {
                var ctx = DetailRowContext.FromTag(row.Tag);
                if (ctx?.Equipment == null || ctx.MotorIndex != 0) continue;
                if (!ShouldShowMotorSubRows(ctx.Equipment)) continue;
                if (equipments.Any(e => ReferenceEquals(e, ctx.Equipment))) continue;
                equipments.Add(ctx.Equipment);
            }

            foreach (var eq in equipments)
                RebuildMotorSubRowsForEquipment(eq);
        }

        private void DgvDetail_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (_isBinding || e.ColumnIndex < 0 || e.ColumnIndex >= dgvDetail.Columns.Count) return;

            var col = dgvDetail.Columns[e.ColumnIndex];
            if (string.Equals(col.Name, "colSelected", StringComparison.Ordinal)) return;

            if (string.Equals(_detailSortColumnName, col.Name, StringComparison.Ordinal))
                _detailSortAscending = !_detailSortAscending;
            else
            {
                _detailSortColumnName = col.Name;
                _detailSortAscending = true;
            }

            SortDetailGridGrouped(_detailSortColumnName, _detailSortAscending);
            UpdateDetailSortGlyphs();
        }

        /// <summary>按主行单元格值排序；电机附带行与 ParentMainName 附带行整簇跟随主行。</summary>
        private void SortDetailGridGrouped(string columnName, bool ascending)
        {
            if (dgvDetail?.Rows == null || dgvDetail.Rows.Count <= 1) return;
            if (string.IsNullOrEmpty(columnName) || !dgvDetail.Columns.Contains(columnName)) return;

            var colIndex = dgvDetail.Columns[columnName].Index;
            var clusters = BuildDetailRowClusters();
            if (clusters.Count <= 1) return;

            clusters.Sort((a, b) =>
            {
                var va = a.Count > 0 ? a[0].Cells[colIndex].Value : null;
                var vb = b.Count > 0 ? b[0].Cells[colIndex].Value : null;
                var cmp = CompareDetailGridCellValues(va, vb);
                return ascending ? cmp : -cmp;
            });

            var ordered = clusters.SelectMany(c => c).ToList();
            dgvDetail.SuspendLayout();
            try
            {
                foreach (var row in ordered)
                    dgvDetail.Rows.Remove(row);
                foreach (var row in ordered)
                    dgvDetail.Rows.Add(row);
            }
            finally
            {
                dgvDetail.ResumeLayout();
            }

            EnsureAllMotorSubRowsContiguous();
        }

        /// <summary>将明细表行拆成排序簇：主行 + 紧随的电机附带行 / ParentMainName 附带行。</summary>
        private List<List<DataGridViewRow>> BuildDetailRowClusters()
        {
            var clusters = new List<List<DataGridViewRow>>();
            List<DataGridViewRow> current = null;

            foreach (DataGridViewRow row in dgvDetail.Rows)
            {
                if (IsDetailClusterAnchorRow(row))
                {
                    current = new List<DataGridViewRow> { row };
                    clusters.Add(current);
                }
                else if (current != null)
                    current.Add(row);
                else
                    clusters.Add(new List<DataGridViewRow> { row });
            }

            return clusters;
        }

        private static bool IsDetailClusterAnchorRow(DataGridViewRow row)
        {
            var ctx = DetailRowContext.FromTag(row?.Tag);
            if (ctx == null) return true;
            if (ctx.IsMotorSubRow) return false;
            if (!string.IsNullOrWhiteSpace(ctx.Equipment?.ParentMainName)) return false;
            return true;
        }

        private static int CompareDetailGridCellValues(object a, object b)
        {
            if (a == null && b == null) return 0;
            if (a == null || a == DBNull.Value) return -1;
            if (b == null || b == DBNull.Value) return 1;

            if (a is bool ba && b is bool bb)
                return ba.CompareTo(bb);

            if (a is IComparable ca && a.GetType() == b.GetType())
            {
                try { return ca.CompareTo(b); }
                catch { /* fall through */ }
            }

            var sa = Convert.ToString(a) ?? "";
            var sb = Convert.ToString(b) ?? "";
            if (double.TryParse(sa, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.CurrentCulture, out var da) &&
                double.TryParse(sb, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.CurrentCulture, out var db))
                return da.CompareTo(db);

            return string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
        }

        private void UpdateDetailSortGlyphs()
        {
            if (dgvDetail?.Columns == null) return;
            foreach (DataGridViewColumn col in dgvDetail.Columns)
            {
                if (string.Equals(col.Name, _detailSortColumnName, StringComparison.Ordinal))
                {
                    col.HeaderCell.SortGlyphDirection = _detailSortAscending
                        ? SortOrder.Ascending
                        : SortOrder.Descending;
                }
                else
                    col.HeaderCell.SortGlyphDirection = SortOrder.None;
            }
        }

        private void ClearDetailSortGlyphs()
        {
            _detailSortColumnName = null;
            _detailSortAscending = true;
            if (dgvDetail?.Columns == null) return;
            foreach (DataGridViewColumn col in dgvDetail.Columns)
                col.HeaderCell.SortGlyphDirection = SortOrder.None;
        }

        private void RefreshMotorRowCells(DataGridViewRow row, DetailRowContext ctx)
        {
            if (row == null || ctx?.Equipment == null) return;
            SetCellValueIfColumnExists(row, "colCustomDynamic1",
                MotorRuleConfigService.BuildModelSummaryForMotor(ctx.Equipment.CustomConfig1, ctx.MotorIndex));
            SetCellValueIfColumnExists(row, "colCustomDynamic2",
                MotorRuleConfigService.FormatMotorNumberForMotor(ctx.Equipment.CustomConfig1, ctx.MotorIndex));
            if (!ctx.IsMotorSubRow)
            {
                SetCellValueIfColumnExists(row, "colMaterialCode", ctx.Equipment.MaterialCode ?? "");
                SetCellValueIfColumnExists(row, "colMaterialName", ctx.Equipment.MaterialName ?? "");
                SetCellValueIfColumnExists(row, "colMaterialSpec", ctx.Equipment.MaterialSpecification ?? "");
            }
        }

        private void RefreshAllMotorRowsForEquipment(EquipmentModel equipment)
        {
            if (equipment == null || dgvDetail?.Rows == null) return;
            RebuildMotorSubRowsForEquipment(equipment);
        }

        private IEnumerable<EquipmentModel> GetFilteredDetails()
        {
            var source = _result?.Details == null
                ? Enumerable.Empty<EquipmentModel>()
                : DetailDisplayOrder.OrderForUi(_result.Details);

            var area = (_cmbAreaFilter?.SelectedItem as string ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(area) && area != "全部")
            {
                source = source.Where(d =>
                    string.Equals(GetEquipmentArea(d), area, StringComparison.OrdinalIgnoreCase));
            }

            var keyword = (_txtDetailFilter?.Text ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                var searchColumn = GetSelectedDetailSearchColumn();
                source = FilterDetailsPreservingAccessoryClusters(source, keyword, searchColumn);
            }

            return source;
        }

        private DetailSearchColumn GetSelectedDetailSearchColumn()
        {
            if (_cmbDetailSearchColumn == null || _cmbDetailSearchColumn.SelectedIndex < 0)
                return DetailSearchColumn.All;
            switch (_cmbDetailSearchColumn.SelectedIndex)
            {
                case 1: return DetailSearchColumn.EquipmentName;
                case 2: return DetailSearchColumn.MotorNumber;
                case 3: return DetailSearchColumn.MotorModel;
                case 4: return DetailSearchColumn.MaterialName;
                case 5: return DetailSearchColumn.MaterialCode;
                default: return DetailSearchColumn.All;
            }
        }

        /// <summary>关键字筛选时保持「主行 + ParentMainName 附带行」成簇，避免附带行与主行分离。</summary>
        private IEnumerable<EquipmentModel> FilterDetailsPreservingAccessoryClusters(
            IEnumerable<EquipmentModel> source,
            string keyword,
            DetailSearchColumn searchColumn)
        {
            var list = source?.ToList() ?? new List<EquipmentModel>();
            if (list.Count == 0) return list;

            var included = new HashSet<EquipmentModel>();
            for (var i = 0; i < list.Count; i++)
            {
                var d = list[i];
                if (!string.IsNullOrWhiteSpace(d.ParentMainName)) continue;
                if (!EquipmentMatchesKeyword(d, keyword, searchColumn)) continue;

                included.Add(d);
                var mainName = EquipmentModel.FormatEquipmentDisplayName(
                    d.EquipmentType, d.DriveCountText, d.DriveCount, stripNkPrefix: true);
                for (var j = i + 1; j < list.Count; j++)
                {
                    var next = list[j];
                    if (!IsTrackAccessoryRowOf(next, mainName)) break;
                    included.Add(next);
                }
            }

            return list.Where(included.Contains);
        }

        private static bool IsTrackAccessoryRowOf(EquipmentModel row, string mainName)
        {
            if (row == null || string.IsNullOrWhiteSpace(mainName)) return false;
            if (string.IsNullOrWhiteSpace(row.ParentMainName)) return false;
            if (!string.Equals(row.ParentMainName.Trim(), mainName, StringComparison.Ordinal)) return false;
            if (row.LabelBlockId != null) return false;
            if (row.PositionX.HasValue || row.PositionY.HasValue) return false;
            if (row.EntityId != null) return false;
            return true;
        }

        private void RefreshAreaFilterOptions()
        {
            if (_cmbAreaFilter == null || _result?.Details == null) return;
            var selected = (_cmbAreaFilter.SelectedItem as string) ?? "全部";
            var areas = _result.Details
                .Select(GetEquipmentArea)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _suppressAreaFilterChange = true;
            try
            {
                _cmbAreaFilter.Items.Clear();
                _cmbAreaFilter.Items.Add("全部");
                foreach (var area in areas)
                    _cmbAreaFilter.Items.Add(area);

                var idx = _cmbAreaFilter.Items.IndexOf(selected);
                _cmbAreaFilter.SelectedIndex = idx >= 0 ? idx : 0;
            }
            finally
            {
                _suppressAreaFilterChange = false;
            }
        }

        private static string GetEquipmentArea(EquipmentModel equipment)
        {
            var number = (equipment?.DeviceNumber ?? "").Trim();
            if (string.IsNullOrWhiteSpace(number)) return "";
            foreach (var ch in number)
            {
                if (char.IsLetterOrDigit(ch))
                    return char.ToUpperInvariant(ch).ToString();
            }
            return "";
        }

        private static bool EquipmentMatchesKeyword(EquipmentModel d, string keyword, DetailSearchColumn column)
        {
            if (d == null || string.IsNullOrWhiteSpace(keyword)) return true;
            var kw = keyword.Trim();

            bool Contains(string text) =>
                !string.IsNullOrWhiteSpace(text) &&
                text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;

            switch (column)
            {
                case DetailSearchColumn.EquipmentName:
                    return Contains(GetDetailSearchEquipmentName(d));
                case DetailSearchColumn.MotorNumber:
                    return AnyConfiguredMotorTextMatches(d, kw, i =>
                        MotorRuleConfigService.FormatMotorNumberForMotor(d.CustomConfig1, i));
                case DetailSearchColumn.MotorModel:
                    return AnyConfiguredMotorTextMatches(d, kw, i =>
                        MotorRuleConfigService.BuildModelSummaryForMotor(d.CustomConfig1, i));
                case DetailSearchColumn.MaterialName:
                    return Contains(d.MaterialName);
                case DetailSearchColumn.MaterialCode:
                    return Contains(d.MaterialCode);
                case DetailSearchColumn.All:
                default:
                    if (Contains(GetDetailSearchEquipmentName(d))) return true;
                    if (Contains(d.MaterialCode)) return true;
                    if (Contains(d.MaterialName)) return true;
                    if (AnyConfiguredMotorTextMatches(d, kw, i =>
                            MotorRuleConfigService.BuildModelSummaryForMotor(d.CustomConfig1, i)))
                        return true;
                    return AnyConfiguredMotorTextMatches(d, kw, i =>
                        MotorRuleConfigService.FormatMotorNumberForMotor(d.CustomConfig1, i));
            }
        }

        private static string GetDetailSearchEquipmentName(EquipmentModel d) =>
            EquipmentModel.FormatEquipmentDisplayName(
                d?.EquipmentType, d?.DriveCountText, d?.DriveCount, stripNkPrefix: false);

        private static bool AnyConfiguredMotorTextMatches(
            EquipmentModel d, string keyword, Func<int, string> getMotorText)
        {
            if (d == null || getMotorText == null || string.IsNullOrWhiteSpace(keyword)) return false;
            var kw = keyword.Trim();
            for (var i = 0; i < MotorRuleConfigService.MaxMotorSlotCount; i++)
            {
                if (!EquipmentDetailAttributeSync.IsMotorConfigured(d, i)) continue;
                var text = getMotorText(i) ?? "";
                if (text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private void ExportExcel()
        {
            if (_result == null)
            {
                MessageBox.Show("暂无可导出的统计结果。", "导出 Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 兜底：确保导出时附带生成行也带有继承编号（主编号-子序号）。
            AssignAccessoryDeviceNumbers();

            var defaultName = (_result.DrawingName ?? "统计结果") + "_" + _result.StatTime.ToString("yyyyMMdd_HHmmss") + ".xlsx";
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "Excel 文件 (*.xlsx)|*.xlsx";
                dlg.FileName = defaultName;
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (dlg.ShowDialog() != DialogResult.OK) return;

                try
                {
                    var exporter = new ExcelExporter();
                    var savedPath = exporter.Export(_result, dlg.FileName);
                    MessageBox.Show("导出成功：\n" + savedPath, "导出 Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (System.Exception ex)
                {
                    MessageBox.Show(ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void ExportDrawingDxf()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc?.Database == null)
            {
                MessageBox.Show("当前没有可导出的图纸。", "导出 DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var defaultName = BuildDrawingExportFileName(".dxf");
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "DXF 文件 (*.dxf)|*.dxf";
                dlg.FileName = defaultName;
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (dlg.ShowDialog() != DialogResult.OK) return;

                try
                {
                    DeleteFileIfExists(dlg.FileName);
                    using (doc.LockDocument())
                    {
                        try
                        {
                            doc.Database.DxfOut(dlg.FileName, 16, DwgVersion.AC1027);
                        }
                        catch
                        {
                            doc.Database.DxfOut(dlg.FileName, 16, false);
                        }
                    }

                    if (!IsNonEmptyFile(dlg.FileName))
                    {
                        DeleteFileIfExists(dlg.FileName);
                        ExportDrawingByCom(dlg.FileName, "DXF");
                    }

                    EnsureNonEmptyExportFile(dlg.FileName, "DXF");
                    MessageBox.Show("DXF 导出成功：\n" + dlg.FileName, "导出 DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出 DXF 失败：" + ex.Message, "导出 DXF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void ExportDrawingSvg()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                MessageBox.Show("当前没有可导出的图纸。", "导出 SVG", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var defaultName = BuildDrawingExportFileName(".svg");
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "SVG 文件 (*.svg)|*.svg";
                dlg.FileName = defaultName;
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (dlg.ShowDialog() != DialogResult.OK) return;

                try
                {
                    ExportDrawingByCom(dlg.FileName, "SVG");
                    EnsureNonEmptyExportFile(dlg.FileName, "SVG");
                    MessageBox.Show("SVG 导出成功：\n" + dlg.FileName, "导出 SVG", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "导出 SVG 失败：" + ex.Message + "\n\n如果当前浩辰 CAD 版本未开放 SVG 导出接口，请先导出 DXF，再用 CAD/矢量工具转换为 SVG。",
                        "导出 SVG",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
        }

        private void ExportDrawingByCom(string targetFile, string format)
        {
            var fullPath = Path.GetFullPath(targetFile);
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            DeleteFileIfExists(fullPath);

            var fileWithoutExtension = Path.Combine(
                dir ?? "",
                Path.GetFileNameWithoutExtension(fullPath));

            dynamic cadApp = Application.AcadApplication;
            dynamic cadDoc = cadApp.ActiveDocument;
            dynamic selectionSet = null;
            try
            {
                var selectionName = "WMS_DRAWING_EXPORT_" + DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
                selectionSet = cadDoc.SelectionSets.Add(selectionName);
                selectionSet.Select(5);
                cadDoc.Export(fileWithoutExtension, format, selectionSet);
            }
            finally
            {
                try
                {
                    if (selectionSet != null)
                        selectionSet.Delete();
                }
                catch
                {
                    // Ignore cleanup failures from the CAD COM selection set.
                }
            }

            var generated = Path.ChangeExtension(fileWithoutExtension, "." + format.ToLowerInvariant());
            if (!File.Exists(fullPath) && File.Exists(generated))
            {
                if (!string.Equals(fullPath, generated, StringComparison.OrdinalIgnoreCase))
                    File.Move(generated, fullPath);
            }
        }

        private static bool IsNonEmptyFile(string path)
        {
            try
            {
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureNonEmptyExportFile(string path, string format)
        {
            if (IsNonEmptyFile(path)) return;
            throw new InvalidOperationException("CAD 未生成有效的 " + format + " 文件。");
        }

        private static void DeleteFileIfExists(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            File.Delete(path);
        }

        private string BuildDrawingExportFileName(string extension)
        {
            var drawingName = _result?.DrawingName;
            if (string.IsNullOrWhiteSpace(drawingName))
            {
                var docName = Application.DocumentManager.MdiActiveDocument?.Name;
                drawingName = string.IsNullOrWhiteSpace(docName)
                    ? "当前图纸"
                    : Path.GetFileNameWithoutExtension(docName);
            }

            foreach (var c in Path.GetInvalidFileNameChars())
                drawingName = drawingName.Replace(c, '_');

            return drawingName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + extension;
        }

        private void DgvDetail_CellBeginEdit_CancelMotorColumns(object sender, DataGridViewCellCancelEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= dgvDetail.Rows.Count) return;
            var ctx = DetailRowContext.FromTag(dgvDetail.Rows[e.RowIndex].Tag);
            if (ctx?.IsMotorSubRow == true)
            {
                e.Cancel = true;
                return;
            }
            if (e.ColumnIndex < 0 || e.ColumnIndex >= dgvDetail.Columns.Count) return;
            var name = dgvDetail.Columns[e.ColumnIndex].Name;
            if (string.Equals(name, "colCustomDynamic1", StringComparison.Ordinal) ||
                string.Equals(name, "colCustomDynamic2", StringComparison.Ordinal))
                e.Cancel = true;
        }

        private void DgvDetail_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (_isBinding || !dgvDetail.IsCurrentCellDirty) return;
            var cc = dgvDetail.CurrentCell;
            if (cc == null || cc.RowIndex < 0 || cc.ColumnIndex < 0) return;
            var col = dgvDetail.Columns[cc.ColumnIndex];
            if (col == null || !string.Equals(col.Name, "colSelected", StringComparison.Ordinal)) return;
            try
            {
                dgvDetail.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
            catch
            {
                // ignore
            }
        }

        private void DgvDetail_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (_isBinding || e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (e.RowIndex >= dgvDetail.Rows.Count || e.ColumnIndex >= dgvDetail.Columns.Count) return;
            var colName = dgvDetail.Columns[e.ColumnIndex].Name;
            if (!string.Equals(colName, "colCustomDynamic1", StringComparison.Ordinal) &&
                !string.Equals(colName, "colCustomDynamic2", StringComparison.Ordinal))
                return;

            var row = dgvDetail.Rows[e.RowIndex];
            var ctx = DetailRowContext.FromTag(row.Tag);
            var equipment = ctx?.Equipment;
            if (equipment == null) return;

            var initialTab = string.Equals(colName, "colCustomDynamic2", StringComparison.Ordinal) ? 1 : 0;
            OpenMotorConfigDialog(row, equipment, initialTab, ctx.MotorIndex);
        }

        private void OpenMotorConfigDialog(DataGridViewRow row, EquipmentModel equipment, int initialTab, int initialMotorIndex = 0)
        {
            initialTab = MotorRuleConfigService.ResolveInitialTabForEquipment(
                equipment, _materialApiService, initialTab, initialMotorIndex);
            using (var dlg = new MotorConfigForm(
                equipment, _columnOptionProvider, _materialApiService, initialTab, initialMotorIndex))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
            }

            RefreshAllMotorRowsForEquipment(equipment);
            RefreshDetailFillHeaders();
            WriteMotorConfigsToDrawing(equipment);
        }

        private void RefreshMotorColumnsForEquipment(DataGridViewRow row, EquipmentModel equipment)
        {
            if (equipment == null) return;
            RefreshAllMotorRowsForEquipment(equipment);
        }

        private void WriteMotorConfigsToDrawing(EquipmentModel equipment)
        {
            if (equipment == null) return;
            if (!(equipment.EntityId is ObjectId equipEnt) || equipEnt.IsNull) return;
            try
            {
                StatisticsService.InsertDeviceParamBlockForManualEdit(equipment, equipment.DeviceNumber ?? "", out var matHint);
                if (!string.IsNullOrEmpty(matHint))
                    MessageBox.Show(matHint, "电机配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("写回电机配置失败：" + ex.Message, "电机配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void DgvDetail_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (_isBinding || _result == null || e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (e.RowIndex >= dgvDetail.Rows.Count || e.ColumnIndex >= dgvDetail.Columns.Count) return;

            var colName = dgvDetail.Columns[e.ColumnIndex].Name;
            var row = dgvDetail.Rows[e.RowIndex];

            if (!string.Equals(colName, "colDeviceNumber", StringComparison.Ordinal)) return;
            var ctx = DetailRowContext.FromTag(row.Tag);
            if (ctx?.IsMotorSubRow == true) return;
            var equipment = ctx?.Equipment;
            if (equipment == null) return;

            var value = row.Cells[e.ColumnIndex].Value?.ToString() ?? "";
            equipment.DeviceNumber = value;
            SetCellValueIfColumnExists(row, "colArea", GetEquipmentArea(equipment));
            RefreshAreaFilterOptions();
            RefreshDetailFillHeaders();

            try
            {
                StatisticsService.InsertDeviceParamBlockForManualEdit(equipment, value, out var matHint);
                if (!string.IsNullOrEmpty(matHint))
                    MessageBox.Show(matHint, "编号块", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("实时写回编号失败：" + ex.Message, "设备编号",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SyncCurrentEquipmentFromRow(DataGridViewRow row)
        {
            var ctx = DetailRowContext.FromTag(row?.Tag);
            var equipment = ctx?.Equipment;
            _currentEquipment = equipment;
            UpdateSelectedEquipmentCard(equipment, ctx?.IsMotorSubRow == true);
        }

        private void UpdateSelectedEquipmentCard(EquipmentModel equipment, bool isMotorSubRow = false)
        {
            if (_txtSelectedDeviceInfo == null || _txtSelectedMaterialInfo == null || _lblMaterialStatus == null)
                return;

            if (equipment == null)
            {
                _txtSelectedDeviceInfo.Text = "";
                _txtSelectedMaterialInfo.Text = "";
                if (_lstMaterialResults != null) _lstMaterialResults.Items.Clear();
                _currentMaterialResults.Clear();
                _lblMaterialStatus.Text = "请选择设备后再绑定物料。";
                return;
            }

            _txtSelectedDeviceInfo.Text = string.Format(
                "名称：{0}；型号：{1}；数量：{2}；尺寸：{3} x {4}；编号：{5}",
                EquipmentModel.FormatEquipmentDisplayName(equipment.EquipmentType, equipment.DriveCountText, equipment.DriveCount, stripNkPrefix: false),
                EquipmentModel.GetModelForDisplay(equipment),
                equipment.Quantity,
                equipment.EquipmentWidth.HasValue ? equipment.EquipmentWidth.Value.ToString("0") : "-",
                equipment.EquipmentLength.HasValue ? equipment.EquipmentLength.Value.ToString("0") : "-",
                string.IsNullOrWhiteSpace(equipment.DeviceNumber) ? "—" : equipment.DeviceNumber);

            _txtSelectedMaterialInfo.Text = FormatMaterialDisplayText(equipment.MaterialCode, equipment.MaterialName, equipment.MaterialSpecification);
            _lblMaterialStatus.Text = isMotorSubRow
                ? "当前为电机附带行：设备物料请在主行绑定；电机编号请双击电机列在弹窗中选取。"
                : "当前设备已加载，可查询并写入物料。";
        }

        private static string FormatMaterialDisplayText(string code, string name, string spec)
        {
            var pieces = new List<string>();
            if (!string.IsNullOrWhiteSpace(code)) pieces.Add("编码：" + code.Trim());
            if (!string.IsNullOrWhiteSpace(name)) pieces.Add("名称：" + name.Trim());
            if (!string.IsNullOrWhiteSpace(spec)) pieces.Add("规格：" + spec.Trim());
            return pieces.Count == 0 ? "未绑定物料" : string.Join("；", pieces);
        }

        private void TxtMaterialSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            SearchMaterialCandidates();
        }

        private void SearchMaterialCandidates()
        {
            if (_currentEquipment == null)
            {
                MessageBox.Show("请先在设备明细中选择一行设备。", "物料选择", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var keyword = (_txtMaterialSearch?.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(keyword))
            {
                MessageBox.Show("请输入物料编码、名称或规格关键字。", "物料选择", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                Cursor = Cursors.WaitCursor;
                var items = _materialApiService.SearchMaterials(keyword, 1, 30).ToList();
                _currentMaterialResults = items;
                _lstMaterialResults.Items.Clear();
                foreach (var item in items)
                    _lstMaterialResults.Items.Add(item.DisplayText);

                if (_lstMaterialResults.Items.Count > 0)
                {
                    _lstMaterialResults.SelectedIndex = 0;
                    _lblMaterialStatus.Text = "已匹配 " + _lstMaterialResults.Items.Count + " 条候选物料，请在列表中选择。";
                }
                else
                {
                    _lblMaterialStatus.Text = "未找到匹配物料，请换个关键字。";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("查询物料失败：" + ex.Message, "物料选择", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _lblMaterialStatus.Text = "查询物料失败。";
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void RefreshMaterialResultPreview()
        {
            if (_lstMaterialResults == null) return;
            var idx = _lstMaterialResults.SelectedIndex;
            if (idx < 0 || idx >= _currentMaterialResults.Count) return;
            var item = _currentMaterialResults[idx];
            _lblMaterialStatus.Text = "待写入物料：" + FormatMaterialDisplayText(item.MaterialCode, item.MaterialName, item.Specification);
        }

        private void ApplySelectedMaterial()
        {
            if (_currentEquipment == null)
            {
                MessageBox.Show("请先选择设备。", "物料绑定", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var idx = _lstMaterialResults?.SelectedIndex ?? -1;
            if (idx < 0 || idx >= _currentMaterialResults.Count)
            {
                MessageBox.Show("请先查询并选择一个物料。", "物料绑定", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var item = _currentMaterialResults[idx];
            _currentEquipment.MaterialCode = item.MaterialCode ?? "";
            _currentEquipment.MaterialName = item.MaterialName ?? "";
            _currentEquipment.MaterialSpecification = item.Specification ?? "";

            PersistCurrentEquipmentMaterial();
        }

        private void ClearSelectedMaterial()
        {
            if (_currentEquipment == null)
            {
                MessageBox.Show("请先选择设备。", "物料绑定", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _currentEquipment.MaterialCode = "";
            _currentEquipment.MaterialName = "";
            _currentEquipment.MaterialSpecification = "";
            PersistCurrentEquipmentMaterial();
        }

        private void PersistCurrentEquipmentMaterial()
        {
            if (_currentEquipment == null) return;

            try
            {
                StatisticsService.SaveMaterialBinding(_currentEquipment, out var warning);
                UpdateSelectedEquipmentCard(_currentEquipment);
                UpdateCurrentGridMaterialCells(_currentEquipment);
                ClearMaterialCandidates();
                _lblMaterialStatus.Text = string.IsNullOrWhiteSpace(_currentEquipment.MaterialCode)
                    ? "已清空当前设备的物料绑定。"
                    : "已写入当前设备的物料信息。";
                if (!string.IsNullOrWhiteSpace(warning))
                    MessageBox.Show(warning, "物料绑定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("写入物料失败：" + ex.Message, "物料绑定", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void UpdateCurrentGridMaterialCells(EquipmentModel equipment)
        {
            if (equipment == null || dgvDetail?.Rows == null) return;
            foreach (DataGridViewRow row in dgvDetail.Rows)
            {
                var ctx = DetailRowContext.FromTag(row.Tag);
                if (ctx?.Equipment != equipment || ctx.IsMotorSubRow) continue;
                SetCellValueIfColumnExists(row, "colMaterialCode", equipment.MaterialCode ?? "");
                SetCellValueIfColumnExists(row, "colMaterialName", equipment.MaterialName ?? "");
                SetCellValueIfColumnExists(row, "colMaterialSpec", equipment.MaterialSpecification ?? "");
                RefreshDetailFillHeaders();
                break;
            }
        }

        private void SetColumnFillWeight(string columnName, float weight)
        {
            if (dgvDetail?.Columns == null || !dgvDetail.Columns.Contains(columnName)) return;
            dgvDetail.Columns[columnName].FillWeight = weight;
        }

        private void SetColumnFormat(string columnName, string format)
        {
            if (dgvDetail?.Columns == null || !dgvDetail.Columns.Contains(columnName)) return;
            dgvDetail.Columns[columnName].DefaultCellStyle.Format = format;
        }

        private void ClearMaterialCandidates()
        {
            _currentMaterialResults.Clear();
            if (_lstMaterialResults != null)
                _lstMaterialResults.Items.Clear();
            if (_txtMaterialSearch != null)
                _txtMaterialSearch.Clear();
        }

        private void SetCellValueIfColumnExists(DataGridViewRow row, string columnName, string value)
        {
            if (row == null || dgvDetail?.Columns == null || !dgvDetail.Columns.Contains(columnName)) return;
            row.Cells[dgvDetail.Columns[columnName].Index].Value = value ?? "";
        }

        private void DgvDetail_SelectionChanged(object sender, EventArgs e)
        {
            if (_syncingSelectionFromCad || _isBinding || _result == null) return;
            var row = dgvDetail.CurrentRow;
            if (row == null) return;

            var equipment = DetailRowContext.GetEquipment(row.Tag);
            if (equipment == null) return;

            SyncCurrentEquipmentFromRow(row);
            StatisticsService.HighlightSingle(equipment);
        }

        private void BtnPickDirection_Click(object sender, EventArgs e)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc?.Editor == null)
            {
                MessageBox.Show("当前没有可用的图纸编辑器。", "指定方向", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                Hide();
                System.Windows.Forms.Application.DoEvents();
                if (!NumberingProjectionHelper.TryGetDirectionUnitVector(doc.Editor, out var nx, out var ny))
                {
                    return;
                }
                _projNx = nx;
                _projNy = ny;
                _projDirValid = true;
                _pathValid = false;
                _pathVertices = null;
                UpdateProjectionLabel();
            }
            finally
            {
                Show();
                Activate();
            }
        }

        private void BtnPickPath_Click(object sender, EventArgs e)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc?.Editor == null)
            {
                MessageBox.Show("当前没有可用的图纸编辑器。", "指定路径", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                Hide();
                System.Windows.Forms.Application.DoEvents();
                if (!NumberingPathHelper.TryPickPathPolyline(doc.Editor, out var vertices))
                    return;
                _pathVertices = vertices;
                _pathValid = true;
                _projDirValid = false;
                UpdateProjectionLabel();
            }
            finally
            {
                Show();
                Activate();
            }
        }

        private void UpdateProjectionLabel()
        {
            if (_lblProjDir == null) return;
            var suffix = _chkProjReverse != null && _chkProjReverse.Checked ? "，反向" : "";
            if (_pathValid && _pathVertices != null && _pathVertices.Count >= 2)
            {
                _lblProjDir.Text = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "路径：已指定（{0} 个顶点，长度 {1:F2}）{2}",
                    _pathVertices.Count,
                    NumberingPathHelper.GetTotalPathLength(_pathVertices),
                    suffix);
            }
            else if (_projDirValid)
            {
                _lblProjDir.Text = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "方向：已指定 ({0:F2},{1:F2}){2}",
                    _projNx,
                    _projNy,
                    suffix);
            }
            else
                _lblProjDir.Text = "方向/路径：未指定" + suffix;
        }

        /// <summary>
        /// 自动编号：为 NK 设备分配编号并插入/更新「编号块」（可见属性 PNO）；配置在设备块属性；设备块同步 PNO。
        /// </summary>
        private void AutoNumber()
        {
            if (_result?.Details == null)
            {
                MessageBox.Show("暂无可统计的明细。", "自动编号", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var nkList = _result.Details.Where(NumberingProjectionHelper.IsNkRowForAutoNumber).ToList();
            if (nkList.Count == 0)
            {
                MessageBox.Show("未找到可自动编号的 NK 块。", "自动编号", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var prefix = string.IsNullOrWhiteSpace(_txtNumberPrefix?.Text) ? "A" : _txtNumberPrefix.Text.Trim();
            var confirm = MessageBox.Show(
                string.Format("将按前缀 {0} 重新自动编号。\n已绑编号块设备 {1} 个；编号将写入「编号块」。\n是否继续？",
                    prefix,
                    nkList.Count(d => d.ParamBlockId is ObjectId oid && !oid.IsNull)),
                "自动编号确认",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes)
                return;
            try
            {
                if (_pathValid && _pathVertices != null && _pathVertices.Count >= 2)
                    NumberingPathHelper.SortNkListByPath(nkList, _pathVertices, _chkProjReverse.Checked);
                else if (_projDirValid)
                    NumberingProjectionHelper.SortNkListByProjection(nkList, _projNx, _projNy, _chkProjReverse.Checked);

                for (var i = 0; i < nkList.Count; i++)
                    nkList[i].DeviceNumber = prefix + (i + 1).ToString("D2");
                var maxSuffix = nkList.Count.ToString("D2");

                var inserted = StatisticsService.InsertDeviceParamBlocks(nkList, prefix);
                if (_pathValid && _pathVertices != null && _pathVertices.Count >= 2)
                    NumberingPathHelper.ReorderNkClustersInDetailsByPath(_result.Details, _pathVertices, _chkProjReverse.Checked);
                else if (_projDirValid)
                    NumberingProjectionHelper.ReorderNkClustersInDetails(_result.Details, _projNx, _projNy, _chkProjReverse.Checked);
                AssignAccessoryDeviceNumbers();

                BindData();
                var hint = "编号显示在「编号块」中为 NO.xxx；表格中设备编号为前缀+序号，可修改后点「确认编号」写回。";
                var msg = string.Format(
                    "已更新/插入 {0} 个编号块。每台设备独立编号 {1}01～{1}{2}。{3}",
                    inserted, prefix, maxSuffix, hint);
                MessageBox.Show(msg, "自动编号", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(ex.Message, "自动编号", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("自动编号失败：" + ex.Message, "自动编号", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// 给附带生成行分配编号：继承最近主设备编号并追加 -1、-2...；仅处理无块引用且无坐标的附带行。
        /// 每次调用都会重算并覆盖附带行旧编号，避免自动编号重跑后出现前缀残留。
        /// </summary>
        private void AssignAccessoryDeviceNumbers()
        {
            if (_result?.Details == null || _result.Details.Count == 0) return;

            string currentMain = null;
            var subIndex = 1;
            foreach (var d in _result.Details)
            {
                var num = (d.DeviceNumber ?? "").Trim();
                if (!string.IsNullOrEmpty(num) && IsMainDeviceNumber(num))
                {
                    currentMain = num;
                    subIndex = 1;
                    continue;
                }
                if (string.IsNullOrEmpty(currentMain)) continue;
                if (d.LabelBlockId != null) continue;
                if (d.PositionX.HasValue || d.PositionY.HasValue) continue;

                d.DeviceNumber = currentMain + "-" + subIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                subIndex++;
            }
        }

        private static bool IsMainDeviceNumber(string num)
        {
            if (string.IsNullOrWhiteSpace(num)) return false;
            var i = 0;
            while (i < num.Length && char.IsLetter(num[i])) i++;
            if (i <= 0 || i >= num.Length) return false;
            for (var j = i; j < num.Length; j++)
                if (!char.IsDigit(num[j])) return false;
            return true;
        }

        /// <summary>
        /// 确认编号：将表格中设备编号写回「编号块」可见属性（PNO）及设备块 PNO。
        /// </summary>
        private void ConfirmNumber()
        {
            if (_result?.Details == null || dgvDetail.Rows.Count == 0)
            {
                MessageBox.Show("暂无明细。", "确认编号", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var updated = 0;
            var firstMatHint = (string)null;
            try
            {
                var checkedRows = dgvDetail.Rows
                    .Cast<DataGridViewRow>()
                    .Where(IsDetailRowChecked)
                    .ToList();
                var rowsToWrite = checkedRows.Count > 0
                    ? checkedRows
                    : dgvDetail.Rows.Cast<DataGridViewRow>().ToList();

                foreach (var row in rowsToWrite)
                {
                    var ctx = DetailRowContext.FromTag(row.Tag);
                    if (ctx?.IsMotorSubRow == true) continue;
                    var equipment = ctx?.Equipment;
                    if (equipment == null) continue;
                    if (!(equipment.EntityId is ObjectId eid) || eid.IsNull) continue;
                    var numCell = dgvDetail.Columns.Contains("colDeviceNumber")
                        ? row.Cells[dgvDetail.Columns["colDeviceNumber"].Index]
                        : row.Cells[row.Cells.Count - 1];
                    var value = numCell.Value?.ToString() ?? "";
                    equipment.DeviceNumber = value;
                    StatisticsService.InsertDeviceParamBlockForManualEdit(equipment, value, out var matHint);
                    if (firstMatHint == null && !string.IsNullOrEmpty(matHint))
                        firstMatHint = matHint;
                    updated++;
                }
                var msg = checkedRows.Count > 0
                    ? string.Format("已将勾选的 {0} 行设备编号写回编号块。", updated)
                    : string.Format("已将当前显示的 {0} 行设备编号写回编号块。", updated);
                if (!string.IsNullOrEmpty(firstMatHint))
                    msg += "\r\n\r\n" + firstMatHint;
                MessageBox.Show(msg, "确认编号", MessageBoxButtons.OK,
                    string.IsNullOrEmpty(firstMatHint) ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("写回编号失败：" + ex.Message, "确认编号", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool IsDetailRowChecked(DataGridViewRow row)
        {
            if (row == null || dgvDetail?.Columns == null || !dgvDetail.Columns.Contains("colSelected"))
                return false;
            var value = row.Cells[dgvDetail.Columns["colSelected"].Index].Value;
            return value is bool b && b;
        }

        private void DgvAnomaly_SelectionChanged(object sender, EventArgs e)
        {
            if (_syncingSelectionFromCad || _isBinding || _result == null) return;
            var row = dgvAnomaly.CurrentRow;
            if (row == null) return;

            var equipment = row.Tag as EquipmentModel;
            if (equipment == null)
            {
                var index = row.Index;
                if (index < 0 || index >= _result.Anomalies.Count) return;
                equipment = _result.Anomalies[index];
            }

            StatisticsService.HighlightSingle(equipment);
        }

        private sealed class DocItem
        {
            public string DisplayName { get; set; }
            public Document Doc { get; set; }
        }

        private void dgvDetail_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {

        }

        private void dgvAnomaly_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {

        }

        private void lblAnomaly_Click(object sender, EventArgs e)
        {

        }

        private enum DetailSearchColumn
        {
            All,
            EquipmentName,
            MotorNumber,
            MotorModel,
            MaterialName,
            MaterialCode
        }
    }
}
