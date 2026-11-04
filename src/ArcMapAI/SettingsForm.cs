using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class SettingsForm : Form
    {
        private readonly ComboBox _profiles = new ComboBox();
        private readonly ComboBox _apiFormat = new ComboBox();
        private readonly TextBox _apiBase = new TextBox();
        private readonly CheckBox _fullUrl = new CheckBox();
        private readonly TextBox _model = new TextBox();
        private readonly TextBox _displayName = new TextBox();
        private readonly TextBox _apiKey = new TextBox();
        private readonly CheckBox _showKey = new CheckBox();
        private readonly ComboBox _thinkingMode = new ComboBox();
        private readonly ComboBox _thinkingEffort = new ComboBox();
        private readonly CheckBox _sendTemperature = new CheckBox();
        private readonly TextBox _temperature = new TextBox();
        private readonly LlmSettings _settings;
        private ModelProfile _profile;
        private bool _isNew;
        private bool _loading;

        public SettingsForm() : this(false) { }

        public SettingsForm(bool createNew)
        {
            _settings = LlmSettings.Load();
            Text = "ArcMap AI · 自定义模型";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(580, 594);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;
            DoubleBuffered = true;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(18, 14, 18, 12);
            layout.ColumnCount = 2;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowCount = 13;
            int[] fixedHeights = { 39, 39, 39, 32, 39, 39, 39, 39, 39, 32, 39 };
            foreach (int height in fixedHeights)
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            Controls.Add(layout);

            layout.Controls.Add(MakeLabel("已保存模型"), 0, 0);
            Panel profilePanel = new Panel { Dock = DockStyle.Fill };
            _profiles.DropDownStyle = ComboBoxStyle.DropDownList;
            _profiles.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            _profiles.Location = new Point(0, 4);
            _profiles.Width = profilePanel.Width - 76;
            _profiles.SelectedIndexChanged += delegate { if (!_loading && !_isNew) LoadSelectedProfile(); };
            profilePanel.Controls.Add(_profiles);
            Button add = MakeButton("新建", 66);
            add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            add.Location = new Point(profilePanel.Width - 66, 2);
            add.Click += delegate { BeginNew(); };
            profilePanel.Controls.Add(add);
            profilePanel.Resize += delegate { _profiles.Width = profilePanel.ClientSize.Width - 74; add.Left = profilePanel.ClientSize.Width - 66; };
            layout.Controls.Add(profilePanel, 1, 0);

            layout.Controls.Add(MakeLabel("API 格式 *"), 0, 1);
            _apiFormat.Dock = DockStyle.Fill;
            _apiFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            _apiFormat.Items.Add("OpenAI Chat Completions 格式");
            _apiFormat.SelectedIndex = 0;
            layout.Controls.Add(_apiFormat, 1, 1);

            layout.Controls.Add(MakeLabel("请求地址 *"), 0, 2);
            _apiBase.Dock = DockStyle.Fill;
            layout.Controls.Add(_apiBase, 1, 2);
            layout.Controls.Add(MakeLabel("地址方式"), 0, 3);
            _fullUrl.Text = "使用完整 URL（否则自动补全 /chat/completions）";
            _fullUrl.AutoSize = true;
            _fullUrl.Anchor = AnchorStyles.Left;
            layout.Controls.Add(_fullUrl, 1, 3);

            layout.Controls.Add(MakeLabel("模型 ID *"), 0, 4);
            _model.Dock = DockStyle.Fill;
            layout.Controls.Add(_model, 1, 4);
            layout.Controls.Add(MakeLabel("展示名称"), 0, 5);
            _displayName.Dock = DockStyle.Fill;
            _displayName.MaxLength = 64;
            layout.Controls.Add(_displayName, 1, 5);

            layout.Controls.Add(MakeLabel("API Key *"), 0, 6);
            TableLayoutPanel keyPanel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            keyPanel.ColumnCount = 2;
            keyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            keyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
            _apiKey.Dock = DockStyle.Fill;
            _apiKey.PasswordChar = '*';
            keyPanel.Controls.Add(_apiKey, 0, 0);
            _showKey.Text = "显示";
            _showKey.Anchor = AnchorStyles.Left;
            _showKey.CheckedChanged += delegate { _apiKey.PasswordChar = _showKey.Checked ? '\0' : '*'; };
            keyPanel.Controls.Add(_showKey, 1, 0);
            layout.Controls.Add(keyPanel, 1, 6);

            layout.Controls.Add(MakeLabel("思考模式"), 0, 7);
            _thinkingMode.Dock = DockStyle.Fill;
            _thinkingMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _thinkingMode.Items.Add("自动（使用接口默认）");
            _thinkingMode.Items.Add("开启思考");
            _thinkingMode.Items.Add("关闭思考");
            _thinkingMode.SelectedIndex = 0;
            _thinkingMode.SelectedIndexChanged += delegate { UpdateThinkingAvailability(); };
            layout.Controls.Add(_thinkingMode, 1, 7);

            layout.Controls.Add(MakeLabel("思考强度"), 0, 8);
            _thinkingEffort.Dock = DockStyle.Fill;
            _thinkingEffort.DropDownStyle = ComboBoxStyle.DropDownList;
            _thinkingEffort.Items.Add("低");
            _thinkingEffort.Items.Add("中");
            _thinkingEffort.Items.Add("高");
            _thinkingEffort.SelectedIndex = 2;
            layout.Controls.Add(_thinkingEffort, 1, 8);

            layout.Controls.Add(MakeLabel("高级配置"), 0, 9);
            _sendTemperature.Text = "发送 temperature（仅在接口支持时开启）";
            _sendTemperature.AutoSize = true;
            _sendTemperature.Anchor = AnchorStyles.Left;
            layout.Controls.Add(_sendTemperature, 1, 9);
            layout.Controls.Add(MakeLabel("temperature"), 0, 10);
            _temperature.Dock = DockStyle.Fill;
            _temperature.Text = "0.1";
            layout.Controls.Add(_temperature, 1, 10);

            Label note = new Label
            {
                Text = "思考模式默认“自动”，不附加任何思考参数，因此不会影响现有接口兼容性。开启后按接口域名映射 Qwen 的 enable_thinking/thinking_budget、OpenAI 的 reasoning_effort，或 GLM/DeepSeek 的 thinking 对象。关闭思考仅在接口支持时生效。默认不发送 temperature；Key 使用 Windows DPAPI 加密，留空保留原 Key。",
                Dock = DockStyle.Fill,
                ForeColor = Color.DimGray
            };
            layout.SetColumnSpan(note, 2);
            layout.Controls.Add(note, 0, 11);

            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            Button save = MakeButton("保存模型", 100);
            save.Click += delegate { SaveAndClose(); };
            buttons.Controls.Add(save);
            Button cancel = MakeButton("取消", 80);
            cancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(cancel);
            Button delete = MakeButton("删除当前", 90);
            delete.Click += delegate { DeleteCurrent(); };
            buttons.Controls.Add(delete);
            layout.SetColumnSpan(buttons, 2);
            layout.Controls.Add(buttons, 0, 12);
            AcceptButton = save;
            CancelButton = cancel;

            RefreshProfiles();
            if (createNew) BeginNew(); else LoadSelectedProfile();
        }

        private void RefreshProfiles()
        {
            _loading = true;
            _profiles.Items.Clear();
            foreach (ModelProfile profile in _settings.Models) _profiles.Items.Add(profile);
            _profiles.DisplayMember = "Label";
            _profiles.SelectedItem = _settings.GetActiveProfile();
            _loading = false;
        }

        private void LoadSelectedProfile()
        {
            ModelProfile selected = _profiles.SelectedItem as ModelProfile;
            if (selected == null) selected = _settings.GetActiveProfile();
            _profile = selected;
            _isNew = false;
            _apiBase.Text = selected.ApiBase;
            _fullUrl.Checked = selected.FullUrl;
            _model.Text = selected.Model;
            _displayName.Text = selected.DisplayName;
            _apiKey.Clear();
            _sendTemperature.Checked = selected.SendTemperature;
            _temperature.Text = selected.Temperature.ToString(CultureInfo.InvariantCulture);
            _thinkingMode.SelectedIndex = selected.ThinkingMode == ThinkingRequest.ModeOn ? 1
                : selected.ThinkingMode == ThinkingRequest.ModeOff ? 2 : 0;
            _thinkingEffort.SelectedIndex = selected.ReasoningEffort == ThinkingRequest.EffortLow ? 0
                : selected.ReasoningEffort == ThinkingRequest.EffortHigh ? 2 : 1;
            UpdateThinkingAvailability();
        }

        private void UpdateThinkingAvailability()
        {
            _thinkingEffort.Enabled = _thinkingMode.SelectedIndex == 1;
        }

        private void BeginNew()
        {
            _loading = true;
            _profiles.SelectedIndex = -1;
            _loading = false;
            _profile = new ModelProfile();
            _isNew = true;
            _apiBase.Text = _profile.ApiBase;
            _fullUrl.Checked = false;
            _model.Clear();
            _displayName.Clear();
            _apiKey.Clear();
            _sendTemperature.Checked = false;
            _temperature.Text = "0.1";
            _thinkingMode.SelectedIndex = 0;
            _thinkingEffort.SelectedIndex = 2;
            UpdateThinkingAvailability();
            _model.Focus();
        }

        private void SaveAndClose()
        {
            Uri uri;
            string address = _apiBase.Text.Trim();
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                Warn("请求地址必须是有效的 http/https URL。");
                return;
            }
            if (String.IsNullOrWhiteSpace(_model.Text)) { Warn("请输入模型 ID。"); return; }
            if (String.IsNullOrEmpty(_apiKey.Text) && String.IsNullOrEmpty(_profile.ApiKeyProtected)) { Warn("请输入 API Key。"); return; }
            double temperature;
            if (!Double.TryParse(_temperature.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out temperature) &&
                !Double.TryParse(_temperature.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out temperature))
            {
                Warn("temperature 必须是数字。");
                return;
            }
            if (temperature < 0 || temperature > 2) { Warn("temperature 必须在 0–2 之间。"); return; }
            try
            {
                _profile.ApiBase = address;
                _profile.FullUrl = _fullUrl.Checked;
                _profile.Model = _model.Text.Trim();
                _profile.DisplayName = _displayName.Text.Trim();
                _profile.SendTemperature = _sendTemperature.Checked;
                _profile.Temperature = temperature;
                _profile.ThinkingMode = _thinkingMode.SelectedIndex == 1 ? ThinkingRequest.ModeOn
                    : _thinkingMode.SelectedIndex == 2 ? ThinkingRequest.ModeOff : ThinkingRequest.ModeAuto;
                _profile.ReasoningEffort = _thinkingEffort.SelectedIndex == 0 ? ThinkingRequest.EffortLow
                    : _thinkingEffort.SelectedIndex == 2 ? ThinkingRequest.EffortHigh : ThinkingRequest.EffortMedium;
                if (_isNew) _settings.Models.Add(_profile);
                _settings.ActiveModelId = _profile.Id;
                _settings.Save(_apiKey.Text);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) { Warn("保存失败：" + ex.GetBaseException().Message); }
        }

        private void DeleteCurrent()
        {
            if (_isNew) { LoadSelectedProfile(); return; }
            if (_settings.Models.Count <= 1) { Warn("至少保留一个模型；可以新建后再删除。"); return; }
            if (MessageBox.Show(this, "删除当前模型配置？不会删除其他模型。", "删除模型", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _settings.Models.Remove(_profile);
            _settings.ActiveModelId = _settings.Models[0].Id;
            _settings.Save("");
            RefreshProfiles();
            LoadSelectedProfile();
        }

        private void Warn(string text)
        {
            MessageBox.Show(this, text, "模型配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private static Label MakeLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 3, 3) };
        }

        private static Button MakeButton(string text, int width)
        {
            return new Button { Text = text, Width = width, Height = 29, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(246, 248, 251) };
        }
    }
}
