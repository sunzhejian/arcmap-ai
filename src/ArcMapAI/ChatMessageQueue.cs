using System;
using System.Collections.Generic;
using System.Text;

namespace ArcMapAI
{
    internal sealed class PendingChatRequest
    {
        internal string Display;
        internal string Prompt;
        internal string Role = "你";
        internal string Text;
        internal ChatImageAttachment Image;
        internal List<ChatFileAttachment> Files = new List<ChatFileAttachment>();
        internal bool Replication;

        internal void UpdateText(string text)
        {
            Text = (text ?? "").Trim();
            StringBuilder display = new StringBuilder();
            if (Replication)
                display.AppendLine("【全方位复刻】");
            if (Image != null)
                display.Append("[图片 ").Append(Image.Width).Append("×").Append(Image.Height).Append("]\n");
            foreach (ChatFileAttachment file in Files)
                display.Append("[文件 ").Append(file.Name).Append("]\n");
            display.Append(Text);
            Display = display.ToString();
            Prompt = ChatFileAttachment.BuildPrompt(Text, Files);
            if (Replication)
                Prompt = ReplicationWorkflow.BuildPrompt(Prompt, Image, Files);
            else
                Prompt = IntentParadigms.AppendGuidance(Prompt, Text,
                    ReplicationWorkflow.HasReference(Image, Files), false);
        }
    }

    // 待执行消息的唯一顺序来源；UI 的查看、编辑和上下移动都作用于这里。
    internal sealed class ChatMessageQueue
    {
        private readonly LinkedList<PendingChatRequest> _items = new LinkedList<PendingChatRequest>();

        internal int Count { get { return _items.Count; } }

        internal IEnumerable<PendingChatRequest> Items { get { return _items; } }

        internal PendingChatRequest First { get { return _items.First == null ? null : _items.First.Value; } }

        internal void AddLast(PendingChatRequest request)
        {
            if (request == null) throw new ArgumentNullException("request");
            _items.AddLast(request);
        }

        internal void AddFirst(PendingChatRequest request)
        {
            if (request == null) throw new ArgumentNullException("request");
            _items.AddFirst(request);
        }

        internal PendingChatRequest RemoveFirst()
        {
            if (_items.First == null)
                return null;
            PendingChatRequest request = _items.First.Value;
            _items.RemoveFirst();
            return request;
        }

        internal bool Contains(PendingChatRequest request)
        {
            return request != null && _items.Contains(request);
        }

        internal bool Move(PendingChatRequest request, int direction)
        {
            if (direction != -1 && direction != 1)
                throw new ArgumentOutOfRangeException("direction");
            LinkedListNode<PendingChatRequest> node = request == null ? null : _items.Find(request);
            if (node == null)
                return false;
            if (direction < 0)
            {
                LinkedListNode<PendingChatRequest> previous = node.Previous;
                if (previous == null)
                    return false;
                _items.Remove(node);
                _items.AddBefore(previous, node);
                return true;
            }
            LinkedListNode<PendingChatRequest> next = node.Next;
            if (next == null)
                return false;
            _items.Remove(node);
            _items.AddAfter(next, node);
            return true;
        }

        internal void Clear()
        {
            _items.Clear();
        }
    }
}
