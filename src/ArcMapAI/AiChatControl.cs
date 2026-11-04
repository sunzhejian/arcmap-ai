using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class AiChatControl : UserControl
    {
        private readonly RichTextBox _history = new RichTextBox();
        private readonly TextBox _input = new TextBox();
        private readonly Button _send = new Button();
        private readonly Label _status = new Label();
        private readonly LlmAgent _agent = new LlmAgent();
        private readonly ComboBox _modelSelector = new ComboBox();
        private readonly QuickCommandSuggestionPopup _commandPopup = new QuickCommandSuggestionPopup();
        private readonly QuickCommandUsage _commandUsage = QuickCommandUsage.Load();
        private readonly Button _sortModeButton = new Button();
        private QuickCommand _pendingCommand;
        private bool _loadingModels;
        private bool _settingInput;
        private CancellationTokenSource _cancellation;

        public AiChatControl()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(246, 248, 251);
            Font = new Font("Microsoft YaHei UI", 9F);
            DoubleBuffered = true;
            SuspendLayout();
            BuildUi();
            ResumeLayout(true);
            AppendMessage("ArcMap AI", "先选择模型，再输入 /ai。指令会直接出现在输入框上方，常用指令会按实际使用次数自动前置。\n\n↑↓ 选择、Enter 填入，也可以直接点击；快捷指令只负责填入输入框，不会自动消耗 Token。", Color.FromArgb(35, 46, 62));
        }

        private void BuildUi()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 6;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            Controls.Add(root);

            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(12, 7, 8, 4) };
            Label title = new Label
            {
                Text = "ArcMap AI",
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                ForeColor = Color.FromArgb(28, 42, 60),
                Location = new Point(12, 11)
            };
            header.Controls.Add(title);
            Button settings = MakeHeaderButton("设置");
            settings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            settings.Location = new Point(header.Width - 64, 7);
            settings.Click += delegate { OpenSettings(false); };
            header.Controls.Add(settings);
            Button clear = MakeHeaderButton("清空");
            clear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            clear.Location = new Point(header.Width - 126, 7);
            clear.Click += delegate { _history.Clear(); _agent.Reset(); AppendMessage("ArcMap AI", "新对话已开始。", Color.Gray); };
            header.Controls.Add(clear);
            header.Resize += delegate
            {
                settings.Left = header.ClientSize.Width - settings.Width - 8;
                clear.Left = settings.Left - clear.Width - 4;
            };
            root.Controls.Add(header, 0, 0);

            Panel modelBar = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(8, 3, 8, 3) };
            _modelSelector.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            _modelSelector.Location = new Point(8, 5);
            _modelSelector.Width = modelBar.Width - 104;
            _modelSelector.DropDownStyle = ComboBoxStyle.DropDownList;
            _modelSelector.DisplayMember = "Label";
            _modelSelector.SelectedIndexChanged += delegate
            {
                if (_loadingModels) return;
                ModelProfile selected = _modelSelector.SelectedItem as ModelProfile;
                if (selected == null) return;
                LlmSettings activeSettings = LlmSettings.Load();
                if (activeSettings.ActiveModelId == selected.Id) return;
                activeSettings.ActiveModelId = selected.Id;
                activeSettings.Save("");
                _agent.Reset();
                _status.Text = "已切换模型：" + selected.Label;
            };
            modelBar.Controls.Add(_modelSelector);
            Button addModel = MakeHeaderButton("添加模型");
            addModel.Width = 78;
            addModel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            addModel.Location = new Point(modelBar.Width - 86, 3);
            addModel.Click += delegate { OpenSettings(true); };
            modelBar.Controls.Add(addModel);
            modelBar.Resize += delegate
            {
                _modelSelector.Width = modelBar.ClientSize.Width - 106;
                addModel.Left = modelBar.ClientSize.Width - 86;
            };
            root.Controls.Add(modelBar, 0, 1);

            TableLayoutPanel commandBar = new TableLayoutPanel();
            commandBar.Dock = DockStyle.Fill;
            commandBar.BackColor = Color.FromArgb(239, 244, 250);
            commandBar.ColumnCount = 3;
            commandBar.RowCount = 1;
            commandBar.Padding = new Padding(8, 3, 8, 3);
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 94));
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            Button commandSet = new Button
            {
                Text = "指令集 /ai",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(38, 82, 137),
                Margin = new Padding(0, 0, 7, 0)
            };
            commandSet.FlatAppearance.BorderColor = Color.FromArgb(190, 207, 227);
            commandSet.Click += delegate { ShowAllCommandSuggestions(); };
            commandBar.Controls.Add(commandSet, 0, 0);
            Label commandHint = new Label
            {
                Text = "输入 /ai 后直接选择指令",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(106, 121, 138),
                AutoEllipsis = true
            };
            commandBar.Controls.Add(commandHint, 1, 0);
            _sortModeButton.Dock = DockStyle.Fill;
            _sortModeButton.FlatStyle = FlatStyle.Flat;
            _sortModeButton.BackColor = Color.White;
            _sortModeButton.ForeColor = Color.FromArgb(38, 82, 137);
            _sortModeButton.Margin = new Padding(7, 0, 0, 0);
            _sortModeButton.FlatAppearance.BorderColor = Color.FromArgb(190, 207, 227);
            _sortModeButton.Click += delegate { ToggleCommandSortMode(); };
            commandBar.Controls.Add(_sortModeButton, 2, 0);
            UpdateSortModeButton();
            root.Controls.Add(commandBar, 0, 2);

            _history.Dock = DockStyle.Fill;
            _history.ReadOnly = true;
            _history.BorderStyle = BorderStyle.None;
            _history.BackColor = Color.White;
            _history.DetectUrls = true;
            _history.Margin = new Padding(8);
            root.Controls.Add(_history, 0, 3);

            TableLayoutPanel composer = new TableLayoutPanel();
            composer.Dock = DockStyle.Fill;
            composer.Padding = new Padding(8, 7, 8, 5);
            composer.ColumnCount = 2;
            composer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            composer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            root.Controls.Add(composer, 0, 4);
            _input.Dock = DockStyle.Fill;
            _input.Multiline = true;
            _input.ScrollBars = ScrollBars.Vertical;
            _input.AcceptsReturn = true;
            _input.KeyDown += InputKeyDown;
            _input.TextChanged += InputTextChanged;
            _input.Leave += InputLeave;
            composer.Controls.Add(_input, 0, 0);
            _send.Text = "发送";
            _send.Dock = DockStyle.Fill;
            _send.Margin = new Padding(7, 0, 0, 0);
            _send.BackColor = Color.FromArgb(42, 111, 219);
            _send.ForeColor = Color.White;
            _send.FlatStyle = FlatStyle.Flat;
            _send.Click += async delegate { await SendAsync(); };
            composer.Controls.Add(_send, 1, 0);

            _status.Dock = DockStyle.Fill;
            _status.Padding = new Padding(10, 3, 4, 0);
            _status.ForeColor = Color.DimGray;
            _status.Text = AiBridgeExtension.Server == null ? "本地桥未启动" : "本地桥就绪 · 127.0.0.1:" + AiBridgeExtension.Server.Port;
            root.Controls.Add(_status, 0, 5);
            RefreshModels();

            _commandPopup.CommandChosen += AcceptCommand;
            Controls.Add(_commandPopup);
            _commandPopup.BringToFront();
        }

        private void ShowAllCommandSuggestions()
        {
            _input.Focus();
            ShowCommandSuggestions("", "全部指令");
        }

        private void ShowCommandSuggestions(string query, string headingQuery)
        {
            List<QuickCommand> matches = new List<QuickCommand>();
            foreach (QuickCommand command in QuickCommands.All)
            {
                if (command.Matches(query))
                    matches.Add(command);
            }
            if (matches.Count == 0)
            {
                HideCommandSuggestions();
                return;
            }
            List<QuickCommand> ordered = _commandUsage.Sort(matches);
            int height = _commandPopup.HeightForCount(ordered.Count);
            int inputTop = PointToClient(_input.PointToScreen(Point.Empty)).Y;
            int top = Math.Max(4, inputTop - height - 6);
            int width = Math.Max(220, ClientSize.Width - 16);
            _commandPopup.SetCommands(ordered,
                String.IsNullOrWhiteSpace(headingQuery) ? query : headingQuery,
                _commandUsage.GetCounts(ordered));
            _commandPopup.SetBounds(8, top, width, height);
            _commandPopup.Visible = true;
            _commandPopup.BringToFront();
        }

        private void PositionCommandSuggestions()
        {
            if (_commandPopup == null || !_commandPopup.Visible)
                return;
            int height = _commandPopup.Height;
            int inputTop = PointToClient(_input.PointToScreen(Point.Empty)).Y;
            _commandPopup.SetBounds(8, Math.Max(4, inputTop - height - 6), Math.Max(220, ClientSize.Width - 16), height);
        }

        private void HideCommandSuggestions()
        {
            if (_commandPopup != null)
                _commandPopup.Visible = false;
        }

        private void InputTextChanged(object sender, EventArgs e)
        {
            if (_settingInput || _input.ReadOnly)
            {
                HideCommandSuggestions();
                return;
            }
            if (String.IsNullOrWhiteSpace(_input.Text))
                _pendingCommand = null;
            RefreshCommandSuggestionsFromInput();
        }

        private void RefreshCommandSuggestionsFromInput()
        {
            string text = _input.Text.TrimStart();
            if (!text.StartsWith("/", StringComparison.Ordinal))
            {
                HideCommandSuggestions();
                return;
            }
            string suffix = text.Substring(1).Trim();
            string query;
            if (suffix.Length == 0 || "ai".StartsWith(suffix, StringComparison.OrdinalIgnoreCase))
                query = "";
            else if (suffix.StartsWith("ai", StringComparison.OrdinalIgnoreCase))
                query = suffix.Substring(2).Trim();
            else
                query = suffix;
            ShowCommandSuggestions(query, null);
        }

        private void ToggleCommandSortMode()
        {
            bool sortByInitial = !_commandUsage.IsInitialSort;
            bool wasVisible = _commandPopup.Visible;
            _commandUsage.ToggleSortMode();
            UpdateSortModeButton();
            if (wasVisible)
            {
                _input.Focus();
                if (_input.Text.TrimStart().StartsWith("/", StringComparison.Ordinal))
                    RefreshCommandSuggestionsFromInput();
                else
                    ShowAllCommandSuggestions();
            }
            _status.Text = sortByInitial
                ? "指令集已切换为 A-Z 首字母排序"
                : "指令集已切换为使用次数排序";
        }

        private void UpdateSortModeButton()
        {
            _sortModeButton.Text = _commandUsage.IsInitialSort ? "排序：A-Z" : "排序：高频";
        }

        private void InputLeave(object sender, EventArgs e)
        {
            if (_commandPopup == null || !_commandPopup.Visible || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (_commandPopup.Visible && !_input.Focused && !_commandPopup.ContainsFocus)
                        HideCommandSuggestions();
                }));
            }
            catch (InvalidOperationException)
            {
                HideCommandSuggestions();
            }
        }

        private void AcceptCommand(QuickCommand command)
        {
            if (command == null)
                return;
            _pendingCommand = command;
            _settingInput = true;
            try
            {
                _input.Text = command.Prompt;
                _input.SelectionStart = _input.TextLength;
                _input.SelectionLength = 0;
            }
            finally
            {
                _settingInput = false;
            }
            HideCommandSuggestions();
            _input.Focus();
            _status.Text = "已填入“" + command.Title + "”，可修改后按 Ctrl+Enter 发送";
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_commandPopup != null && _commandPopup.Visible)
                PositionCommandSuggestions();
        }

        private void RefreshModels()
        {
            _loadingModels = true;
            try
            {
                LlmSettings settings = LlmSettings.Load();
                _modelSelector.Items.Clear();
                foreach (ModelProfile profile in settings.Models) _modelSelector.Items.Add(profile);
                _modelSelector.SelectedItem = settings.GetActiveProfile();
            }
            finally
            {
                _loadingModels = false;
            }
        }

        private void OpenSettings(bool createNew)
        {
            using (SettingsForm form = new SettingsForm(createNew))
            {
                if (form.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    RefreshModels();
                    _agent.Reset();
                }
            }
        }

        private static Button MakeHeaderButton(string text)
        {
            return new Button { Text = text, Width = 56, Height = 27, FlatStyle = FlatStyle.Flat, BackColor = Color.White };
        }

        internal void RefreshBridgeStatus()
        {
            _status.Text = AiBridgeExtension.Server == null
                ? "本地桥未启动"
                : "本地桥就绪 · 127.0.0.1:" + AiBridgeExtension.Server.Port;
        }

        private async void InputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.OemQuestion && !_input.ReadOnly)
            {
                e.SuppressKeyPress = true;
                ShowAllCommandSuggestions();
                return;
            }
            if (_commandPopup.Visible && !_input.ReadOnly)
            {
                if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
                {
                    _commandPopup.MoveSelection(e.KeyCode == Keys.Down ? 1 : -1);
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.PageDown || e.KeyCode == Keys.PageUp)
                {
                    _commandPopup.MoveSelection(e.KeyCode == Keys.PageDown ? 5 : -5);
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    _commandPopup.ActivateSelected();
                    return;
                }
                if (e.KeyCode == Keys.Tab)
                {
                    e.SuppressKeyPress = true;
                    _commandPopup.ActivateSelected();
                    return;
                }
                if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    HideCommandSuggestions();
                    _status.Text = "已关闭指令列表，输入内容未修改";
                    return;
                }
            }
            if (e.Control && e.KeyCode == Keys.Enter && _send.Enabled)
            {
                e.SuppressKeyPress = true;
                await SendAsync();
            }
        }

        private async Task SendAsync()
        {
            string text = _input.Text.Trim();
            if (String.IsNullOrEmpty(text))
                return;
            HideCommandSuggestions();
            if (String.IsNullOrEmpty(LlmSettings.Load().GetApiKey()))
            {
                OpenSettings(false);
                if (String.IsNullOrEmpty(LlmSettings.Load().GetApiKey())) return;
            }
            if (_pendingCommand != null)
            {
                _commandUsage.RecordUse(_pendingCommand.Id);
                _pendingCommand = null;
            }
            _input.Clear();
            AppendMessage("你", text, Color.FromArgb(24, 87, 164));
            SetBusy(true);
            _cancellation = new CancellationTokenSource();
            Progress<string> progress = new Progress<string>(message => _status.Text = message);
            try
            {
                string answer = await _agent.RunAsync(text, progress, _cancellation.Token);
                AppendMessage("ArcMap AI", answer, Color.FromArgb(35, 46, 62));
                _status.Text = "完成";
            }
            catch (Exception ex)
            {
                AppendMessage("错误", ex.GetBaseException().Message, Color.FromArgb(180, 45, 45));
                _status.Text = "失败";
            }
            finally
            {
                if (_cancellation != null) _cancellation.Dispose();
                _cancellation = null;
                SetBusy(false);
                _input.Focus();
            }
        }

        private void SetBusy(bool busy)
        {
            _send.Enabled = !busy;
            _input.ReadOnly = busy;
            if (busy) _status.Text = "正在处理…";
        }

        private void AppendMessage(string role, string text, Color color)
        {
            if (_history.TextLength > 0) _history.AppendText(Environment.NewLine + Environment.NewLine);
            _history.SelectionStart = _history.TextLength;
            _history.SelectionLength = 0;
            _history.SelectionFont = new Font(_history.Font, FontStyle.Bold);
            _history.SelectionColor = color;
            _history.AppendText(role);
            _history.SelectionFont = _history.Font;
            _history.SelectionColor = Color.FromArgb(45, 50, 58);
            _history.AppendText(Environment.NewLine + text);
            _history.SelectionStart = _history.TextLength;
            _history.ScrollToCaret();
        }
    }
}
