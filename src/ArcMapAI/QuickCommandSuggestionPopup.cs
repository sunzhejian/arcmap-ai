using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ArcMapAI
{
    internal sealed class QuickCommandSuggestionPopup : UserControl
    {
        private const int MaximumVisibleRows = 5;
        private const int RowHeight = 48;
        private readonly ListBox _list = new ListBox();
        private readonly Label _heading = new Label();
        private readonly Label _hint = new Label();
        private readonly Label _footer = new Label();
        private readonly Font _titleFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        private readonly Font _detailFont = new Font("Microsoft YaHei UI", 7.8F);
        private readonly Font _badgeFont = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Bold);
        private IDictionary<string, int> _useCounts = new Dictionary<string, int>();

        public event Action<QuickCommand> CommandChosen;

        public QuickCommandSuggestionPopup()
        {
            Visible = false;
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9F);
            DoubleBuffered = true;
            Padding = new Padding(1);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            Panel header = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.FromArgb(246, 249, 253) };
            _heading.AutoSize = false;
            _heading.AutoEllipsis = true;
            _heading.Text = "GIS 指令集";
            _heading.Font = new Font(Font, FontStyle.Bold);
            _heading.ForeColor = Color.FromArgb(35, 55, 78);
            _heading.Location = new Point(10, 7);
            _heading.Height = 21;
            header.Controls.Add(_heading);
            _hint.AutoSize = true;
            _hint.Text = "↑↓ 或点击选择";
            _hint.ForeColor = Color.FromArgb(121, 136, 153);
            _hint.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _hint.Location = new Point(280, 10);
            header.Controls.Add(_hint);
            header.Resize += delegate
            {
                _hint.Left = header.ClientSize.Width - _hint.Width - 10;
                _heading.Width = Math.Max(80, _hint.Left - 20);
            };

            _footer.Dock = DockStyle.Bottom;
            _footer.Height = 27;
            _footer.TextAlign = ContentAlignment.MiddleLeft;
            _footer.Padding = new Padding(10, 0, 4, 0);
            _footer.BackColor = Color.FromArgb(249, 251, 254);
            _footer.ForeColor = Color.FromArgb(105, 119, 135);
            _footer.Text = "↑↓ 选择 · Enter 填入 · Esc 关闭";

            _list.Dock = DockStyle.Fill;
            _list.BorderStyle = BorderStyle.None;
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = RowHeight;
            _list.IntegralHeight = false;
            _list.BackColor = Color.White;
            _list.Font = Font;
            _list.DrawItem += DrawCommand;
            _list.MouseMove += ListMouseMove;
            _list.MouseDown += ListMouseDown;

            Controls.Add(_list);
            Controls.Add(_footer);
            Controls.Add(header);
        }

        public int CommandCount
        {
            get { return _list.Items.Count; }
        }

        public QuickCommand SelectedCommand
        {
            get { return _list.SelectedItem as QuickCommand; }
        }

        public int HeightForCount(int count)
        {
            int rows = Math.Max(1, Math.Min(count, MaximumVisibleRows));
            return 34 + rows * RowHeight + 27 + 2;
        }

        public void SetCommands(IList<QuickCommand> commands, string query, IDictionary<string, int> useCounts)
        {
            _useCounts = useCounts ?? new Dictionary<string, int>();
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                if (commands != null)
                {
                    foreach (QuickCommand command in commands)
                        _list.Items.Add(command);
                }
            }
            finally
            {
                _list.EndUpdate();
            }
            if (_list.Items.Count > 0)
                _list.SelectedIndex = 0;
            _heading.Text = String.IsNullOrWhiteSpace(query) ? "GIS 指令集" : "指令 · " + query;
            _footer.Text = "共 " + _list.Items.Count + " 条 · ↑↓ 选择 · Enter 填入 · Esc 关闭";
        }

        public void MoveSelection(int delta)
        {
            if (_list.Items.Count == 0)
                return;
            int index = _list.SelectedIndex < 0 ? 0 : _list.SelectedIndex + delta;
            if (index < 0) index = _list.Items.Count - 1;
            if (index >= _list.Items.Count) index = 0;
            _list.SelectedIndex = index;
        }

        public void ActivateSelected()
        {
            QuickCommand command = SelectedCommand;
            if (command == null)
                return;
            Action<QuickCommand> handler = CommandChosen;
            if (handler != null)
                handler(command);
        }

        private void ListMouseMove(object sender, MouseEventArgs e)
        {
            int index = _list.IndexFromPoint(e.Location);
            if (index >= 0 && index != _list.SelectedIndex)
                _list.SelectedIndex = index;
        }

        private void ListMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;
            int index = _list.IndexFromPoint(e.Location);
            if (index < 0)
                return;
            _list.SelectedIndex = index;
            ActivateSelected();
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

            int badgeWidth = 44;
            Rectangle titleBounds = new Rectangle(e.Bounds.Left + 10, e.Bounds.Top + 5, e.Bounds.Width - badgeWidth - 22, 21);
            TextRenderer.DrawText(e.Graphics, command.Title, _titleFont, titleBounds,
                Color.FromArgb(34, 48, 66), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            string detail = command.Prompt;
            int useCount;
            if (_useCounts.TryGetValue(command.Id, out useCount) && useCount > 0)
                detail = "已用 " + useCount + " 次 · " + detail;
            if (detail.Length > 48)
                detail = detail.Substring(0, 48) + "...";
            Rectangle detailBounds = new Rectangle(e.Bounds.Left + 10, e.Bounds.Top + 25, e.Bounds.Width - 20, 17);
            TextRenderer.DrawText(e.Graphics, detail, _detailFont, detailBounds,
                Color.FromArgb(116, 128, 141), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            Rectangle badge = new Rectangle(e.Bounds.Right - badgeWidth - 9, e.Bounds.Top + 9, badgeWidth, 18);
            using (SolidBrush badgeBrush = new SolidBrush(selected ? Color.FromArgb(42, 111, 219) : Color.FromArgb(236, 241, 247)))
                e.Graphics.FillRectangle(badgeBrush, badge);
            TextRenderer.DrawText(e.Graphics, command.Category, _badgeFont, badge,
                selected ? Color.White : Color.FromArgb(84, 103, 125),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (Pen divider = new Pen(Color.FromArgb(239, 243, 248)))
                e.Graphics.DrawLine(divider, e.Bounds.Left + 8, e.Bounds.Bottom - 1, e.Bounds.Right - 8, e.Bounds.Bottom - 1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle,
                Color.FromArgb(177, 196, 218), 1, ButtonBorderStyle.Solid,
                Color.FromArgb(177, 196, 218), 1, ButtonBorderStyle.Solid,
                Color.FromArgb(177, 196, 218), 1, ButtonBorderStyle.Solid,
                Color.FromArgb(177, 196, 218), 1, ButtonBorderStyle.Solid);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _titleFont.Dispose();
                _detailFont.Dispose();
                _badgeFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
