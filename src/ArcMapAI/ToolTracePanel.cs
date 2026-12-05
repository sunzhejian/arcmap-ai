using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ArcMapAI
{
    // A compact, collapsible tool execution log. Collapsed state uses one row;
    // expanded state has a fixed-height, independently scrollable detail view.
    // This keeps long SQL/JSON arguments from pushing conversation text away.
    internal sealed class ToolTracePanel : UserControl
    {
        internal const int CollapsedHeight = 30;
        internal const int ExpandedHeight = 190;
        private const int MaximumRows = 500;
        private const int EmGetFirstVisibleLine = 0x00CE;
        private const int EmLineScroll = 0x00B6;

        private readonly Button _toggle = new Button();
        private readonly TextBox _details = new TraceTextBox();
        private readonly List<string> _lines = new List<string>();
        private bool _expanded;
        private int _count;
        private int _done;
        private int _partial;
        private int _unsupported;
        private int _failed;
        private int _blocked;

        public ToolTracePanel()
        {
            Dock = DockStyle.Bottom;
            Height = CollapsedHeight;
            BackColor = Color.FromArgb(238, 244, 251);
            Padding = new Padding(2);
            DoubleBuffered = true;

            _toggle.Dock = DockStyle.Top;
            _toggle.Height = 26;
            _toggle.FlatStyle = FlatStyle.Flat;
            _toggle.FlatAppearance.BorderSize = 0;
            _toggle.BackColor = Color.FromArgb(232, 240, 250);
            _toggle.ForeColor = Color.FromArgb(28, 60, 96);
            _toggle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            _toggle.TextAlign = ContentAlignment.MiddleLeft;
            _toggle.Padding = new Padding(8, 0, 4, 0);
            _toggle.AccessibleName = "ToolTraceToggle";
            _toggle.Click += delegate { SetExpanded(!_expanded); };
            Controls.Add(_toggle);

            _details.Dock = DockStyle.Fill;
            _details.Multiline = true;
            _details.MaxLength = 0;
            _details.ReadOnly = true;
            _details.WordWrap = false;
            _details.ScrollBars = ScrollBars.Both;
            _details.BorderStyle = BorderStyle.FixedSingle;
            _details.BackColor = Color.White;
            _details.ForeColor = Color.FromArgb(40, 48, 60);
            _details.Font = new Font("Consolas", 9F);
            _details.AccessibleName = "ToolTraceDetails";
            _details.Visible = false;
            Controls.Add(_details);

            UpdateHeader();
        }

        public bool Expanded { get { return _expanded; } }

        public int EntryCount { get { return _count; } }

        public string ToggleText { get { return _toggle.Text; } }

        public string DetailText { get { return _details.Text; } }

        public void Add(int index, ToolExecutionTraceEntry entry)
        {
            if (entry == null)
                return;
            _count++;
            if (entry.Status == "done") _done++;
            else if (entry.Status == "partial") _partial++;
            else if (entry.Status == "unsupported") _unsupported++;
            else if (entry.Status == "failed") _failed++;
            else if (entry.Status == "blocked") _blocked++;
            string line = ToolExecutionTrace.FormatCompactLine(index, entry);
            int firstVisibleLine = _expanded ? GetFirstVisibleLine() : 0;
            bool followLatest = !_expanded || IsAtBottom(firstVisibleLine);
            int selectionStart = _details.SelectionStart;
            int selectionEnd = selectionStart + _details.SelectionLength;
            int removedRows = 0;
            int removedCharacters = 0;
            _lines.Add(line);
            while (_lines.Count > MaximumRows)
            {
                removedCharacters += _lines[0].Length + Environment.NewLine.Length;
                _lines.RemoveAt(0);
                removedRows++;
            }
            if (removedRows == 0)
            {
                _details.AppendText((_details.TextLength == 0 ? "" : Environment.NewLine) + line);
            }
            else
            {
                _details.Text = String.Join(Environment.NewLine, _lines.ToArray());
            }
            if (_expanded)
            {
                if (followLatest)
                {
                    _details.SelectionStart = _details.TextLength;
                    _details.SelectionLength = 0;
                    _details.ScrollToCaret();
                }
                else
                {
                    int restoredStart = Math.Min(_details.TextLength,
                        Math.Max(0, selectionStart - removedCharacters));
                    int restoredEnd = Math.Min(_details.TextLength,
                        Math.Max(restoredStart, selectionEnd - removedCharacters));
                    _details.SelectionStart = restoredStart;
                    _details.SelectionLength = restoredEnd - restoredStart;
                    ScrollToFirstVisibleLine(Math.Max(0, firstVisibleLine - removedRows));
                }
            }
            UpdateHeader();
        }

        public void AddExternal(ToolExecutionTraceEntry entry)
        {
            if (entry == null)
                return;
            Add(entry.Index > 0 ? entry.Index : _count + 1, entry);
        }

        public void Clear()
        {
            _lines.Clear();
            _count = 0;
            _done = 0;
            _partial = 0;
            _unsupported = 0;
            _failed = 0;
            _blocked = 0;
            _expanded = false;
            _details.Visible = false;
            Height = CollapsedHeight;
            _details.Text = "";
            UpdateHeader();
        }

        public void SetExpanded(bool expanded)
        {
            _expanded = expanded;
            _details.Visible = expanded;
            Height = expanded ? ExpandedHeight : CollapsedHeight;
            if (expanded)
            {
                _details.SelectionStart = _details.TextLength;
                _details.ScrollToCaret();
                _details.Focus();
            }
            UpdateHeader();
        }

        private bool IsAtBottom(int firstVisibleLine)
        {
            if (_details.TextLength == 0)
                return true;
            int visibleLines = Math.Max(1, _details.ClientSize.Height /
                Math.Max(1, _details.Font.Height));
            int lastLine = Math.Max(0, _details.GetLineFromCharIndex(_details.TextLength - 1));
            return firstVisibleLine + visibleLines >= lastLine + 1;
        }

        private int GetFirstVisibleLine()
        {
            if (!_details.IsHandleCreated)
                return 0;
            return SendMessage(_details.Handle, EmGetFirstVisibleLine,
                IntPtr.Zero, IntPtr.Zero).ToInt32();
        }

        private void ScrollToFirstVisibleLine(int line)
        {
            if (!_details.IsHandleCreated)
                return;
            int current = GetFirstVisibleLine();
            if (current != line)
                SendMessage(_details.Handle, EmLineScroll, IntPtr.Zero, new IntPtr(line - current));
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int message,
            IntPtr wParam, IntPtr lParam);

        private void UpdateHeader()
        {
            _toggle.Text = (_expanded ? "▾" : "▸") + " 工具执行记录 · " +
                _count.ToString() + " 条 · done=" + _done.ToString() +
                " · partial=" + _partial.ToString() +
                " · unsupported=" + _unsupported.ToString() +
                " · failed/blocked=" + (_failed + _blocked).ToString() +
                (_expanded ? " · 点击收起 / 滚轮查看" : " · 点击展开");
            _toggle.AccessibleDescription = "工具执行记录 " + _count.ToString() +
                " 条，done " + _done.ToString() + " 条，partial " +
                _partial.ToString() + " 条，unsupported " + _unsupported.ToString() +
                " 条，失败或拦截 " + (_failed + _blocked).ToString() + " 条";
        }

        // ArcMap's host message loop does not consistently forward mouse-wheel
        // messages to a native EDIT control. Handle them explicitly so scrolling
        // works both with a physical wheel and with standard WM_MOUSEWHEEL input.
        private sealed class TraceTextBox : TextBox
        {
            private const int WmMouseWheel = 0x020A;
            private const int WmVScroll = 0x0115;
            private const int SbLineUp = 0;
            private const int SbLineDown = 1;

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmMouseWheel)
                {
                    int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    int command = delta > 0 ? SbLineUp : SbLineDown;
                    int steps = Math.Max(1, Math.Abs(delta) / 120);
                    for (int i = 0; i < steps; i++)
                        SendMessage(Handle, WmVScroll, new IntPtr(command), IntPtr.Zero);
                    m.Result = IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }

            [DllImport("user32.dll", CharSet = CharSet.Auto)]
            private static extern IntPtr SendMessage(IntPtr hWnd, int message,
                IntPtr wParam, IntPtr lParam);
        }
    }
}
