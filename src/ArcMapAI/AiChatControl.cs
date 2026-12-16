using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class AiChatControl : UserControl
    {
        private readonly ConversationTranscript _history = new ConversationTranscript();
        private readonly Button _earlier = new Button();
        private readonly ToolTracePanel _toolTracePanel = new ToolTracePanel();
        private readonly TextBox _input = new TextBox();
        private readonly Button _send = new Button();
        private readonly Button _interrupt = new Button();
        private readonly Button _cancel = new Button();
        private readonly Button _queueButton = new Button();
        private readonly Label _composerHint = new Label();
        private readonly Panel _queuePanel = new Panel();
        private readonly ListBox _queueList = new ListBox();
        private readonly TextBox _queueEditor = new TextBox();
        private readonly Button _queueUp = new Button();
        private readonly Button _queueDown = new Button();
        private readonly Button _queueSave = new Button();
        private readonly Button _queueClose = new Button();
        private readonly Label _status = new Label();
        private readonly LlmAgent _agent = new LlmAgent();
        private readonly ConversationStore _sessions = ConversationStore.Load();
        private ConversationMemory _memory;
        private readonly ComboBox _modelSelector = new ComboBox();
        private readonly ListBox _commandList = new ListBox();
        private readonly Label _commandResizeHandle = new Label();
        private readonly QuickCommandUsage _commandUsage = QuickCommandUsage.Load();
        private readonly Button _sortModeButton = new Button();
        private readonly Button _replicateButton = new Button();
        private readonly Button _terrainButton = new Button();
        private readonly Panel _imageBar = new Panel();
        private readonly PictureBox _imagePreview = new PictureBox();
        private readonly Label _imageInfo = new Label();
        private readonly Button _removeImage = new Button();
        private readonly ListBox _fileList = new ListBox();
        private readonly Button _removeFile = new Button();
        private readonly List<ChatFileAttachment> _attachedFiles = new List<ChatFileAttachment>();
        private const int CommandResizeHandleHeight = 14;
        private const int AttachmentRowHeight = 46;
        private const int QueueEditorRowHeight = 190;
        private TableLayoutPanel _rootLayout;
        private RowStyle _queueRowStyle;
        private RowStyle _imageRowStyle;
        private RowStyle _imagePreviewRowStyle;
        private RowStyle _fileRowStyle;
        private ChatImageAttachment _attachedImage;
        private bool _resizingCommandList;
        private bool _commandSuggestionsRequested;
        private int _commandListBottom;
        private int _resizeStartCursorY;
        private int _resizeStartHeight;
        private bool _loadingModels;
        private bool _settingInput;
        private bool _replicationMode;
        private bool _disposing;
        private System.Windows.Forms.Timer _commandLayoutTimer;
        private System.Windows.Forms.Timer _runTimer;
        private DateTime _runStartedUtc;
        private string _runProgress = "";
        private CancellationTokenSource _cancellation;
        private readonly ChatMessageQueue _pendingRequests = new ChatMessageQueue();
        private PendingChatRequest _queueEditingRequest;
        private bool _queueRefreshing;
        private readonly IDisposable _externalToolSubscription;

        private sealed class QueueListItem
        {
            internal PendingChatRequest Request;
            internal int Position;

            public override string ToString()
            {
                string text = (Request.Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (text.Length > 56)
                    text = text.Substring(0, 56) + "…";
                string kind = Request.Role.IndexOf("插话", StringComparison.Ordinal) >= 0 ? "[插话] " : "";
                return "#" + Position + " " + kind + text;
            }
        }

        // 流式文本必须按产生顺序同步落到 UI，避免 Progress<T> 的异步投递
        // 在 RunAsync 返回后才追加内容，造成最终答案重复。
        private sealed class ImmediateProgress<T> : IProgress<T>
        {
            private readonly Action<T> _action;

            internal ImmediateProgress(Action<T> action)
            {
                _action = action;
            }

            public void Report(T value)
            {
                _action(value);
            }
        }

        public AiChatControl()
        {
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(246, 248, 251);
            Font = new Font("Microsoft YaHei UI", 9F);
            DoubleBuffered = true;
            _memory = _sessions.Current;
            SuspendLayout();
            BuildUi();
            ResumeLayout(true);
            RestoreConversation();
            _externalToolSubscription = ToolExecutionMonitor.Subscribe(OnExternalToolExecuted);
        }

        private void RestoreConversation()
        {
            RenderConversation("已恢复上次保存的 ");
        }

        private void RenderConversation(string restoredPrefix)
        {
            List<ChatMemoryTurn> turns = _memory.Turns;
            _agent.RestoreHistory(_memory.ForModel());
            _toolTracePanel.Clear();
            _history.Restore(turns, restoredPrefix + (turns.Count / 2) + " 轮对话");
            UpdateEarlierButton();
            if (turns.Count == 0)
            {
                AppendMessage("ArcMap AI", "输入 /ai 选择 GIS 指令，Ctrl+V 可粘贴截图或文件。Enter 发送/排队，Ctrl+Enter 插话，Shift+Enter 换行。会话会在本机自动保存。", Color.FromArgb(35, 46, 62));
                if (!String.IsNullOrEmpty(_memory.LastError))
                    _status.Text = _memory.LastError;
            }
        }

        private void UpdateEarlierButton()
        {
            _earlier.Visible = _history.EarlierExchanges > 0;
            _earlier.Text = "加载更早的对话（还有 " + _history.EarlierExchanges + " 轮）";
        }

        private void StartNewConversation()
        {
            if (_cancellation != null)
            {
                _status.Text = "正在处理当前请求，完成后再开始新对话";
                return;
            }
            _memory = _sessions.StartNew();
            _replicationMode = false;
            _agent.Reset();
            ClearAttachedImage();
            ClearAttachedFiles();
            _toolTracePanel.Clear();
            _history.ResetTranscript();
            UpdateEarlierButton();
            AppendMessage("ArcMap AI", "新对话已开始。旧会话已保留，可从“历史”重新打开。", Color.Gray);
            _status.Text = "新会话 · 输入 /ai 选择 GIS 指令";
            _input.Focus();
        }

        private void ShowConversationHistory()
        {
            if (_cancellation != null)
            {
                _status.Text = "正在处理当前请求，完成后再查看历史";
                return;
            }
            using (ConversationHistoryForm form = new ConversationHistoryForm(_sessions))
            {
                if (form.ShowDialog(FindForm()) != DialogResult.OK || form.SelectedSession == null)
                    return;
                if (String.Equals(form.SelectedSession.FilePath, _memory.FilePath,
                    StringComparison.OrdinalIgnoreCase))
                {
                    _status.Text = "已是当前会话";
                    return;
                }
                try
                {
                    if (!_sessions.Open(form.SelectedSession.FilePath))
                    {
                        _status.Text = "该会话没有可恢复的内容";
                        return;
                    }
                }
                catch (Exception ex)
                {
                    _status.Text = ex.GetBaseException().Message;
                    return;
                }
                _memory = _sessions.Current;
                _replicationMode = false;
                ClearAttachedImage();
                ClearAttachedFiles();
                RenderConversation("已打开历史会话，共 ");
                _status.Text = "已打开历史会话 · " + (_memory.Count / 2) + " 轮";
                _input.Focus();
            }
        }

        private async void ReplicateButtonClick(object sender, EventArgs e)
        {
            await StartReplicationAsync();
        }

        private async Task StartReplicationAsync()
        {
            if (!_send.Enabled)
            {
                _status.Text = "正在处理当前请求，完成后再启动复刻";
                return;
            }
            if (!ReplicationWorkflow.HasReference(_attachedImage, _attachedFiles))
            {
                using (OpenFileDialog dialog = new OpenFileDialog())
                {
                    dialog.Title = "选择参考截图、MXD、文本或空间数据";
                    dialog.Multiselect = true;
                    dialog.CheckFileExists = true;
                    dialog.RestoreDirectory = true;
                    dialog.Filter = "参考图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif|地图与数据文件|*.mxd;*.shp;*.tif;*.tiff;*.csv;*.txt;*.json;*.xml;*.md;*.pdf|所有文件|*.*";
                    if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
                        return;
                    AttachReferenceFiles(dialog.FileNames);
                }
            }
            if (!ReplicationWorkflow.HasReference(_attachedImage, _attachedFiles))
            {
                _status.Text = "请先选择可读取的参考图片或文件";
                return;
            }
            _settingInput = true;
            try
            {
                _input.Text = ReplicationWorkflow.CommandPrompt;
                _input.SelectionStart = _input.TextLength;
                _input.SelectionLength = 0;
            }
            finally
            {
                _settingInput = false;
            }
            HideCommandSuggestions();
            _replicationMode = true;
            _status.Text = "全方位复刻已启动 · 正在读取参考材料";
            await SendAsync();
        }

        private void AttachReferenceFiles(IEnumerable<string> paths)
        {
            List<string> ordinaryFiles = new List<string>();
            foreach (string path in paths)
            {
                if (String.IsNullOrWhiteSpace(path))
                    continue;
                if (ReplicationWorkflow.IsVisualReference(path) && _attachedImage == null)
                {
                    try
                    {
                        ChatImageAttachment image = ChatImageAttachment.FromFile(path);
                        if (image != null)
                        {
                            SetAttachedImage(image);
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        _status.Text = "读取参考图片失败：" + ex.GetBaseException().Message;
                    }
                }
                ordinaryFiles.Add(path);
            }
            if (ordinaryFiles.Count > 0)
                AddAttachedFiles(ordinaryFiles);
        }

        private void BuildUi()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            _rootLayout = root;
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 8;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _queueRowStyle = new RowStyle(SizeType.Absolute, 0);
            root.RowStyles.Add(_queueRowStyle);
            _imageRowStyle = new RowStyle(SizeType.Absolute, 0);
            root.RowStyles.Add(_imageRowStyle);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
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
            Label versionLabel = new Label
            {
                Text = ArcMapAIInfo.DisplayVersion,
                AutoSize = true,
                ForeColor = Color.DimGray,
                Location = new Point(116, 15)
            };
            header.Controls.Add(versionLabel);
            Button settings = MakeHeaderButton("设置");
            settings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            settings.Location = new Point(header.Width - 64, 7);
            settings.Click += delegate { OpenSettings(false); };
            header.Controls.Add(settings);
            Button clear = MakeHeaderButton("新对话");
            clear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            clear.Location = new Point(header.Width - 126, 7);
            clear.Click += delegate { StartNewConversation(); };
            header.Controls.Add(clear);
            Button history = MakeHeaderButton("历史");
            history.Width = 44;
            history.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            history.Location = new Point(header.Width - 174, 7);
            history.Click += delegate { ShowConversationHistory(); };
            header.Controls.Add(history);
            header.Resize += delegate
            {
                settings.Left = header.ClientSize.Width - settings.Width - 8;
                clear.Left = settings.Left - clear.Width - 4;
                history.Left = clear.Left - history.Width - 4;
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
                int restored = _agent.RestoreHistory(_memory.ForModel());
                _status.Text = "已切换模型：" + selected.Label +
                    (restored == 0 ? "" : " · 已保留会话记忆");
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
            commandBar.BackColor = Color.White;
            commandBar.ColumnCount = 5;
            commandBar.RowCount = 1;
            commandBar.Padding = new Padding(8, 3, 8, 3);
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            Button commandSet = new Button
            {
                Text = "指令 /ai",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.System,
                Margin = new Padding(0, 0, 7, 0)
            };
            commandSet.Click += delegate { ShowAllCommandSuggestions(); };
            commandBar.Controls.Add(commandSet, 0, 0);
            Label commandHint = new Label
            {
                Text = "输入 /ai 直接选择",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.DimGray,
                AutoEllipsis = true
            };
            commandBar.Controls.Add(commandHint, 1, 0);
            _sortModeButton.Dock = DockStyle.Fill;
            _sortModeButton.FlatStyle = FlatStyle.System;
            _sortModeButton.Margin = new Padding(7, 0, 0, 0);
            _sortModeButton.Click += delegate { ToggleCommandSortMode(); };
            commandBar.Controls.Add(_sortModeButton, 2, 0);
            _replicateButton.Text = "复刻";
            _replicateButton.Dock = DockStyle.Fill;
            _replicateButton.FlatStyle = FlatStyle.Flat;
            _replicateButton.BackColor = Color.FromArgb(42, 111, 219);
            _replicateButton.ForeColor = Color.White;
            _replicateButton.Margin = new Padding(5, 0, 0, 0);
            _replicateButton.Click += ReplicateButtonClick;
            _terrainButton.Text = "地形";
            _terrainButton.AccessibleName = "地形复刻";
            _terrainButton.Dock = DockStyle.Fill;
            _terrainButton.FlatStyle = FlatStyle.System;
            _terrainButton.Margin = new Padding(5, 0, 0, 0);
            _terrainButton.Click += delegate { OpenTerrainForm(); };
            commandBar.Controls.Add(_terrainButton, 3, 0);
            commandBar.Controls.Add(_replicateButton, 4, 0);
            UpdateSortModeButton();
            root.Controls.Add(commandBar, 0, 2);

            Panel historyHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(0)
            };
            _history.Dock = DockStyle.Fill;
            _history.ReadOnly = true;
            _history.BorderStyle = BorderStyle.None;
            _history.BackColor = Color.White;
            _history.DetectUrls = true;
            _history.Margin = new Padding(8);
            historyHost.Controls.Add(_history);
            _earlier.Dock = DockStyle.Top;
            _earlier.Height = 28;
            _earlier.FlatStyle = FlatStyle.Flat;
            _earlier.FlatAppearance.BorderSize = 0;
            _earlier.ForeColor = Color.FromArgb(24, 87, 164);
            _earlier.BackColor = Color.FromArgb(238, 244, 251);
            _earlier.Visible = false;
            _earlier.Click += delegate { _history.LoadEarlier(); UpdateEarlierButton(); };
            historyHost.Controls.Add(_earlier);
            // Tool records stay in their own collapsible, independently
            // scrollable strip instead of becoming tall RichTextBox messages.
            _toolTracePanel.Dock = DockStyle.Bottom;
            historyHost.Controls.Add(_toolTracePanel);
            root.Controls.Add(historyHost, 0, 3);
            BuildQueueEditor(root);

            _imageBar.Dock = DockStyle.Fill;
            _imageBar.BackColor = Color.White;
            _imageBar.Visible = false;
            _imageBar.Height = 54;
            TableLayoutPanel imageLayout = new TableLayoutPanel();
            imageLayout.Dock = DockStyle.Fill;
            imageLayout.ColumnCount = 3;
            imageLayout.RowCount = 2;
            imageLayout.Padding = new Padding(8, 4, 8, 4);
            imageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            imageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            imageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            _imagePreviewRowStyle = new RowStyle(SizeType.Absolute, AttachmentRowHeight);
            _fileRowStyle = new RowStyle(SizeType.Absolute, 0);
            imageLayout.RowStyles.Add(_imagePreviewRowStyle);
            imageLayout.RowStyles.Add(_fileRowStyle);
            _imagePreview.Dock = DockStyle.Fill;
            _imagePreview.Margin = new Padding(0, 0, 8, 0);
            _imagePreview.SizeMode = PictureBoxSizeMode.Zoom;
            _imagePreview.BorderStyle = BorderStyle.FixedSingle;
            imageLayout.Controls.Add(_imagePreview, 0, 0);
            _imageInfo.Dock = DockStyle.Fill;
            _imageInfo.TextAlign = ContentAlignment.MiddleLeft;
            _imageInfo.AutoEllipsis = true;
            _imageInfo.ForeColor = Color.DimGray;
            imageLayout.Controls.Add(_imageInfo, 1, 0);
            _removeImage.Text = "移除图片";
            _removeImage.Dock = DockStyle.Fill;
            _removeImage.FlatStyle = FlatStyle.System;
            _removeImage.Margin = new Padding(8, 2, 0, 2);
            _removeImage.Click += delegate
            {
                ClearAttachedImage();
                _status.Text = "已从对话移除图片，不会删除磁盘文件";
                _input.Focus();
            };
            imageLayout.Controls.Add(_removeImage, 2, 0);

            _fileList.Dock = DockStyle.Fill;
            _fileList.IntegralHeight = false;
            _fileList.HorizontalScrollbar = true;
            _fileList.Font = new Font(Font.FontFamily, 8.5F);
            _fileList.TabStop = false;
            imageLayout.SetColumnSpan(_fileList, 2);
            imageLayout.Controls.Add(_fileList, 0, 1);
            _removeFile.Text = "移除文件";
            _removeFile.Dock = DockStyle.Fill;
            _removeFile.FlatStyle = FlatStyle.System;
            _removeFile.Margin = new Padding(8, 0, 0, 2);
            _removeFile.Click += delegate { RemoveSelectedFile(); };
            imageLayout.Controls.Add(_removeFile, 2, 1);
            _imageBar.Controls.Add(imageLayout);
            root.Controls.Add(_imageBar, 0, 5);

            TableLayoutPanel composer = new TableLayoutPanel();
            composer.Dock = DockStyle.Fill;
            composer.Padding = new Padding(8, 7, 8, 5);
            composer.ColumnCount = 2;
            composer.RowCount = 2;
            composer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            composer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            composer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            composer.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            root.Controls.Add(composer, 0, 6);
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
            _send.Margin = new Padding(7, 0, 0, 4);
            _send.BackColor = Color.FromArgb(42, 111, 219);
            _send.ForeColor = Color.White;
            _send.FlatStyle = FlatStyle.Flat;
            _send.Click += async delegate { await SendAsync(); };
            composer.Controls.Add(_send, 1, 0);

            TableLayoutPanel actionBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                Margin = new Padding(0)
            };
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            _queueButton.Text = "队列";
            _queueButton.Dock = DockStyle.Fill;
            _queueButton.FlatStyle = FlatStyle.System;
            _queueButton.Margin = new Padding(0, 0, 4, 0);
            _queueButton.Enabled = false;
            _queueButton.Click += delegate { ToggleQueueEditor(); };
            actionBar.Controls.Add(_queueButton, 0, 0);
            _composerHint.Text = "Enter 发送 · Shift+Enter 换行";
            _composerHint.Dock = DockStyle.Fill;
            _composerHint.TextAlign = ContentAlignment.MiddleLeft;
            _composerHint.ForeColor = Color.DimGray;
            _composerHint.Font = new Font(Font.FontFamily, 7.5F);
            _composerHint.AutoEllipsis = true;
            actionBar.Controls.Add(_composerHint, 1, 0);
            _interrupt.Text = "插话";
            _interrupt.Dock = DockStyle.Fill;
            _interrupt.Margin = new Padding(4, 0, 4, 0);
            _interrupt.FlatStyle = FlatStyle.System;
            _interrupt.Enabled = false;
            _interrupt.Click += async delegate { await InterruptAsync(); };
            actionBar.Controls.Add(_interrupt, 2, 0);
            _cancel.Text = "取消";
            _cancel.Dock = DockStyle.Fill;
            _cancel.Margin = new Padding(0);
            _cancel.FlatStyle = FlatStyle.System;
            _cancel.Enabled = false;
            _cancel.Click += delegate { CancelCurrentRunAndQueue(); };
            actionBar.Controls.Add(_cancel, 3, 0);
            composer.SetColumnSpan(actionBar, 2);
            composer.Controls.Add(actionBar, 0, 1);

            _status.Dock = DockStyle.Fill;
            _status.Padding = new Padding(10, 3, 4, 0);
            _status.ForeColor = Color.DimGray;
            _status.Text = AiBridgeExtension.Server == null ? "本地桥未启动" : "本地桥就绪 · 127.0.0.1:" + AiBridgeExtension.Server.Port;
            root.Controls.Add(_status, 0, 7);
            RefreshModels();

            _commandList.Visible = false;
            _commandList.BorderStyle = BorderStyle.FixedSingle;
            _commandList.IntegralHeight = false;
            _commandList.ScrollAlwaysVisible = false;
            _commandList.TabStop = false;
            _commandList.Font = new Font(Font.FontFamily, 9F);
            _commandList.MouseDown += CommandListMouseDown;
            _commandList.KeyDown += CommandListKeyDown;
            _commandList.Leave += CommandListLeave;
            Controls.Add(_commandList);

            _commandResizeHandle.Visible = false;
            _commandResizeHandle.Height = CommandResizeHandleHeight;
            _commandResizeHandle.Text = "↕ 拖动调整高度";
            _commandResizeHandle.TextAlign = ContentAlignment.MiddleCenter;
            _commandResizeHandle.Font = new Font(Font.FontFamily, 7.5F);
            _commandResizeHandle.ForeColor = Color.DimGray;
            _commandResizeHandle.BackColor = Color.FromArgb(245, 247, 250);
            _commandResizeHandle.Cursor = Cursors.SizeNS;
            _commandResizeHandle.MouseDown += CommandResizeHandleMouseDown;
            _commandResizeHandle.MouseMove += CommandResizeHandleMouseMove;
            _commandResizeHandle.MouseUp += CommandResizeHandleMouseUp;
            Controls.Add(_commandResizeHandle);
            _commandResizeHandle.BringToFront();
            _commandList.BringToFront();
            _commandLayoutTimer = new System.Windows.Forms.Timer { Interval = 120 };
            _commandLayoutTimer.Tick += delegate
            {
                _commandLayoutTimer.Stop();
                if (!_disposing && IsHandleCreated)
                    PositionCommandSuggestions();
            };
            _runTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _runTimer.Tick += delegate
            {
                if (!_disposing && _cancellation != null)
                    UpdateRunStatus();
            };
        }

        private void BuildQueueEditor(TableLayoutPanel root)
        {
            _queuePanel.Dock = DockStyle.Fill;
            _queuePanel.BackColor = Color.White;
            _queuePanel.Padding = new Padding(8, 4, 8, 6);
            _queuePanel.Visible = false;
            TableLayoutPanel layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));

            TableLayoutPanel toolbar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5,
                Margin = new Padding(0)
            };
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            Label title = new Label
            {
                Text = "队列消息 · 选中后编辑",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.DimGray,
                AutoEllipsis = true
            };
            toolbar.Controls.Add(title, 0, 0);
            _queueUp.Text = "上移";
            _queueUp.Dock = DockStyle.Fill;
            _queueUp.FlatStyle = FlatStyle.System;
            _queueUp.Margin = new Padding(3, 0, 0, 0);
            _queueUp.Click += delegate { MoveQueueMessage(-1); };
            toolbar.Controls.Add(_queueUp, 1, 0);
            _queueDown.Text = "下移";
            _queueDown.Dock = DockStyle.Fill;
            _queueDown.FlatStyle = FlatStyle.System;
            _queueDown.Margin = new Padding(3, 0, 0, 0);
            _queueDown.Click += delegate { MoveQueueMessage(1); };
            toolbar.Controls.Add(_queueDown, 2, 0);
            _queueSave.Text = "保存";
            _queueSave.Dock = DockStyle.Fill;
            _queueSave.FlatStyle = FlatStyle.System;
            _queueSave.Margin = new Padding(3, 0, 0, 0);
            _queueSave.Click += delegate
            {
                if (SaveQueueEditor())
                    RefreshQueueList(_queueEditingRequest);
            };
            toolbar.Controls.Add(_queueSave, 3, 0);
            _queueClose.Text = "收起";
            _queueClose.Dock = DockStyle.Fill;
            _queueClose.FlatStyle = FlatStyle.System;
            _queueClose.Margin = new Padding(3, 0, 0, 0);
            _queueClose.Click += delegate
            {
                SaveQueueEditor();
                HideQueueEditor();
                _input.Focus();
            };
            toolbar.Controls.Add(_queueClose, 4, 0);
            layout.Controls.Add(toolbar, 0, 0);

            _queueList.Dock = DockStyle.Fill;
            _queueList.IntegralHeight = false;
            _queueList.HorizontalScrollbar = true;
            _queueList.Font = new Font(Font.FontFamily, 8.5F);
            _queueList.SelectedIndexChanged += QueueSelectionChanged;
            layout.Controls.Add(_queueList, 0, 1);
            _queueEditor.Dock = DockStyle.Fill;
            _queueEditor.Multiline = true;
            _queueEditor.AcceptsReturn = true;
            _queueEditor.ScrollBars = ScrollBars.Vertical;
            _queueEditor.Font = new Font(Font.FontFamily, 8.5F);
            layout.Controls.Add(_queueEditor, 0, 2);
            _queuePanel.Controls.Add(layout);
            root.Controls.Add(_queuePanel, 0, 4);
            UpdateQueueButtons();
        }

        private void ShowAllCommandSuggestions()
        {
            _input.Focus();
            ShowCommandSuggestions("");
        }

        private void ShowCommandSuggestions(string query)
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
            _commandList.BeginUpdate();
            try
            {
                _commandList.Items.Clear();
                foreach (QuickCommand command in ordered)
                    _commandList.Items.Add(new CommandChoice(command, _commandUsage.GetUseCount(command.Id)));
            }
            finally
            {
                _commandList.EndUpdate();
            }
            if (_commandList.Items.Count > 0)
                _commandList.SelectedIndex = 0;

            int inputTop = InputTopInClient();
            int availableHeight = Math.Max(_commandList.ItemHeight + 2, inputTop - 4 - CommandResizeHandleHeight);
            int maximumRows = Math.Max(1, availableHeight / _commandList.ItemHeight);
            int rows = Math.Min(Math.Min(_commandUsage.PopupRows, _commandList.Items.Count), maximumRows);
            rows = Math.Max(1, rows);
            _commandList.Height = rows * _commandList.ItemHeight + 2;
            _commandList.Visible = true;
            _commandSuggestionsRequested = true;
            PositionCommandSuggestions();
            if (_commandList.Visible)
                _commandList.BringToFront();
        }

        private int InputTopInClient()
        {
            // Control-relative coordinates avoid PointToScreen/PointToClient on
            // every keystroke while the inline command list is open.
            int top = 0;
            for (Control control = _input; control != null && control != this; control = control.Parent)
                top += control.Top;
            return top;
        }

        private void PositionCommandSuggestions()
        {
            if (_commandList == null || !_commandSuggestionsRequested)
                return;
            Rectangle bounds = CommandSuggestionLayout.Calculate(ClientSize, InputTopInClient(),
                _commandList.ItemHeight, _commandList.Items.Count,
                _commandUsage.PopupRows * _commandList.ItemHeight + 2,
                CommandResizeHandleHeight);
            if (bounds.IsEmpty)
            {
                // ArcMap moves the same child HWND when the Pin state changes. Keep
                // the command/query state, but do not stretch beyond a narrow host.
                _commandList.Visible = false;
                _commandResizeHandle.Visible = false;
                return;
            }
            _commandListBottom = bounds.Bottom;
            _commandList.Visible = true;
            if (_commandList.Bounds != bounds)
                _commandList.Bounds = bounds;
            UpdateCommandResizeHandle();
        }

        private void UpdateCommandResizeHandle()
        {
            bool show = _commandList.Visible && _commandList.Items.Count > 2;
            _commandResizeHandle.Visible = show;
            if (!show)
                return;
            _commandResizeHandle.SetBounds(_commandList.Left,
                Math.Max(2, _commandList.Top - CommandResizeHandleHeight),
                _commandList.Width, CommandResizeHandleHeight);
            _commandResizeHandle.BringToFront();
        }

        private void HideCommandSuggestions()
        {
            _commandSuggestionsRequested = false;
            if (_commandList != null)
                _commandList.Visible = false;
            if (_commandResizeHandle != null)
                _commandResizeHandle.Visible = false;
        }

        private void CommandResizeHandleMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _commandList.Items.Count < 3)
                return;
            _resizingCommandList = true;
            _resizeStartCursorY = Cursor.Position.Y;
            _resizeStartHeight = _commandList.Height;
            _commandResizeHandle.Capture = true;
        }

        private void CommandResizeHandleMouseMove(object sender, MouseEventArgs e)
        {
            if (!_resizingCommandList)
                return;
            int maximumByItems = Math.Min(_commandList.Items.Count, QuickCommandUsage.MaximumPopupRows) * _commandList.ItemHeight + 2;
            int maximumBySpace = Math.Max(_commandList.ItemHeight + 2,
                _commandListBottom - 8 - CommandResizeHandleHeight);
            int maximum = Math.Min(maximumByItems, maximumBySpace);
            int minimum = Math.Max(1, Math.Min(2, _commandList.Items.Count)) * _commandList.ItemHeight + 2;
            int height = _resizeStartHeight + (_resizeStartCursorY - Cursor.Position.Y);
            height = Math.Max(minimum, Math.Min(maximum, height));
            _commandList.Height = height;
            _commandList.Top = _commandListBottom - height;
            UpdateCommandResizeHandle();
        }

        private void CommandResizeHandleMouseUp(object sender, MouseEventArgs e)
        {
            if (!_resizingCommandList)
                return;
            _resizingCommandList = false;
            _commandResizeHandle.Capture = false;
            int rows = Math.Max(1, (_commandList.Height - 2) / _commandList.ItemHeight);
            _commandUsage.SetPopupRows(rows);
            _status.Text = "指令列表高度已保存，可继续拖动调整";
            _input.Focus();
        }

        private bool TryAttachClipboardImage()
        {
            try
            {
                if (Clipboard.ContainsImage())
                {
                    using (Image image = Clipboard.GetImage())
                    {
                        ChatImageAttachment attachment = ChatImageAttachment.FromImage(image);
                        if (attachment != null)
                        {
                            SetAttachedImage(attachment);
                            return true;
                        }
                    }
                }
                if (Clipboard.ContainsFileDropList())
                {
                    foreach (string file in Clipboard.GetFileDropList())
                    {
                        if (!IsImagePath(file))
                            continue;
                        ChatImageAttachment attachment = ChatImageAttachment.FromFile(file);
                        if (attachment != null)
                        {
                            SetAttachedImage(attachment);
                            return true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _status.Text = "读取剪贴板图片失败：" + ex.GetBaseException().Message;
            }
            return false;
        }

        private static bool IsImagePath(string path)
        {
            string extension = Path.GetExtension(path ?? "").ToLowerInvariant();
            return extension == ".png" || extension == ".jpg" || extension == ".jpeg" ||
                extension == ".bmp" || extension == ".gif" || extension == ".tif" || extension == ".tiff";
        }

        private void SetAttachedImage(ChatImageAttachment attachment)
        {
            ClearAttachedImage();
            _attachedImage = attachment;
            using (MemoryStream stream = new MemoryStream(attachment.JpegBytes))
            using (Image image = Image.FromStream(stream))
                _imagePreview.Image = new Bitmap(image);
            int kilobytes = (attachment.JpegBytes.Length + 1023) / 1024;
            _imageInfo.Text = "图片 " + attachment.Width + "×" + attachment.Height + " · " + kilobytes + " KB";
            UpdateAttachmentBar();
            HideCommandSuggestions();
            _status.Text = "已附加图片；Ctrl+V 可替换，Enter 发送";
            _input.Focus();
        }

        private void ClearAttachedImage()
        {
            _attachedImage = null;
            Image preview = _imagePreview.Image;
            _imagePreview.Image = null;
            if (preview != null)
                preview.Dispose();
            _imageInfo.Text = "";
            UpdateAttachmentBar();
        }

        private bool TryAttachClipboardFiles()
        {
            try
            {
                if (!Clipboard.ContainsFileDropList())
                    return false;
                List<string> paths = new List<string>();
                foreach (string file in Clipboard.GetFileDropList())
                {
                    if (!IsImagePath(file))
                        paths.Add(file);
                }
                return AddAttachedFiles(paths);
            }
            catch (Exception ex)
            {
                _status.Text = "读取剪贴板文件失败：" + ex.GetBaseException().Message;
                return false;
            }
        }

        private bool TryAttachClipboardPath()
        {
            try
            {
                if (!Clipboard.ContainsText())
                    return false;
                string value = Clipboard.GetText().Trim().Trim('"');
                if (value.IndexOfAny(new[] { '\r', '\n' }) >= 0 || !File.Exists(value))
                    return false;
                return AddAttachedFiles(new[] { value });
            }
            catch
            {
                return false;
            }
        }

        private bool AddAttachedFiles(IEnumerable<string> paths)
        {
            bool added = false;
            foreach (string path in paths)
            {
                ChatFileAttachment file = ChatFileAttachment.FromPath(path);
                if (file == null)
                    continue;
                bool duplicate = false;
                foreach (ChatFileAttachment existing in _attachedFiles)
                {
                    if (String.Equals(existing.FilePath, file.FilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (duplicate)
                    continue;
                _attachedFiles.Add(file);
                added = true;
            }
            if (!added)
                return false;
            RefreshFileList();
            UpdateAttachmentBar();
            HideCommandSuggestions();
            _status.Text = "已附加 " + _attachedFiles.Count + " 个文件；只引用路径，不会修改磁盘文件";
            _input.Focus();
            return true;
        }

        private void RefreshFileList()
        {
            _fileList.BeginUpdate();
            try
            {
                _fileList.Items.Clear();
                foreach (ChatFileAttachment file in _attachedFiles)
                    _fileList.Items.Add(file);
            }
            finally
            {
                _fileList.EndUpdate();
            }
        }

        private void RemoveSelectedFile()
        {
            int index = _fileList.SelectedIndex;
            if (index < 0 || index >= _attachedFiles.Count)
            {
                _status.Text = "请先在文件列表中选择要移除的附件";
                return;
            }
            string name = _attachedFiles[index].Name;
            _attachedFiles.RemoveAt(index);
            RefreshFileList();
            UpdateAttachmentBar();
            _status.Text = "已从对话移除文件 " + name + "，未删除磁盘文件";
            _input.Focus();
        }

        private void ClearAttachedFiles()
        {
            _attachedFiles.Clear();
            RefreshFileList();
            UpdateAttachmentBar();
        }

        private void UpdateAttachmentBar()
        {
            bool hasImage = _attachedImage != null;
            bool hasFiles = _attachedFiles.Count > 0;
            _imagePreviewRowStyle.Height = hasImage ? AttachmentRowHeight : 0;
            _fileRowStyle.Height = hasFiles ? AttachmentRowHeight : 0;
            _imageBar.Visible = hasImage || hasFiles;
            _removeImage.Visible = hasImage;
            _fileList.Visible = hasFiles;
            _removeFile.Visible = hasFiles;
            if (_imageRowStyle != null)
                _imageRowStyle.Height = (hasImage ? 54 : 0) + (hasFiles ? 54 : 0);
            if (_rootLayout != null)
                _rootLayout.PerformLayout();
        }

        private void CommandListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;
            int index = _commandList.IndexFromPoint(e.Location);
            if (index < 0)
                return;
            _commandList.SelectedIndex = index;
            ActivateSelectedCommand();
        }

        private void CommandListKeyDown(object sender, KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Tab) && e.KeyValue != 229)
            {
                e.SuppressKeyPress = true;
                ActivateSelectedCommand();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                HideCommandSuggestions();
                _input.Focus();
            }
        }

        private void CommandListLeave(object sender, EventArgs e)
        {
            if (!_commandList.Visible || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (_resizingCommandList)
                        return;
                    if (_commandList.Visible && !_input.Focused && !_commandList.ContainsFocus)
                        HideCommandSuggestions();
                }));
            }
            catch (InvalidOperationException)
            {
                HideCommandSuggestions();
            }
        }

        private void ActivateSelectedCommand()
        {
            CommandChoice choice = _commandList.SelectedItem as CommandChoice;
            if (choice != null)
                AcceptCommand(choice.Command);
        }

        private void MoveCommandSelection(int delta)
        {
            if (_commandList.Items.Count == 0)
                return;
            int index = _commandList.SelectedIndex < 0 ? 0 : _commandList.SelectedIndex + delta;
            if (index < 0) index = _commandList.Items.Count - 1;
            if (index >= _commandList.Items.Count) index = 0;
            _commandList.SelectedIndex = index;
        }

        private void InputTextChanged(object sender, EventArgs e)
        {
            if (_settingInput || _input.ReadOnly)
            {
                HideCommandSuggestions();
                return;
            }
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
            ShowCommandSuggestions(query);
        }

        private void ToggleCommandSortMode()
        {
            bool sortByInitial = !_commandUsage.IsInitialSort;
            bool wasVisible = _commandList.Visible;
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
                ? "已按 A-Z 首字母排序"
                : "已按使用次数排序";
        }

        private void UpdateSortModeButton()
        {
            _sortModeButton.Text = _commandUsage.IsInitialSort ? "排序：A-Z" : "排序：高频";
        }

        private void InputLeave(object sender, EventArgs e)
        {
            if (_commandList == null || !_commandList.Visible || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (_resizingCommandList)
                        return;
                    if (_commandList.Visible && !_input.Focused && !_commandList.ContainsFocus)
                        HideCommandSuggestions();
                }));
            }
            catch (InvalidOperationException)
            {
                HideCommandSuggestions();
            }
        }

        private void OpenTerrainForm()
        {
            if (_cancellation != null)
            {
                _status.Text = "当前任务结束后可打开地形复刻";
                return;
            }
            HideCommandSuggestions();
            using (TerrainForm form = new TerrainForm())
            {
                form.ShowDialog(FindForm());
                if (form.ResultPath != null)
                {
                    AppendMessage("地形复刻", "已生成独立 MXD 和 PNG。" + Environment.NewLine +
                        form.ResultPath + Environment.NewLine + form.LabelNote, Color.FromArgb(24, 87, 164));
                    _status.Text = "地形图已核验 · 当前地图保持不变";
                }
            }
        }

        private void AcceptCommand(QuickCommand command)
        {
            if (command == null)
                return;
            _commandUsage.RecordUse(command.Id);
            if (command.Id == "replicate-terrain")
            {
                _input.Clear();
                OpenTerrainForm();
                return;
            }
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
            _replicationMode = String.Equals(command.Id, ReplicationWorkflow.CommandId,
                StringComparison.Ordinal);
            _input.Focus();
            _status.Text = _replicationMode
                ? "全方位复刻已填入：附加参考图/文件后按 Enter，或点击“复刻”一键启动"
                : "已填入：" + command.Title + "（" + _commandUsage.GetUseCount(command.Id) + " 次）";
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_commandLayoutTimer != null)
                _commandLayoutTimer.Stop();
            if (_commandSuggestionsRequested && IsHandleCreated)
                _commandLayoutTimer.Start();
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
                    _agent.RestoreHistory(_memory.ForModel());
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
            if (_memory.Count > 0)
                _status.Text += " · 记忆 " + (_memory.Count / 2) + " 轮";
        }

        private async void InputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.V && !_input.ReadOnly)
            {
                if (TryAttachClipboardImage() || TryAttachClipboardFiles() ||
                    TryAttachClipboardPath())
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    return;
                }
            }
            if (e.Control && e.KeyCode == Keys.OemQuestion && !_input.ReadOnly)
            {
                e.SuppressKeyPress = true;
                ShowAllCommandSuggestions();
                return;
            }
            if (_commandList.Visible && !_input.ReadOnly)
            {
                if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
                {
                    MoveCommandSelection(e.KeyCode == Keys.Down ? 1 : -1);
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.PageDown || e.KeyCode == Keys.PageUp)
                {
                    MoveCommandSelection(e.KeyCode == Keys.PageDown ? 5 : -5);
                    e.SuppressKeyPress = true;
                    return;
                }
                if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Tab) && e.KeyValue != 229)
                {
                    e.SuppressKeyPress = true;
                    ActivateSelectedCommand();
                    return;
                }
                if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    HideCommandSuggestions();
                    _status.Text = "已关闭指令列表";
                    return;
                }
            }
            if (e.KeyCode == Keys.Enter && !e.Shift && e.KeyValue != 229)
            {
                e.SuppressKeyPress = true;
                if (e.Control)
                    await InterruptAsync();
                else
                    await SendAsync();
            }
        }

        private async Task SendAsync()
        {
            PendingChatRequest request;
            if (!TryCreateRequest(out request))
                return;
            if (_cancellation != null)
            {
                request.Role = "你 · 排队";
                _pendingRequests.AddLast(request);
                UpdateQueueUi();
                return;
            }
            await RunRequestAsync(request);
        }

        private async Task InterruptAsync()
        {
            PendingChatRequest request;
            if (!TryCreateRequest(out request))
                return;
            if (_cancellation != null)
            {
                request.Role = "你 · 插话";
                _pendingRequests.AddFirst(request);
                UpdateQueueUi();
                CancelCurrentRun("正在插话，当前响应停止后立即发送");
                return;
            }
            await RunRequestAsync(request);
        }

        private bool TryCreateRequest(out PendingChatRequest request)
        {
            request = null;
            ChatImageAttachment image = _attachedImage;
            List<ChatFileAttachment> files = new List<ChatFileAttachment>(_attachedFiles);
            bool hasReference = ReplicationWorkflow.HasReference(image, files);
            bool explicitReplication = _replicationMode;
            string text = _input.Text.Trim();
            if (explicitReplication && !hasReference)
            {
                _status.Text = "全方位复刻需要至少一张参考图或一个参考文件";
                return false;
            }
            // 用户原话里带复刻含义时自动准备复刻，不要求先点“复刻”按钮；参考缺失时由
            // 复刻协议要求模型先向用户索取参考材料，而不是直接拒绝发送。
            bool replication = explicitReplication || IntentParadigms.IsReplicationIntent(text, hasReference);
            if (replication && !explicitReplication)
                AppLog.Info("intent", "replication intent detected from user text");
            if (String.IsNullOrEmpty(text) && image == null && files.Count == 0)
                return false;
            if (String.IsNullOrEmpty(text))
                text = image == null ? "请查看附加文件，并按我的要求处理。"
                    : "请查看这张图片并说明图中的内容。";
            HideCommandSuggestions();
            if (String.IsNullOrEmpty(LlmSettings.Load().GetApiKey()))
            {
                OpenSettings(false);
                if (String.IsNullOrEmpty(LlmSettings.Load().GetApiKey()))
                    return false;
            }
            _input.Clear();
            ClearAttachedImage();
            ClearAttachedFiles();
            _replicationMode = false;
            request = new PendingChatRequest
            {
                Image = image,
                Files = files,
                Replication = replication
            };
            request.UpdateText(text);
            return true;
        }

        private async Task RunRequestAsync(PendingChatRequest request)
        {
            if (_cancellation != null)
            {
                _pendingRequests.AddFirst(request);
                UpdateQueueUi();
                return;
            }
            AppendMessage(request.Role, request.Display, Color.FromArgb(24, 87, 164));
            CancellationTokenSource cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            CancellationToken cancellationToken = cancellation.Token;
            SetBusy(true);
            _runProgress = "正在连接模型";
            _runStartedUtc = DateTime.UtcNow;
            UpdateRunStatus();
            _runTimer.Start();
            bool liveStarted = false;
            bool finalStreamed = false;
            ImmediateProgress<string> progress = new ImmediateProgress<string>(message =>
            {
                finalStreamed = false;
                _runProgress = message;
                UpdateRunStatus();
            });
            ImmediateProgress<string> contentDelta = new ImmediateProgress<string>(delta =>
            {
                if (_disposing || cancellationToken.IsCancellationRequested || String.IsNullOrEmpty(delta))
                    return;
                if (!liveStarted)
                {
                    AppendMessage("ArcMap AI", "", Color.FromArgb(35, 46, 62));
                    liveStarted = true;
                }
                AppendStreamingText(delta);
                finalStreamed = true;
                if (_runProgress != "正在输出回复")
                {
                    _runProgress = "正在输出回复";
                    UpdateRunStatus();
                }
            });
            PendingChatRequest next = null;
            try
            {
                int commandIndex = 0;
                string answer = await _agent.RunAsync(request.Prompt, request.Image, progress, cancellationToken,
                    delegate(ToolExecutionTraceEntry entry)
                    {
                        commandIndex++;
                        _toolTracePanel.Add(commandIndex, entry);
                    }, contentDelta);
                if (!finalStreamed)
                    AppendMessage("ArcMap AI", answer, Color.FromArgb(35, 46, 62));
                string manual = _agent.LastReplicationManual;
                if (!String.IsNullOrEmpty(manual))
                    AppendMessage("ArcMap AI · 复刻操作说明", manual, Color.FromArgb(35, 46, 62));
                string savedAnswer = String.IsNullOrEmpty(manual)
                    ? answer
                    : answer + Environment.NewLine + Environment.NewLine + manual;
                bool saved = await Task.Run(() =>
                    _memory.AppendExchange(request.Display, savedAnswer));
                if (saved)
                    _status.Text = (request.Replication ? "复刻流程已执行 · " : "完成 · ") + "会话已保存";
                else
                {
                    AppLog.Error("memory", _memory.LastError);
                    _status.Text = "完成，但会话记忆保存失败";
                }
            }
            catch (OperationCanceledException)
            {
                if (!_disposing)
                    _status.Text = _pendingRequests.Count > 0 ? "当前响应已停止，继续队列" : "已取消";
            }
            catch (Exception ex)
            {
                if (!_disposing)
                {
                    string message = ex is TimeoutException ? ex.Message : ex.GetBaseException().Message;
                    AppendMessage("错误", message, Color.FromArgb(180, 45, 45));
                    _status.Text = "失败";
                }
            }
            finally
            {
                _runTimer.Stop();
                if (Object.ReferenceEquals(_cancellation, cancellation))
                    _cancellation = null;
                try { cancellation.Dispose(); } catch { }
                if (!_disposing)
                {
                    if (_queuePanel.Visible)
                        SaveQueueEditor();
                    SetBusy(false);
                    next = _pendingRequests.RemoveFirst();
                    UpdateQueueUi();
                    _input.Focus();
                }
            }
            if (next != null)
                await RunRequestAsync(next);
        }

        private void CancelCurrentRunAndQueue()
        {
            int cleared = _pendingRequests.Count;
            _pendingRequests.Clear();
            UpdateQueueUi();
            if (_cancellation == null)
            {
                _status.Text = cleared > 0 ? "已清空 " + cleared + " 条排队消息" : "当前没有运行中的请求";
                return;
            }
            CancelCurrentRun(cleared > 0
                ? "正在取消，已清空 " + cleared + " 条排队消息"
                : "正在取消，当前工具完成后停止");
        }

        private void CancelCurrentRun(string progress)
        {
            CancellationTokenSource cancellation = _cancellation;
            if (cancellation == null)
                return;
            _cancel.Enabled = false;
            _runProgress = progress;
            UpdateRunStatus();
            if (cancellation.IsCancellationRequested)
                return;
            try { cancellation.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        private void ToggleQueueEditor()
        {
            if (_queuePanel.Visible)
            {
                SaveQueueEditor();
                HideQueueEditor();
                _input.Focus();
                return;
            }
            _queueRowStyle.Height = QueueEditorRowHeight;
            _queuePanel.Visible = true;
            RefreshQueueList(_queueEditingRequest);
            _rootLayout.PerformLayout();
            if (_queueList.Items.Count > 0)
                _queueEditor.Focus();
        }

        private void HideQueueEditor()
        {
            _queueRowStyle.Height = 0;
            _queuePanel.Visible = false;
            _queueEditingRequest = null;
            _queueEditor.Clear();
            _queueList.Items.Clear();
            _rootLayout.PerformLayout();
            UpdateQueueButtons();
        }

        private void RefreshQueueList(PendingChatRequest preferred)
        {
            if (!_queuePanel.Visible)
                return;
            _queueRefreshing = true;
            _queueList.BeginUpdate();
            try
            {
                _queueList.Items.Clear();
                int position = 0;
                int selectedIndex = -1;
                foreach (PendingChatRequest request in _pendingRequests.Items)
                {
                    position++;
                    if (Object.ReferenceEquals(request, preferred))
                        selectedIndex = position - 1;
                    _queueList.Items.Add(new QueueListItem { Request = request, Position = position });
                }
                if (_queueList.Items.Count > 0)
                {
                    _queueList.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
                    QueueListItem selected = _queueList.SelectedItem as QueueListItem;
                    if (selected != null && !Object.ReferenceEquals(_queueEditingRequest, selected.Request))
                    {
                        _queueEditingRequest = selected.Request;
                        _queueEditor.Text = selected.Request.Text;
                    }
                }
                else
                {
                    _queueEditingRequest = null;
                    _queueEditor.Clear();
                }
            }
            finally
            {
                _queueList.EndUpdate();
                _queueRefreshing = false;
            }
            UpdateQueueButtons();
        }

        private void QueueSelectionChanged(object sender, EventArgs e)
        {
            if (_queueRefreshing)
                return;
            SaveQueueEditor();
            QueueListItem selected = _queueList.SelectedItem as QueueListItem;
            _queueRefreshing = true;
            try
            {
                _queueEditingRequest = selected == null ? null : selected.Request;
                _queueEditor.Text = selected == null ? "" : selected.Request.Text;
            }
            finally
            {
                _queueRefreshing = false;
            }
            UpdateQueueButtons();
        }

        private void UpdateQueueButtons()
        {
            int index = _queueList.SelectedIndex;
            _queueUp.Enabled = _queuePanel.Visible && index > 0;
            _queueDown.Enabled = _queuePanel.Visible && index >= 0 && index < _queueList.Items.Count - 1;
            _queueSave.Enabled = _queuePanel.Visible && index >= 0;
        }

        private bool SaveQueueEditor()
        {
            PendingChatRequest request = _queueEditingRequest;
            if (request == null)
                return true;
            if (!_pendingRequests.Contains(request))
            {
                _status.Text = "该消息已开始执行，不能再修改";
                return false;
            }
            string text = _queueEditor.Text.Trim();
            if (text.Length == 0)
            {
                _status.Text = "队列消息内容不能为空";
                return false;
            }
            if (String.Equals(request.Text, text, StringComparison.Ordinal))
                return true;
            request.UpdateText(text);
            _status.Text = "已保存队列消息修改";
            return true;
        }

        private void MoveQueueMessage(int direction)
        {
            if (!SaveQueueEditor())
                return;
            QueueListItem selected = _queueList.SelectedItem as QueueListItem;
            PendingChatRequest request = selected == null ? _queueEditingRequest : selected.Request;
            if (_pendingRequests.Move(request, direction))
            {
                RefreshQueueList(request);
                _status.Text = "已调整队列顺序";
            }
        }

        private void UpdateQueueUi()
        {
            int count = _pendingRequests.Count;
            _queueButton.Text = count > 0 ? "队列 " + count : "队列";
            if (count == 0 && _queuePanel.Visible)
                HideQueueEditor();
            else if (_queuePanel.Visible)
                RefreshQueueList(_queueEditingRequest);
            _queueButton.Enabled = count > 0 || _queuePanel.Visible;
            if (_cancellation != null)
                UpdateRunStatus();
        }

        private void UpdateRunStatus()
        {
            if (_disposing)
                return;
            string progress = _runProgress;
            if (_pendingRequests.Count > 0)
                progress += " · 队列 " + _pendingRequests.Count;
            _status.Text = RunStatus.Format(progress, DateTime.UtcNow - _runStartedUtc);
        }

        private void SetBusy(bool busy)
        {
            _send.Text = busy ? "排队" : "发送";
            _send.Enabled = true;
            _interrupt.Enabled = busy;
            _cancel.Enabled = busy;
            _input.ReadOnly = false;
            _removeImage.Enabled = true;
            _removeFile.Enabled = true;
            _replicateButton.Enabled = !busy;
            _terrainButton.Enabled = !busy;
            _composerHint.Text = busy ? "Enter 排队 · Ctrl+Enter 插话" : "Enter 发送 · Shift+Enter 换行";
            if (busy) _status.Text = "正在处理…";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _disposing = true;
                if (_commandLayoutTimer != null)
                {
                    _commandLayoutTimer.Stop();
                    _commandLayoutTimer.Dispose();
                }
                if (_runTimer != null)
                {
                    _runTimer.Stop();
                    _runTimer.Dispose();
                }
                CancellationTokenSource cancellation = _cancellation;
                _cancellation = null;
                _pendingRequests.Clear();
                if (cancellation != null)
                {
                    try { cancellation.Cancel(); } catch { }
                    try { cancellation.Dispose(); } catch { }
                }
                try { _agent.Dispose(); } catch { }
                if (_externalToolSubscription != null)
                {
                    try { _externalToolSubscription.Dispose(); } catch { }
                }
            }
            base.Dispose(disposing);
        }

        private void OnExternalToolExecuted(ToolExecutionTraceEntry entry)
        {
            if (_disposing || IsDisposed || entry == null)
                return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<ToolExecutionTraceEntry>(OnExternalToolExecuted), entry);
                }
                catch { }
                return;
            }
            _toolTracePanel.AddExternal(entry);
        }

        private void AppendMessage(string role, string text, Color color)
        {
            _history.AppendMessage(role, text, color);
        }

        private void AppendStreamingText(string text)
        {
            _history.SelectionStart = _history.TextLength;
            _history.SelectionLength = 0;
            _history.SelectionFont = _history.Font;
            _history.SelectionColor = Color.FromArgb(45, 50, 58);
            _history.AppendText(text);
            _history.SelectionStart = _history.TextLength;
            _history.ScrollToCaret();
        }
    }
}
