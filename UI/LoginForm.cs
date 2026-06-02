using System;
using System.Drawing;
using System.Windows.Forms;
using CadPlugins.Services;

namespace CadPlugins.UI
{
    /// <summary>
    /// 插件登录窗体，支持记住账号、记住密码（仅回填，需用户点击登录）；。
    /// </summary>
    public partial class LoginForm : Form
    {
        public LoginForm()
        {
            InitializeComponent();
            AutoScaleMode = AutoScaleMode.Dpi;
            UiFontProvider.ApplyNormalizedFonts(this);
            ApplyTypography();
            InitializeResponsiveLayout();
            SetWindowIcon();
            txtServiceUrl.Leave += TxtServiceUrl_Leave;
        }

        private void ApplyTypography()
        {
            Font = UiFontProvider.CreateFont(9F);
            lblUserID.Font = UiFontProvider.CreateFont(12F);
            lblPassword.Font = UiFontProvider.CreateFont(12F);
            lblServiceUrl.Font = UiFontProvider.CreateFont(12F);
            txtUserID.Font = UiFontProvider.CreateFont(12F);
            txtPassword.Font = UiFontProvider.CreateFont(12F);
            txtServiceUrl.Font = UiFontProvider.CreateFont(12F);
            chkRememberUser.Font = UiFontProvider.CreateFont(12F);
            chkRememberPassword.Font = UiFontProvider.CreateFont(12F);
            btnLogin.Font = UiFontProvider.CreateFont(12F);
            btnCancel.Font = UiFontProvider.CreateFont(12F);
            btnTestService.Font = UiFontProvider.CreateFont(12F);
        }

        private void InitializeResponsiveLayout()
        {
            SuspendLayout();

            MinimumSize = new Size(700, 360);
            ClientSize = new Size(700, 360);
            Padding = new Padding(18, 16, 18, 16);

            var mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
            };
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 170F));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84F));

            var credentialsLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 3,
                Margin = new Padding(0)
            };
            credentialsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
            credentialsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            credentialsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.34F));
            credentialsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33F));
            credentialsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33F));

            lblUserID.TextAlign = ContentAlignment.MiddleRight;
            lblPassword.TextAlign = ContentAlignment.MiddleRight;
            lblServiceUrl.TextAlign = ContentAlignment.MiddleRight;
            lblUserID.Dock = DockStyle.Fill;
            lblPassword.Dock = DockStyle.Fill;
            lblServiceUrl.Dock = DockStyle.Fill;
            txtUserID.Dock = DockStyle.Fill;
            txtPassword.Dock = DockStyle.Fill;
            txtServiceUrl.Dock = DockStyle.Fill;

            lblUserID.Margin = new Padding(0, 0, 12, 8);
            txtUserID.Margin = new Padding(0, 0, 0, 8);
            lblPassword.Margin = new Padding(0, 8, 12, 8);
            txtPassword.Margin = new Padding(0, 8, 0, 8);
            lblServiceUrl.Margin = new Padding(0, 8, 12, 0);
            txtServiceUrl.Margin = new Padding(0, 8, 0, 0);

            credentialsLayout.Controls.Add(lblUserID, 0, 0);
            credentialsLayout.Controls.Add(txtUserID, 1, 0);
            credentialsLayout.Controls.Add(lblPassword, 0, 1);
            credentialsLayout.Controls.Add(txtPassword, 1, 1);
            credentialsLayout.Controls.Add(lblServiceUrl, 0, 2);
            credentialsLayout.Controls.Add(txtServiceUrl, 1, 2);

            var rememberLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0, 8, 0, 0)
            };
            rememberLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rememberLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rememberLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rememberLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            chkRememberUser.Margin = new Padding(0, 0, 28, 0);
            chkRememberPassword.Margin = new Padding(0, 0, 0, 0);
            chkRememberUser.Anchor = AnchorStyles.Right;
            chkRememberPassword.Anchor = AnchorStyles.Right;
            rememberLayout.Controls.Add(chkRememberUser, 1, 0);
            rememberLayout.Controls.Add(chkRememberPassword, 2, 0);

            var actionLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0, 6, 0, 0)
            };
            actionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            actionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
            actionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
            actionLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            btnLogin.AutoSize = false;
            btnCancel.AutoSize = false;
            btnTestService.AutoSize = false;
            btnLogin.Size = new Size(100, 52);
            btnCancel.Size = new Size(100, 52);
            btnTestService.Size = new Size(100, 52);
            btnLogin.Margin = new Padding(0);
            btnCancel.Margin = new Padding(0);
            btnTestService.Margin = new Padding(0);
            btnLogin.Anchor = AnchorStyles.None;
            btnCancel.Anchor = AnchorStyles.None;
            btnTestService.Anchor = AnchorStyles.None;

            actionLayout.Controls.Add(btnLogin, 0, 0);
            actionLayout.Controls.Add(btnTestService, 1, 0);
            actionLayout.Controls.Add(btnCancel, 2, 0);

            mainLayout.Controls.Add(credentialsLayout, 0, 0);
            mainLayout.Controls.Add(rememberLayout, 0, 1);
            mainLayout.Controls.Add(actionLayout, 0, 2);

            Controls.Clear();
            Controls.Add(mainLayout);

            ResumeLayout(performLayout: true);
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

        private void LoginForm_Load(object sender, EventArgs e)
        {
            LoginState.Load();
            if (LoginState.RememberUserID && !string.IsNullOrEmpty(LoginState.SavedUserID))
                txtUserID.Text = LoginState.SavedUserID;
            chkRememberUser.Checked = LoginState.RememberUserID;
            chkRememberPassword.Checked = LoginState.RememberPassword;
            if (LoginState.RememberPassword && !string.IsNullOrEmpty(LoginState.SavedUserID))
            {
                var pwd = LoginState.GetSavedPassword();
                if (!string.IsNullOrEmpty(pwd))
                    txtPassword.Text = pwd;
            }
            txtServiceUrl.Text = LoginState.GetConfiguredMaterialApiBaseUrl(appendApiSuffix: false);
        }

        private void SaveState()
        {
            var userID = txtUserID.Text?.Trim() ?? "";
            var password = txtPassword.Text ?? "";
            var serviceUrl = txtServiceUrl.Text?.Trim() ?? "";
            LoginState.Save(chkRememberUser.Checked, chkRememberPassword.Checked, userID, password, serviceUrl);
        }

        private void BtnLogin_Click(object sender, EventArgs e)
        {
            var userID = txtUserID.Text?.Trim() ?? "";
            var password = txtPassword.Text ?? "";
            var serviceUrl = txtServiceUrl.Text?.Trim() ?? "";

            if (string.IsNullOrEmpty(userID))
            {
                MessageBox.Show("请输入用户账号。", "登录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtUserID.Focus();
                return;
            }
            if (string.IsNullOrEmpty(password))
            {
                MessageBox.Show("请输入密码。", "登录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtPassword.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(serviceUrl))
            {
                MessageBox.Show("请输入服务地址。", "登录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtServiceUrl.Focus();
                return;
            }

            txtServiceUrl.Text = LoginState.NormalizeMaterialApiBaseUrl(serviceUrl, appendApiSuffix: false);
            LoginState.SaveMaterialApiBaseUrl(txtServiceUrl.Text);

            Cursor = Cursors.WaitCursor;
            try
            {
                var (success, message, requiresPasswordInit) = AuthService.Login(userID, password);

                if (success)
                {
                    SaveState();
                    if (requiresPasswordInit)
                        MessageBox.Show("登录成功。\n提示：当前账号要求尽快修改初始密码。", "登录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    MessageBox.Show("登录失败：" + message, "登录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            PersistServiceUrlIfPresent();
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void BtnTestService_Click(object sender, EventArgs e)
        {
            var serviceUrl = txtServiceUrl.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(serviceUrl))
            {
                MessageBox.Show("请输入服务地址。", "测试服务", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtServiceUrl.Focus();
                return;
            }

            txtServiceUrl.Text = LoginState.NormalizeMaterialApiBaseUrl(serviceUrl, appendApiSuffix: false);
            LoginState.SaveMaterialApiBaseUrl(txtServiceUrl.Text);

            Cursor = Cursors.WaitCursor;
            try
            {
                var result = AuthService.TestMaterialApiConnection(txtServiceUrl.Text);
                MessageBox.Show(result.message, "测试服务", MessageBoxButtons.OK,
                    result.success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void TxtServiceUrl_Leave(object sender, EventArgs e)
        {
            PersistServiceUrlIfPresent();
        }

        private void PersistServiceUrlIfPresent()
        {
            var raw = txtServiceUrl.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(raw)) return;
            var normalized = LoginState.NormalizeMaterialApiBaseUrl(raw, appendApiSuffix: false);
            if (!string.Equals(txtServiceUrl.Text, normalized, StringComparison.Ordinal))
                txtServiceUrl.Text = normalized;
            LoginState.SaveMaterialApiBaseUrl(normalized);
        }
    }
}
