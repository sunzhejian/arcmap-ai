using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ArcMapAI
{
    // Paging only touches the saved transcript. Streaming replies and tool traces
    // can arrive after restore and must survive a request for earlier exchanges.
    internal sealed class ConversationTranscript : RichTextBox
    {
        private List<ChatMemoryTurn> _saved;
        private int _start;
        private int _afterHeader;

        internal int EarlierExchanges { get { return _start / 2; } }

        internal void ResetTranscript()
        {
            Clear();
            _saved = null;
            _start = 0;
        }

        internal void Restore(List<ChatMemoryTurn> turns, string heading)
        {
            ResetTranscript();
            if (turns.Count == 0) return;
            _saved = turns;
            _start = turns.Count;
            InsertMessage("会话记忆", heading, Color.Gray);
            _afterHeader = TextLength;
            LoadEarlier();
            Select(TextLength, 0);
            ScrollToCaret();
        }

        internal void LoadEarlier()
        {
            if (_start == 0) return;
            Select(_afterHeader, 0);
            int end = _start;
            _start = ConversationMemory.PageStart(_saved, end);
            for (int index = _start; index < end; index++)
            {
                ChatMemoryTurn turn = _saved[index];
                bool user = turn.Role == "user";
                InsertMessage(user ? "你" : "ArcMap AI", turn.Text,
                    user ? Color.FromArgb(24, 87, 164) : Color.FromArgb(35, 46, 62));
            }
            if (_start == 0) _saved = null;
            Select(_afterHeader, 0);
            ScrollToCaret();
        }

        internal void AppendMessage(string role, string text, Color color)
        {
            Select(TextLength, 0);
            InsertMessage(role, text, color);
            ScrollToCaret();
        }

        private void InsertMessage(string role, string text, Color color)
        {
            if (TextLength > 0) SelectedText = "\n\n";
            using (Font bold = new Font(Font, FontStyle.Bold))
                SelectionFont = bold;
            SelectionColor = color;
            SelectedText = role;
            SelectionFont = Font;
            SelectionColor = Color.FromArgb(45, 50, 58);
            SelectedText = "\n" + text;
        }
    }
}
