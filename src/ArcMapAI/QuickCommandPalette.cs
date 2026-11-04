using System;
using System.Drawing;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class QuickCommandPalette : Form
    {
        private readonly TextBox _search = new TextBox();
        private readonly ListBox _list = new ListBox();
        private readonly Label _count = new Label();
        private readonly Font _titleFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        private readonly Font _detailFont = new Font("Microsoft YaHei UI", 8F);
        private readonly Font _categoryFont = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold);

        public string SelectedPrompt { get; private set; }

        private QuickCommandPalette()
        {
            Text = "ArcMap AI · 指令集";
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;
            ClientSize = new Size(520, 478);
            MinimumSize = new Size(420, 360);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            KeyPreview = true;
            Padding = new Padding(16, 12, 16, 12);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            Controls.Add(root);

            Panel heading = new Panel { Dock = DockStyle.Fill };
            Label title = new Label
            {
                Text = "GIS 指令集",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
                ForeColor = Color.FromArgb(28, 42, 60),
                Location = new Point(0, 1)
            };
            heading.Controls.Add(title);
            Label subtitle = new Label
            {
                Text = "选择一条任务模板，填入输入框后可以继续修改。",
                AutoSize = true,
                ForeColor = Color.Gray,
                Location = new Point(1, 30)
            };
            heading.Controls.Add(subtitle);
            root.Controls.Add(heading, 0, 0);

            Panel searchBar = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 3, 0, 5) };
            Label searchLabel = new Label { Text = "搜索", AutoSize = true, ForeColor = Color.DimGray, Location = new Point(1, 9) };
            searchBar.Controls.Add(searchLabel);
            _search.Location = new Point(43, 3);
            _search.Height = 28;
            _search.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            _search.Width = searchBar.Width - 43;
            _search.TextChanged += delegate { ApplyFilter(); };
            _search.KeyDown += SearchKeyDown;
            searchBar.Controls.Add(_search);
            searchBar.Resize += delegate { _search.Width = searchBar.ClientSize.Width - 43; };
            root.Controls.Add(searchBar, 0, 1);

            _list.Dock = DockStyle.Fill;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = 54;
            _list.IntegralHeight = false;
            _list.Font = Font;
            _list.DrawItem += DrawCommand;
            _list.DoubleClick += delegate { Choose(); };
            _list.KeyDown += ListKeyDown;
            root.Controls.Add(_list, 0, 2);

            TableLayoutPanel footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            _count.AutoSize = true;
            _count.Anchor = AnchorStyles.Left;
            _count.ForeColor = Color.DimGray;
            footer.Controls.Add(_count, 0, 0);
            Button choose = new Button
            {
                Text = "填入输入框",
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(42, 111, 219),
                ForeColor = Color.White,
                Margin = new Padding(6, 3, 0, 0)
            };
            choose.Click += delegate { Choose(); };
            footer.Controls.Add(choose, 1, 0);
            root.Controls.Add(footer, 0, 3);

            Shown += delegate { _search.Focus(); };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                    DialogResult = DialogResult.Cancel;
            };
            ApplyFilter();
        }

        public static string Pick(IWin32Window owner)
        {
            using (QuickCommandPalette palette = new QuickCommandPalette())
            {
                return palette.ShowDialog(owner) == DialogResult.OK ? palette.SelectedPrompt : null;
            }
        }

        private void ApplyFilter()
        {
            string query = _search.Text;
            QuickCommand previous = _list.SelectedItem as QuickCommand;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (QuickCommand command in QuickCommands.All)
                {
                    if (command.Matches(query))
                        _list.Items.Add(command);
                }
            }
            finally
            {
                _list.EndUpdate();
            }
            _count.Text = "共 " + _list.Items.Count + " 条 · ↑↓ 选择，Enter 填入，Esc 取消";
            if (_list.Items.Count > 0)
            {
                int index = previous == null ? 0 : _list.Items.IndexOf(previous);
                _list.SelectedIndex = index >= 0 ? index : 0;
            }
        }

        private void SearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down && _list.Items.Count > 0)
            {
                _list.Focus();
                if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Choose();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                DialogResult = DialogResult.Cancel;
            }
        }

        private void ListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Choose();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                DialogResult = DialogResult.Cancel;
            }
        }

        private void Choose()
        {
            QuickCommand command = _list.SelectedItem as QuickCommand;
            if (command == null)
                return;
            SelectedPrompt = command.Prompt;
            DialogResult = DialogResult.OK;
        }

        private void DrawCommand(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _list.Items.Count)
                return;
            QuickCommand command = _list.Items[e.Index] as QuickCommand;
            if (command == null)
                return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color background = selected ? Color.FromArgb(231, 240, 253) : Color.White;
            using (SolidBrush brush = new SolidBrush(background))
                e.Graphics.FillRectangle(brush, e.Bounds);
            if (selected)
            {
                using (Pen pen = new Pen(Color.FromArgb(42, 111, 219)))
                    e.Graphics.DrawRectangle(pen, e.Bounds.Left, e.Bounds.Top, e.Bounds.Width - 1, e.Bounds.Height - 1);
            }

            int categoryWidth = 52;
            Rectangle titleBounds = new Rectangle(e.Bounds.Left + 12, e.Bounds.Top + 7, e.Bounds.Width - categoryWidth - 24, 22);
            TextRenderer.DrawText(e.Graphics, command.Title, _titleFont, titleBounds,
                Color.FromArgb(34, 48, 66), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            string detail = command.Prompt.Length > 74 ? command.Prompt.Substring(0, 74) + "..." : command.Prompt;
            Rectangle detailBounds = new Rectangle(e.Bounds.Left + 12, e.Bounds.Top + 29, e.Bounds.Width - 24, 19);
            TextRenderer.DrawText(e.Graphics, detail, _detailFont, detailBounds,
                Color.FromArgb(112, 122, 134), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            Rectangle badge = new Rectangle(e.Bounds.Right - categoryWidth - 10, e.Bounds.Top + 12, categoryWidth, 19);
            using (SolidBrush badgeBrush = new SolidBrush(selected ? Color.FromArgb(42, 111, 219) : Color.FromArgb(236, 241, 247)))
                e.Graphics.FillRectangle(badgeBrush, badge);
            TextRenderer.DrawText(e.Graphics, command.Category, _categoryFont, badge,
                selected ? Color.White : Color.FromArgb(84, 103, 125),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (Pen divider = new Pen(Color.FromArgb(238, 242, 247)))
                e.Graphics.DrawLine(divider, e.Bounds.Left + 10, e.Bounds.Bottom - 1, e.Bounds.Right - 10, e.Bounds.Bottom - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _titleFont.Dispose();
                _detailFont.Dispose();
                _categoryFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
