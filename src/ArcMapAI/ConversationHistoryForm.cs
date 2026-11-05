using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class ConversationHistoryForm : Form
    {
        private readonly ListBox _sessions = new ListBox();

        public ConversationSessionInfo SelectedSession { get; private set; }

        public ConversationHistoryForm(List<ConversationSessionInfo> sessions, string currentPath)
        {
            Text = "历史会话";
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(560, 400);
            MinimumSize = new Size(460, 320);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(12);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            Controls.Add(root);

            Label title = new Label
            {
                Text = "选择要恢复的会话，旧会话不会被新对话覆盖。",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(45, 50, 58)
            };
            root.Controls.Add(title, 0, 0);

            _sessions.Dock = DockStyle.Fill;
            _sessions.IntegralHeight = false;
            _sessions.DisplayMember = "DisplayLabel";
            _sessions.HorizontalScrollbar = true;
            _sessions.Font = new Font(Font.FontFamily, 9F);
            foreach (ConversationSessionInfo session in sessions)
                _sessions.Items.Add(session);
            for (int index = 0; index < _sessions.Items.Count; index++)
            {
                ConversationSessionInfo session = _sessions.Items[index] as ConversationSessionInfo;
                if (session != null && String.Equals(session.FilePath, currentPath,
                    StringComparison.OrdinalIgnoreCase))
                {
                    _sessions.SelectedIndex = index;
                    break;
                }
            }
            if (_sessions.SelectedIndex < 0 && _sessions.Items.Count > 0)
                _sessions.SelectedIndex = 0;
            _sessions.DoubleClick += delegate { OpenSelected(); };
            root.Controls.Add(_sessions, 0, 1);

            Label hint = new Label
            {
                Text = "会话保存在本机 AppData，只记录可见问答。",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.DimGray
            };
            root.Controls.Add(hint, 0, 2);

            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 5, 0, 0)
            };
            Button open = new Button
            {
                Text = "打开会话",
                Width = 92,
                Height = 29,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(42, 111, 219),
                ForeColor = Color.White
            };
            open.Click += delegate { OpenSelected(); };
            Button cancel = new Button
            {
                Text = "取消",
                Width = 72,
                Height = 29,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(246, 248, 251)
            };
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            buttons.Controls.Add(open);
            buttons.Controls.Add(cancel);
            root.Controls.Add(buttons, 0, 3);
            AcceptButton = open;
            CancelButton = cancel;
        }

        private void OpenSelected()
        {
            ConversationSessionInfo session = _sessions.SelectedItem as ConversationSessionInfo;
            if (session == null)
            {
                MessageBox.Show(this, "请先选择一个历史会话。", "历史会话",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SelectedSession = session;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
