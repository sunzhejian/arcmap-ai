using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class ConversationHistoryForm : Form
    {
        private readonly ConversationStore _store;
        private readonly TextBox _search = new TextBox { MaxLength = 160, Dock = DockStyle.Fill };
        private readonly CheckBox _archive = new CheckBox { Text = "已归档", AutoSize = true };
        private readonly ListView _sessions = new ListView();
        private readonly Label _hint = new Label();
        private readonly Button _open = ActionButton("打开会话");
        private readonly Button _rename = ActionButton("重命名");
        private readonly Button _export = ActionButton("导出");
        private readonly Button _move = ActionButton("归档");
        private CancellationTokenSource _pending;

        public ConversationSessionInfo SelectedSession { get; private set; }

        public ConversationHistoryForm(ConversationStore store)
        {
            _store = store;
            Text = "历史会话";
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(800, 438);
            MinimumSize = new Size(640, 330);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 4
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            TableLayoutPanel filters = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1,
                Margin = new Padding(0, 0, 0, 6)
            };
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            filters.Controls.Add(new Label
            {
                Text = "搜索标题和问答", AutoSize = true, Anchor = AnchorStyles.Left
            }, 0, 0);
            _search.Name = "HistorySearch";
            _search.AccessibleName = "搜索标题和问答";
            _search.TextChanged += delegate { RefreshList(true); };
            filters.Controls.Add(_search, 1, 0);
            _archive.Name = "ShowArchived";
            _archive.Anchor = AnchorStyles.Left;
            _archive.CheckedChanged += delegate { RefreshList(false); };
            filters.Controls.Add(_archive, 2, 0);
            root.Controls.Add(filters, 0, 0);

            _sessions.Name = "HistoryResults";
            _sessions.Dock = DockStyle.Fill;
            _sessions.View = View.Details;
            _sessions.FullRowSelect = true;
            _sessions.MultiSelect = false;
            _sessions.HideSelection = false;
            _sessions.ShowItemToolTips = true;
            _sessions.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _sessions.Columns.Add("会话");
            _sessions.Columns.Add("问答片段");
            _sessions.Columns.Add("最近交流", 146);
            _sessions.Columns.Add("轮数", 50, HorizontalAlignment.Center);
            _sessions.Resize += delegate
            {
                int available = Math.Max(320, _sessions.ClientSize.Width - 220);
                _sessions.Columns[0].Width = available * 2 / 5;
                _sessions.Columns[1].Width = available - _sessions.Columns[0].Width;
            };
            _sessions.SelectedIndexChanged += delegate { UpdateActions(); };
            _sessions.ItemActivate += delegate { OpenSelected(); };
            root.Controls.Add(_sessions, 0, 1);

            _hint.Dock = DockStyle.Fill;
            _hint.AutoEllipsis = true;
            _hint.Height = Font.Height + 5;
            _hint.UseMnemonic = false;
            _hint.Margin = new Padding(4, 6, 4, 8);
            _hint.ForeColor = Color.DimGray;
            root.Controls.Add(_hint, 0, 2);
            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
                Margin = Padding.Empty
            };
            _open.FlatStyle = FlatStyle.Flat;
            _open.FlatAppearance.BorderSize = 0;
            _open.BackColor = Color.FromArgb(42, 111, 219);
            _open.ForeColor = Color.White;
            _open.Click += delegate { OpenSelected(); };
            _rename.Click += delegate { RenameSelected(); };
            _export.Click += delegate { ExportSelected(); };
            _move.Name = "MoveSession";
            _move.Click += delegate { MoveSelected(); };
            Button close = ActionButton("关闭");
            close.DialogResult = DialogResult.Cancel;
            buttons.Controls.AddRange(new Control[] { _open, close, _export, _rename, _move });
            root.Controls.Add(buttons, 0, 3);
            AcceptButton = _open;
            CancelButton = close;
            UpdateActions();
            Shown += delegate { _search.Focus(); RefreshList(false); };
            FormClosed += delegate { CancelSearch(); };
        }

        private static Button ActionButton(string text)
        {
            return new Button
            {
                Text = text, AutoSize = true, MinimumSize = new Size(84, 31), FlatStyle = FlatStyle.System
            };
        }

        private ConversationSessionInfo Selection
        {
            get { return _sessions.SelectedItems.Count == 0 ? null : (ConversationSessionInfo)_sessions.SelectedItems[0].Tag; }
        }

        private bool IsCurrent(ConversationSessionInfo session)
        {
            return String.Equals(session.FilePath, _store.Current.FilePath, StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateActions()
        {
            ConversationSessionInfo selected = Selection;
            _open.Enabled = _rename.Enabled = selected != null && !_archive.Checked;
            _export.Enabled = selected != null;
            _move.Enabled = selected != null && !IsCurrent(selected);
            _move.Text = _archive.Checked ? "恢复" : "归档";
        }

        private void CancelSearch()
        {
            if (_pending == null) return;
            _pending.Cancel();
            _pending.Dispose();
            _pending = null;
        }

        private async void RefreshList(bool debounce, string preferredPath = null)
        {
            CancelSearch();
            _pending = new CancellationTokenSource();
            CancellationToken token = _pending.Token;
            string query = _search.Text;
            bool archived = _archive.Checked;
            _sessions.Items.Clear();
            UpdateActions();
            _hint.Text = "正在搜索本机会话…";
            ConversationSearchResult result = null;
            string error = null;
            try
            {
                if (debounce) await Task.Delay(200, token).ConfigureAwait(false);
                result = await Task.Run(() => _store.Search(query, archived, token), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { error = ex.GetBaseException().Message; }

            // ArcMap hosts WinForms inside its own message loop. There may be
            // no WindowsFormsSynchronizationContext to resume an await on.
            if (token.IsCancellationRequested) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (token.IsCancellationRequested || IsDisposed) return;
                    if (error != null) _hint.Text = "读取会话失败，" + error;
                    else Populate(result, preferredPath ?? _store.Current.FilePath);
                }));
            }
            catch (InvalidOperationException)
            {
                // A closed window may no longer have a handle to dispatch to.
                if (!token.IsCancellationRequested && !IsDisposed)
                    AppLog.Error("memory", "历史会话窗口不可用，未能显示搜索结果。");
            }
        }

        private void Populate(ConversationSearchResult result, string preferredPath)
        {
            ListViewItem preferred = null;
            _sessions.BeginUpdate();
            try
            {
                foreach (ConversationSessionInfo session in result.Matches)
                {
                    ListViewItem item = new ListViewItem(new[]
                    {
                        (IsCurrent(session) ? "当前 · " : "") + session.Title, session.Preview,
                        session.LocalTime, (session.TurnCount / 2).ToString()
                    });
                    item.Tag = session;
                    item.ToolTipText = session.Title + Environment.NewLine + session.Preview;
                    if (IsCurrent(session)) item.ForeColor = Color.FromArgb(24, 87, 164);
                    _sessions.Items.Add(item);
                    if (String.Equals(session.FilePath, preferredPath, StringComparison.OrdinalIgnoreCase))
                        preferred = item;
                }
            }
            finally { _sessions.EndUpdate(); }
            if (_sessions.Items.Count > 0)
            {
                ListViewItem item = preferred ?? _sessions.Items[0];
                item.Selected = item.Focused = true;
                item.EnsureVisible();
            }
            _hint.Text = (result.Matches.Count == 0 ? "没有匹配的会话" : "共 " + result.Matches.Count + " 个会话") +
                (result.Skipped == 0 ? "" : "，跳过 " + result.Skipped + " 个空白或无法读取的文件") +
                (_archive.Checked ? "  ·  恢复后可在历史列表中打开" : "  ·  空格分隔多个关键词  ·  切换会话后可归档当前对话");
            UpdateActions();
        }

        private void OpenSelected()
        {
            if (!_open.Enabled || Selection == null) return;
            SelectedSession = Selection;
            DialogResult = DialogResult.OK;
        }

        private void RenameSelected()
        {
            ConversationSessionInfo session = Selection;
            if (session == null || !_rename.Enabled) return;
            using (Form dialog = new Form
            {
                Text = "重命名会话", StartPosition = FormStartPosition.CenterParent, Font = Font,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, ClientSize = new Size(430, 105), Padding = new Padding(12)
            })
            {
                TextBox title = new TextBox
                {
                    Dock = DockStyle.Top, Text = session.Title, MaxLength = ConversationMemory.MaximumTitleCharacters
                };
                Button save = ActionButton("保存");
                save.DialogResult = DialogResult.OK;
                save.Enabled = !String.IsNullOrWhiteSpace(title.Text);
                title.TextChanged += delegate { save.Enabled = !String.IsNullOrWhiteSpace(title.Text); };
                Button cancel = ActionButton("取消");
                cancel.DialogResult = DialogResult.Cancel;
                FlowLayoutPanel actions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true
                };
                actions.Controls.AddRange(new Control[] { save, cancel });
                dialog.Controls.AddRange(new Control[] { title, actions });
                dialog.AcceptButton = save;
                dialog.CancelButton = cancel;
                title.SelectAll();
                if (dialog.ShowDialog(this) != DialogResult.OK || session.Title == title.Text.Trim()) return;
                try
                {
                    _store.Rename(session.FilePath, title.Text);
                    RefreshList(false, session.FilePath);
                }
                catch (Exception ex) { ReportError(ex); }
            }
        }

        private void ExportSelected()
        {
            ConversationSessionInfo session = Selection;
            if (session == null) return;
            using (SaveFileDialog dialog = new SaveFileDialog
            {
                Title = "导出已保存的问答到新文件", Filter = "文本文件 (*.txt)|*.txt|Markdown (*.md)|*.md",
                FileName = "ArcMapAI-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
                AddExtension = true, OverwritePrompt = false, RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    _store.Export(session.FilePath, _archive.Checked, dialog.FileName);
                    _hint.Text = "已导出 " + (session.TurnCount / 2) + " 轮问答，文件保存在 " + dialog.FileName;
                }
                catch (Exception ex) { ReportError(ex); }
            }
        }

        private void MoveSelected()
        {
            ConversationSessionInfo session = Selection;
            if (session == null || !_move.Enabled) return;
            if (!_archive.Checked && MessageBox.Show(this, "归档“" + session.Title +
                "”？可勾选“已归档”查看和恢复。", "归档会话", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                _store.MoveSession(session.FilePath, !_archive.Checked);
                RefreshList(false);
            }
            catch (Exception ex) { ReportError(ex); }
        }

        private void ReportError(Exception ex)
        {
            MessageBox.Show(this, ex.GetBaseException().Message, "历史会话", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
