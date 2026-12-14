using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using ArcMapAI;

namespace CoreTests
{
    internal static partial class Program
    {
        private static void TestConversationManagement()
        {
            string root = Path.Combine(Path.GetTempPath(), "ArcMapAI-sessions-" + Guid.NewGuid().ToString("N"));
            string directory = Path.Combine(root, "sessions");
            try
            {
                ConversationStore store = ConversationStore.LoadFrom(directory);
                string old = store.Current.FilePath;
                File.WriteAllText(old, @"{""SchemaVersion"":1,""Extra"":""keep"",""UpdatedUtc"":""2026-01-01T00:00:00Z"",
                    ""Turns"":[{""Role"":""user"",""Text"":""河网\n制图""},{""Role"":""assistant"",
                    ""Text"":""已检查 DEM\n图层""}]}", Encoding.UTF8);
                File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
                DateTime lastWrite = File.GetLastWriteTimeUtc(old);
                Assert(store.Open(old) && store.Current.Title == "河网 制图", "旧格式应从首问生成单行标题");
                ConversationMemory active = store.StartNew();
                Assert(active.AppendExchange("行政区划", "使用等间距分级"), "保存当前会话");
                string current = active.FilePath;
                Assert(store.Search("河网  dem", false, CancellationToken.None).Matches[0].Preview.Contains("DEM"),
                    "跨问答检索须忽略大小写，并预览命中内容");
                Assert(store.Search("河网 区划", false, CancellationToken.None).Matches.Count == 0,
                    "多个关键词须命中同一个会话");
                ExpectFailure(delegate { store.Search("", false, new CancellationToken(true)); }, "过期查询应可取消");
                store.Rename(old, "  水系分析  ");
                Assert(File.GetLastWriteTimeUtc(old) == lastWrite && File.ReadAllText(old).Contains("keep"),
                    "重命名应保留最后交流时间和未识别字段");
                Assert(ConversationStore.LoadFrom(directory).Current.FilePath == current,
                    "改名不能将旧会话变成启动时的最近会话");
                Assert(store.Search("水系 dem", false, CancellationToken.None).Matches[0].Title == "水系分析",
                    "改名后应能同时搜索标题与问答");
                Assert(store.Current.Title == "行政区划", "改名不得切换当前会话");
                store.Rename(current, "行政区划配色");
                Assert(active.Title == "行政区划配色" && active.ForModel()[0].Text == "行政区划",
                    "改名应同步当前内存，不改变注入模型的上下文");
                active.AppendExchange("图例", "共 5 级");
                Assert(ConversationMemory.LoadFrom(current).Title == "行政区划配色", "续聊后自定义标题必须保留");
                string before = File.ReadAllText(current);
                ExpectFailure(delegate { store.Rename(current, " "); }, "拒绝空白标题");
                ExpectFailure(delegate { store.Rename(current, "新\n标题"); }, "拒绝多行标题");
                ExpectFailure(delegate { store.Rename(current, new string('长', 81)); }, "拒绝超长标题");
                ExpectFailure(delegate { store.MoveSession(current, true); }, "不得归档活跃会话");
                Assert(File.ReadAllText(current) == before, "拒绝的操作不得改写当前文件");

                string plain = Path.Combine(root, "问答 导出.txt");
                string markdown = Path.Combine(root, "问答.md");
                store.Export(current, false, plain);
                string saved = File.ReadAllText(plain, new UTF8Encoding(false, true));
                Assert(saved.Contains("行政区划配色") && saved.Contains("共 5 级") && saved.Contains("使用等间距分级"),
                    "文本导出必须包含标题与全部问答");
                Assert(!saved.Contains("SchemaVersion") && !saved.Contains("UpdatedUtc") && !saved.Contains("DEM"),
                    "导出不得附带存储结构或其他会话");
                ExpectFailure(delegate { store.Export(old, false, plain); }, "导出不得覆盖文件");
                Assert(File.ReadAllText(plain) == saved, "拒绝覆盖后已存在的导出文件应不变");
                ExpectFailure(delegate { store.Export(old, false, current); }, "禁止向会话 JSON 导出");
                string outside = Path.Combine(root, "outside.json");
                File.Copy(old, outside);
                ExpectFailure(delegate { store.MoveSession(outside, true); }, "归档不得移动目录外文件");
                ExpectFailure(delegate { store.Rename(outside, "越界"); }, "改名必须限定本机会话目录");
                string contents = File.ReadAllText(old);
                string archive = store.MoveSession(old, true);
                Assert(!File.Exists(old) && File.ReadAllText(archive) == contents, "归档应保留原始文件");
                Assert(store.ListSessions().Count == 1 && store.Search("DEM", true, CancellationToken.None).Matches.Count == 1,
                    "归档记录须单独搜索");
                store.Export(archive, true, markdown);
                string md = File.ReadAllText(markdown);
                Assert(md.Contains("## 你") && md.Contains("## ArcMap AI") && md.Contains("    已检查 DEM") &&
                    md.Contains("    图层") && !md.Contains("keep"), "Markdown 必须逐行保留原文并排除存储扩展字段");
                File.WriteAllText(old, "保留");
                ExpectFailure(delegate { store.MoveSession(archive, false); }, "恢复不得覆盖同名文件");
                Assert(File.ReadAllText(old) == "保留" && File.ReadAllText(archive) == contents, "发生冲突时两端均须保留");
                File.Delete(old);
                Assert(store.MoveSession(archive, false) == old && File.ReadAllText(old) == contents,
                    "恢复归档应返回原路径，内容保持一致");
                File.WriteAllText(Path.Combine(directory, "broken.json"), "{");
                using (FileStream large = File.Create(Path.Combine(directory, "too-large.json")))
                    large.SetLength(3 * 1024 * 1024);
                ConversationSearchResult result = store.Search("", false, CancellationToken.None);
                Assert(result.Skipped == 2 && result.Matches.Count == 2, "损坏或过大的会话不能中断正常搜索");
                Assert(Directory.GetFiles(directory, "*.tmp").Length == 0, "写入结束后不得留下暂存文件");
                bool checkThreads = Control.CheckForIllegalCrossThreadCalls;
                try
                {
                    Control.CheckForIllegalCrossThreadCalls = true;
                    TestHistoryDialog(store, old);
                }
                finally { Control.CheckForIllegalCrossThreadCalls = checkThreads; }
                Pass();
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static void TestHistoryDialog(ConversationStore store, string old)
        {
            using (ConversationHistoryForm form = new ConversationHistoryForm(store))
            {
                form.ShowInTaskbar = false;
                form.Show();
                TextBox filter = (TextBox)form.Controls.Find("HistorySearch", true)[0];
                ListView list = (ListView)form.Controls.Find("HistoryResults", true)[0];
                CheckBox archived = (CheckBox)form.Controls.Find("ShowArchived", true)[0];
                Button move = (Button)form.Controls.Find("MoveSession", true)[0];
                WaitForHistory(delegate { return list.Items.Count == 2; });
                Assert(list.SelectedItems.Count == 1 && !move.Enabled, "默认定位当前会话并禁用归档");
                filter.Text = "区划";
                filter.Text = "dem";
                WaitForHistory(delegate { return list.Items.Count == 1; });
                Assert(list.Items[0].Text == "水系分析" && move.Enabled, "快速输入只展示最后一次搜索结果");
                string archive = store.MoveSession(old, true);
                archived.Checked = true;
                Assert(!move.Enabled && list.Items.Count == 0, "切换到归档后清除旧选中项");
                WaitForHistory(delegate { return list.Items.Count == 1; });
                Assert(move.Enabled && move.Text == "恢复" && !((Button)form.AcceptButton).Enabled,
                    "归档列表允许恢复，不能直接续聊");
                move.PerformClick();
                Assert(File.Exists(old) && !File.Exists(archive), "点击恢复后应将会话原样移回");
                archived.Checked = false;
                WaitForHistory(delegate { return list.Items.Count == 1; });
                ((Button)form.AcceptButton).PerformClick();
                Assert(form.SelectedSession != null && form.SelectedSession.FilePath == old,
                    "打开操作应选择当前搜索命中的会话");
                form.Close();
            }
        }

        private static void WaitForHistory(Func<bool> ready)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (!ready() && clock.ElapsedMilliseconds < 5000)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Assert(ready(), "历史会话窗口未在预期时间内显示结果");
        }

        private static void TestConversationTranscript()
        {
            List<ChatMemoryTurn> turns = new List<ChatMemoryTurn>();
            for (int i = 0; i < 18; i++)
            {
                turns.Add(new ChatMemoryTurn("user", "提问" + i.ToString("D2")));
                turns.Add(new ChatMemoryTurn("assistant", "回答" + i.ToString("D2") + "\n下一行"));
            }
            using (ConversationTranscript view = new ConversationTranscript { ReadOnly = true })
            {
                view.CreateControl();
                view.Restore(turns, "共 18 轮");
                Assert(view.EarlierExchanges == 10 && view.Text.Contains("提问10") &&
                    !view.Text.Contains("回答09") && view.Text.Contains("回答17"), "首次仅显示最新 8 轮");
                view.AppendMessage("你", "刚刚发送", Color.Blue);
                view.AppendMessage("ArcMap AI", "最新回复", Color.Black);
                view.LoadEarlier();
                Assert(view.EarlierExchanges == 2 && view.Text.Contains("回答02") &&
                    !view.Text.Contains("提问01"), "第二页应往前追加完整的 8 轮");
                view.LoadEarlier();
                view.LoadEarlier();
                string text = view.Text;
                Assert(view.EarlierExchanges == 0 && text.StartsWith("会话记忆") && text.EndsWith("最新回复"),
                    "翻页不得清空标题或新回复");
                int previous = 0;
                foreach (ChatMemoryTurn turn in turns)
                {
                    int index = text.IndexOf(turn.Text, StringComparison.Ordinal);
                    Assert(index > previous && text.LastIndexOf(turn.Text, StringComparison.Ordinal) == index,
                        "翻页后每条历史应只出现一次且顺序正确");
                    previous = index;
                }
                turns[35].Text = new string('图', 18000);
                view.Restore(turns, "超长会话");
                Assert(view.EarlierExchanges == 17 && view.Text.Contains(turns[35].Text),
                    "超出字符预算也应显示最近一轮完整问答");
                string large = new string('图', 23000);
                turns[34].Text = turns[35].Text = large;
                turns[32].Text = turns[33].Text = large;
                view.Restore(turns, "长回复");
                view.LoadEarlier();
                Assert(view.EarlierExchanges == 16 && view.TextLength > 92000,
                    "多页长文本不得受到普通文本框的 32K 限制");
                view.ResetTranscript();
                view.LoadEarlier();
                Assert(view.TextLength == 0 && view.EarlierExchanges == 0, "新会话不应残留旧分页");
            }
            Pass();
        }
    }
}
