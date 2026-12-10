using System;
using System.Collections.Generic;
using System.Text;

namespace ArcMapAI
{
    // 底层指令范式（类似 skill，但只是“软准备”）：按用户原话识别意图，把对应的
    // 建议流程追加到提示词里。范式不锁死工具、不拦截消息，也不覆盖用户的明确要求；
    // 识别不到就按普通对话处理，识别错了用户也可以直接改写指令。
    internal sealed class IntentParadigm
    {
        internal readonly string Id;
        internal readonly string Title;
        internal readonly string[] Strong;
        internal readonly string[] Actions;
        internal readonly string[] Weak;
        internal readonly string[] Suppressors;
        internal readonly string[] Directives;
        internal readonly string Guidance;
        internal readonly int Threshold;
        internal readonly int ReferenceThreshold;

        internal IntentParadigm(string id, string title, string[] strong, string[] actions, string[] weak,
            string[] suppressors, string[] directives, string guidance, int threshold, int referenceThreshold)
        {
            Id = id;
            Title = title;
            Strong = strong ?? new string[0];
            Actions = actions ?? new string[0];
            Weak = weak ?? new string[0];
            Suppressors = suppressors ?? new string[0];
            Directives = directives ?? new string[0];
            Guidance = guidance ?? "";
            Threshold = threshold;
            ReferenceThreshold = referenceThreshold;
        }
    }

    internal sealed class IntentMatch
    {
        internal readonly IntentParadigm Paradigm;
        internal readonly int Score;
        internal readonly int Order;
        internal readonly List<string> Hits;

        internal IntentMatch(IntentParadigm paradigm, int score, int order, List<string> hits)
        {
            Paradigm = paradigm;
            Score = score;
            Order = order;
            Hits = hits ?? new List<string>();
        }
    }

    internal sealed class IntentDetection
    {
        internal readonly List<IntentMatch> Matches;

        internal IntentDetection(List<IntentMatch> matches)
        {
            Matches = matches ?? new List<IntentMatch>();
        }

        internal bool Has(string id)
        {
            foreach (IntentMatch match in Matches)
            {
                if (String.Equals(match.Paradigm.Id, id, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        internal bool Replication { get { return Has(IntentParadigms.ReplicationId); } }
    }

    internal static class IntentParadigms
    {
        internal const string ReplicationId = "replication";
        internal const int StrongWeight = 100;
        internal const int ActionWeight = 35;
        internal const int WeakWeight = 25;
        internal const int MaximumGuidanceParadigms = 3;

        public static readonly IntentParadigm[] All = Build();

        private static IntentParadigm[] Build()
        {
            return new[]
            {
                new IntentParadigm(ReplicationId, "复刻",
                    new[]
                    {
                        "复刻", "复现", "还原成", "还原为", "仿制", "仿照", "照着做", "照着这个", "照着这张",
                        "照着参考", "照图", "按图复刻", "做成一样", "做成和", "做得和", "和参考图一样",
                        "和这张图一样", "和截图一样", "一模一样", "replicate", "reproduce", "recreate",
                        "copy the style", "same as the reference", "match the reference"
                    },
                    new[]
                    {
                        "做成", "画成", "改成", "调成", "调整成", "做出来", "按这张", "按这个", "按参考",
                        "照这个", "照这张", "make it look", "look like", "same as"
                    },
                    new[]
                    {
                        "参考图", "参考截图", "参考文件", "截图", "这张图", "目标图", "样式", "配色", "外观",
                        "一样", "相同", "类似", "这样", "reference", "screenshot", "style"
                    },
                    new[]
                    {
                        "怎么复刻", "如何复刻", "怎样复刻", "复刻步骤", "复刻流程", "复刻教程", "复刻原理",
                        "手动复刻", "怎么手动", "如何手动", "手动做", "手动操作", "操作步骤", "教我",
                        "为什么", "是什么", "how to replicate", "how do i replicate", "manual steps",
                        "step by step", "tutorial"
                    },
                    new[]
                    {
                        "帮我", "麻烦", "现在就", "开始", "执行", "直接", "做一份", "做出", "复刻出", "照着做",
                        "please", "go ahead", "do it"
                    },
                    "用户要求按参考材料复刻：走【全方位复刻任务】协议（读取参考 → 核对基准 → 清单 → 执行 → 核验 → 汇报），参考缺失时先向用户索取参考截图或文件，不要臆测目标外观。",
                    85, 55),
                new IntentParadigm("manual", "操作说明",
                    new[]
                    {
                        "怎么", "如何", "怎样", "步骤", "手动", "教程", "操作说明", "教我", "how to",
                        "how do i", "step by step", "manual", "tutorial"
                    },
                    new string[0],
                    new[] { "为什么", "原理", "说明", "why", "explain" },
                    new string[0],
                    new string[0],
                    "用户想要操作方法或原理：优先给出 ArcMap 英文界面路径加中文对照的逐步说明（例如 Layer Properties → Symbology → Classified（图层属性 → 符号系统 → 分级）），不要擅自调用写入类工具；只有用户明确要求执行时才调用工具。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("export", "导出",
                    new[] { "导出", "出图", "另存为", "保存为图片", "export" },
                    new string[0],
                    new[] { "png", "jpg", "jpeg", "pdf", "dpi", "分辨率", "打印" },
                    new string[0],
                    new string[0],
                    "导出前先确认目标路径、格式与 DPI；目标文件必须不存在，禁止覆盖；用 export_map 并在汇报里给出真实输出路径与像素尺寸。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("symbology", "符号与配色",
                    new[]
                    {
                        "配色", "色带", "符号", "渲染", "分级配色", "唯一值", "专题图", "改颜色", "换颜色",
                        "symbology", "color ramp", "renderer", "graduated", "unique value"
                    },
                    new string[0],
                    new[] { "颜色", "彩色", "黑白", "好看", "颜色方案" },
                    new string[0],
                    new string[0],
                    "改显示前先读取真实状态（list_layers / get_layer_fields / get_raster_info / get_layer_style），再调用符号工具；只改当前 MXD 显示，不改源数据；字段名必须来自 get_layer_fields。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("labels", "标注",
                    new[] { "标注", "标签", "注记", "label" },
                    new string[0],
                    new string[0],
                    new string[0],
                    new string[0],
                    "标注前用 get_layer_fields 确认字段；set_layer_labels 只改显示，不改数据。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("layout", "版面整饰",
                    new[]
                    {
                        "整饰", "布局", "版面", "图例", "比例尺", "指北针", "标题", "layout", "legend",
                        "scale bar", "north arrow", "title"
                    },
                    new string[0],
                    new[] { "排版", "页面", "page" },
                    new string[0],
                    new string[0],
                    "版面操作先确认当前视图与页面尺寸；参考是 MXD 时优先 apply_reference_layout 按原生载荷恢复，不要用 compose_map_layout 生成近似布局冒充参考。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("data", "加载数据",
                    new[] { "添加数据", "加载", "导入", "加入图层", "add data", "load layer" },
                    new string[0],
                    new[] { "数据", "shp", "tif", "栅格", "图层", "raster" },
                    new string[0],
                    new string[0],
                    "加载前用 list_directory 核对路径确实存在；矢量用 add_feature_layer，栅格用 add_raster_layer；不移动、不修改源数据。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("analysis", "空间分析",
                    new[] { "缓冲", "裁剪", "空间连接", "buffer", "clip", "spatial join" },
                    new string[0],
                    new[] { "分析", "叠加", "邻近", "overlay" },
                    new string[0],
                    new string[0],
                    "分析工具输出必须是不存在同名 sidecar 的新 .shp；先确认输入图层、距离与单位，再执行。",
                    StrongWeight, StrongWeight),
                new IntentParadigm("inspection", "只读检查",
                    new[]
                    {
                        "检查", "诊断", "列出", "查看", "读取", "状态", "报错", "错误", "list", "inspect",
                        "check", "diagnose"
                    },
                    new string[0],
                    new[] { "图层", "字段", "坐标系", "范围" },
                    new string[0],
                    new string[0],
                    "只读请求只调用读取类工具（get_map_info / list_layers / get_layer_fields / get_layer_style / get_layout_style / inspect_* / compare_*），不要写入或修改当前文档。",
                    StrongWeight, StrongWeight)
            };
        }

        public static IntentDetection Detect(string text, bool hasReference)
        {
            List<IntentMatch> matches = new List<IntentMatch>();
            string value = (text ?? "").Trim();
            if (value.Length == 0)
                return new IntentDetection(matches);
            string lower = value.ToLowerInvariant();
            for (int index = 0; index < All.Length; index++)
            {
                IntentParadigm paradigm = All[index];
                List<string> hits = new List<string>();
                int score = Collect(lower, paradigm.Strong, StrongWeight, hits)
                    + Collect(lower, paradigm.Actions, ActionWeight, hits)
                    + Collect(lower, paradigm.Weak, WeakWeight, hits);
                if (score == 0)
                    continue;
                // 提问“怎么手动做”与“帮我照着做”是两回事：只有在没有明确执行指令时
                // 才按提问处理，避免把求教误判成复刻。
                if (Contains(lower, paradigm.Suppressors) && !Contains(lower, paradigm.Directives))
                    continue;
                int threshold = hasReference ? paradigm.ReferenceThreshold : paradigm.Threshold;
                if (score < threshold)
                    continue;
                matches.Add(new IntentMatch(paradigm, score, index, hits));
            }
            matches.Sort(delegate(IntentMatch left, IntentMatch right)
            {
                int byScore = right.Score.CompareTo(left.Score);
                return byScore != 0 ? byScore : left.Order.CompareTo(right.Order);
            });
            return new IntentDetection(matches);
        }

        public static bool IsReplicationIntent(string text, bool hasReference)
        {
            return Detect(text, hasReference).Replication;
        }

        // 复刻意图由完整协议接管时不再重复追加；其余意图只追加建议流程。
        public static string AppendGuidance(string prompt, string text, bool hasReference, bool replicationProtocolApplied)
        {
            IntentDetection detection = Detect(text, hasReference);
            List<string> lines = new List<string>();
            foreach (IntentMatch match in detection.Matches)
            {
                if (lines.Count >= MaximumGuidanceParadigms)
                    break;
                if (replicationProtocolApplied && match.Paradigm.Id == ReplicationId)
                    continue;
                lines.Add("- 意图「" + match.Paradigm.Title + "」：" + match.Paradigm.Guidance);
            }
            if (lines.Count == 0)
                return prompt ?? "";
            StringBuilder builder = new StringBuilder(prompt ?? "");
            builder.AppendLine();
            builder.AppendLine("【指令范式（软约束，可按需调整）】");
            foreach (string line in lines)
                builder.AppendLine(line);
            builder.AppendLine("以上只是建议流程：用户明确要求优先，不必机械执行，也不要因为范式拒绝或改写用户请求。");
            return builder.ToString();
        }

        public static string Describe(IntentDetection detection)
        {
            if (detection == null || detection.Matches.Count == 0)
                return "";
            List<string> titles = new List<string>();
            foreach (IntentMatch match in detection.Matches)
                titles.Add(match.Paradigm.Title);
            return String.Join("、", titles.ToArray());
        }

        private static int Collect(string lower, string[] phrases, int weight, List<string> hits)
        {
            int score = 0;
            foreach (string phrase in phrases)
            {
                if (lower.IndexOf(phrase, StringComparison.Ordinal) < 0)
                    continue;
                score += weight;
                hits.Add(phrase);
            }
            return score;
        }

        private static bool Contains(string lower, string[] phrases)
        {
            foreach (string phrase in phrases)
            {
                if (lower.IndexOf(phrase, StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }
    }
}
