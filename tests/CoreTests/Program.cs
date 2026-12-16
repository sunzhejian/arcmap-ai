using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ArcMapAI;

namespace CoreTests
{
    internal static partial class Program
    {
        private static int _passed;

        private sealed class CollectProgress<T> : IProgress<T>
        {
            internal readonly List<T> Values = new List<T>();

            public void Report(T value)
            {
                Values.Add(value);
            }
        }

        private sealed class OneByteStream : MemoryStream
        {
            internal OneByteStream(byte[] bytes) : base(bytes) { }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count,
                CancellationToken cancellationToken)
            {
                return base.ReadAsync(buffer, offset, Math.Min(1, count), cancellationToken);
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                TestQuickCommands();
                TestCommandSorting();
                TestReplicationWorkflow();
                TestIntentParadigms();
                TestReplicationManual();
                TestLlmContext();
                TestExportGeometry();
                TestToolCallGuard();
                TestReferenceStyleModel();
                TestReferenceStyleDiff();
                TestReferenceStyleChecklist();
                TestReferenceStyleApplyPlan();
                TestReferenceLayoutApplyPlan();
                TestReferenceRasterApplyPlan();
                TestReferenceClassifyRasterApplyPlan();
                TestZipToolSupport();
                TestRasterToolSupport();
                TestTerrainProfiles();
                TestLayoutOverlapResolver();
                TestReferenceSnapshotCache();
                TestToolPerformanceStats();
                TestToolExecutionTrace();
                TestToolTracePanel();
                TestLlmStreaming();
#if PORTABLE_TESTS
                Console.WriteLine("Portable suite excludes three DLL checks (file routing, HTTP timeout, batch scope).");
#else
                TestFileToolThreadRouting();
                TestLlmTimeoutClassification();
                TestBatchScope();
#endif
                TestToolExecutionMonitor();
                TestToolCatalogCache();
                TestAnalysisToolSupport();
                TestAnalysisOutputGuards();
                TestSpatialAnalysisSupport();
                TestRunStatus();
                TestChatMessageQueue();
                TestCommandSuggestionLayout();
                TestConversationMemory();
                TestConversationManagement();
                TestConversationTranscript();
                TestColorParsing();
                TestClassificationBreaks();
                TestThinkingRequest();
                TestModelProfileDefaults();
                TestGuidelines();
                TestJsonRoundTrip();
                TestMapImageAnalysis();
                TestImageAttachment();
                Console.WriteLine("CORE_TESTS_OK " + _passed);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("CORE_TESTS_FAILED " + ex);
                return 1;
            }
        }

        private static void TestQuickCommands()
        {
            Assert(QuickCommands.All.Length == 19, "快捷指令数量应为 19");
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (QuickCommand command in QuickCommands.All)
            {
                Assert(!String.IsNullOrWhiteSpace(command.Id), "指令 ID 不能为空");
                Assert(ids.Add(command.Id), "指令 ID 必须唯一: " + command.Id);
                Assert(!String.IsNullOrWhiteSpace(command.SortInitial), "缺少首字母: " + command.Id);
                Assert(!String.IsNullOrWhiteSpace(command.Title), "缺少标题: " + command.Id);
                Assert(!String.IsNullOrWhiteSpace(command.Prompt), "缺少提示词: " + command.Id);
            }
            QuickCommand raster = Array.Find(QuickCommands.All, delegate(QuickCommand c) { return c.Id == "raster-symbology"; });
            Assert(raster != null, "缺少栅格配色指令");
            Assert(raster.Matches("黑白"), "栅格配色应能匹配中文关键词");
            Assert(raster.Matches("色带"), "栅格配色应能匹配色带关键词");
            Assert(raster.Matches("RASTER"), "指令匹配应忽略大小写");
            Pass();
        }

        private static void TestCommandSorting()
        {
            Dictionary<string, int> counts = new Dictionary<string, int>
            {
                { "layer-list", 5 },
                { "full-extent", 2 }
            };
            List<QuickCommand> byFrequency = QuickCommandSorter.Sort(QuickCommands.All, false,
                delegate(string id) { int value; return counts.TryGetValue(id, out value) ? value : 0; },
                delegate(string id) { return id == "layer-list" ? 100L : 0L; });
            Assert(byFrequency[0].Id == "layer-list", "高频指令应排在第一");
            Assert(byFrequency[1].Id == "full-extent", "第二高频指令应排在第二");

            List<QuickCommand> byInitial = QuickCommandSorter.Sort(QuickCommands.All, true,
                delegate(string id) { return 0; }, delegate(string id) { return 0L; });
            string previous = "";
            foreach (QuickCommand command in byInitial)
            {
                int comparison = String.Compare(previous, command.SortInitial, StringComparison.OrdinalIgnoreCase);
                Assert(previous == "" || comparison <= 0, "首字母排序不单调");
                previous = command.SortInitial;
            }
            Pass();
        }

        private static void TestReplicationWorkflow()
        {
            Assert(!ReplicationWorkflow.HasReference(null, null), "没有附件时不应启动复刻");
            Assert(ReplicationWorkflow.ReferenceKind(@"C:\ref\map.mxd") == "mxd", "MXD 类型判断错误");
            Assert(ReplicationWorkflow.ReferenceKind(@"C:\ref\roads.shp") == "spatial", "Shapefile 类型判断错误");
            Assert(ReplicationWorkflow.ReferenceKind(@"C:\ref\dem.tif") == "spatial", "GeoTIFF 应作为空间数据而不是视觉截图");
            Assert(ReplicationWorkflow.ReferenceKind(@"C:\ref\notes.csv") == "text", "CSV 类型判断错误");
            Assert(ReplicationWorkflow.IsVisualReference(@"C:\ref\map.png"), "PNG 应作为视觉参考");
            Assert(!ReplicationWorkflow.IsVisualReference(@"C:\ref\dem.tif"), "TIF 不应误当视觉参考");

            List<ChatFileAttachment> files = new List<ChatFileAttachment>
            {
                new ChatFileAttachment { FilePath = @"C:\ref\map.mxd", Name = "map.mxd", SizeBytes = 1024 },
                new ChatFileAttachment { FilePath = @"C:\ref\spec.csv", Name = "spec.csv", SizeBytes = 200 },
                new ChatFileAttachment { FilePath = @"C:\ref\roads.shp", Name = "roads.shp", SizeBytes = 4096 }
            };
            Assert(ReplicationWorkflow.HasReference(null, files), "有参考文件时可启动复刻");
            using (Bitmap bitmap = new Bitmap(2, 2))
            {
                ChatImageAttachment image = ChatImageAttachment.FromImage(bitmap);
                string prompt = ReplicationWorkflow.BuildPrompt("照这张图复刻", image, files);
                Assert(prompt.Contains("【全方位复刻任务"), "复刻任务标题缺失");
                Assert(prompt.Contains("inspect_mxd_style"), "复刻协议必须优先高保真样式提取");
                Assert(prompt.Contains("apply_reference_layer_style"),
                    "复刻协议必须包含参考样式应用工具");
                Assert(prompt.Contains("compare_mxd_style") && prompt.Contains("difference_count=0"),
                    "复刻协议必须包含结构化值差异对比与销号标准");
                Assert(prompt.Contains("inspect_map_image") && prompt.Contains("compare_map_images"),
                    "复刻协议必须包含照片结构化分析和导出图区域差异核验");
                Assert(prompt.Contains("apply_reference_layout") &&
                    prompt.Contains("get_layout_style"),
                    "复刻协议必须包含参考布局应用与布局回读工具");
                Assert(prompt.Contains("refresh=false"),
                    "复刻协议应允许连续图层写入延迟刷新");
                Assert(prompt.Contains("inspect_mxd") && prompt.Contains("read_text_file") &&
                    prompt.Contains("add_feature_layer"), "复刻协议缺少参考读取工具");
                Assert(prompt.Contains("done / failed / unsupported"),
                    "复刻协议必须强制逐项状态汇报");
                Assert(prompt.Contains("get_map_info") && prompt.Contains("get_layer_fields") &&
                    prompt.Contains("compose_map_layout") && prompt.Contains("export_map"),
                    "复刻协议缺少执行/核验步骤");
                Assert(prompt.Contains("不得自动调用 open_mxd"), "复刻协议缺少安全边界");
                Assert(prompt.Contains("2×2"), "复刻协议应报告截图尺寸");
            }
            string noReference = ReplicationWorkflow.BuildPrompt("复刻", null, null);
            Assert(noReference.Contains("没有可用参考材料"), "无参考材料时应提示用户补充");
            Assert(ReplicationWorkflow.ShouldRequestExecution("复刻计划如下…", 0, 0),
                "首轮只给计划时应要求立即执行工具");
            Assert(!ReplicationWorkflow.ShouldRequestExecution("请上传清晰的参考图", 0, 0),
                "要求补充材料时不应强制继续执行");
            Assert(!ReplicationWorkflow.ShouldRequestExecution("计划如下…", 1, 0),
                "已有工具执行结果后不应重复催促");
            Assert(!ReplicationWorkflow.ShouldRequestExecution("计划如下…", 0, 1),
                "只允许一次执行催促");
            Pass();
        }

        private static Dictionary<string, object> OkPayload()
        {
            return new Dictionary<string, object> { { "ok", true } };
        }

        private static Dictionary<string, object> FailedPayload()
        {
            return new Dictionary<string, object> { { "ok", false } };
        }

        private static void TestIntentParadigms()
        {
            Assert(IntentParadigms.IsReplicationIntent("帮我复刻这张图", true), "明确复刻应识别");
            Assert(IntentParadigms.IsReplicationIntent("照着这个截图做一份", true), "照着截图应识别为复刻");
            Assert(IntentParadigms.IsReplicationIntent("把地图做成和参考图一样", false),
                "强复刻信号不应依赖附件");
            Assert(IntentParadigms.IsReplicationIntent("please replicate this map", false),
                "英文复刻应识别");
            Assert(IntentParadigms.IsReplicationIntent("按这张图做", true),
                "弱信号加参考材料应识别为复刻");
            Assert(!IntentParadigms.IsReplicationIntent("按这张图做", false),
                "没有参考材料时弱信号不应触发复刻");
            Assert(!IntentParadigms.IsReplicationIntent("怎么手动复刻这个图", true),
                "求教不应误判为复刻");
            Assert(!IntentParadigms.IsReplicationIntent("请问怎么复刻", false),
                "提问式复刻不应误判");
            Assert(IntentParadigms.IsReplicationIntent("帮我复刻这个图，并告诉我操作步骤", true),
                "带明确执行指令时不应被提问词压制");
            Assert(!IntentParadigms.IsReplicationIntent("列出当前图层", false),
                "普通请求不应误判为复刻");
            Assert(!IntentParadigms.IsReplicationIntent("", false), "空文本不应识别任何意图");
            Assert(!IntentParadigms.IsReplicationIntent(null, true), "空文本不应识别任何意图");

            IntentDetection manual = IntentParadigms.Detect("怎么手动复刻这个图", true);
            Assert(!manual.Replication && manual.Has("manual"), "求教应识别为操作说明意图");
            IntentDetection export = IntentParadigms.Detect("导出 300 DPI 的 PNG", false);
            Assert(export.Has("export") && !export.Replication, "导出意图识别错误");
            Assert(IntentParadigms.Describe(export) == "导出", "意图摘要应给出标题");
            IntentDetection inspection = IntentParadigms.Detect("检查当前地图的坐标系", false);
            Assert(inspection.Has("inspection"), "只读检查意图识别错误");
            Assert(IntentParadigms.Describe(IntentParadigms.Detect("你好", false)) == "",
                "无意图时摘要应为空");

            string guided = IntentParadigms.AppendGuidance("原始提示", "导出 PNG", false, false);
            Assert(guided.Contains("【指令范式") && guided.Contains("export_map"), "应追加软约束范式");
            Assert(guided.Contains("用户明确要求优先"), "范式必须声明为软约束");
            Assert(IntentParadigms.AppendGuidance("原始提示", "你好", false, false) == "原始提示",
                "无意图时不应改写提示");
            Assert(!IntentParadigms.AppendGuidance("原始提示", "帮我复刻这张图", true, true).Contains("【指令范式"),
                "复刻协议已接管时不再重复追加");
            Pass();
        }

        private static void TestReplicationManual()
        {
            Assert(!ReplicationManual.IsActionable("list_layers"), "只读工具不应生成手动步骤");
            Assert(ReplicationManual.IsActionable("export_map"), "写操作应生成手动步骤");

            List<ManualOperation> operations = new List<ManualOperation>
            {
                ManualOperation.Create("list_layers", "{}", OkPayload()),
                ManualOperation.Create("create_contours",
                    "{\"layer\":\"dem\",\"contour_interval\":60,\"output_path\":\"E:\\\\out\\\\Contour_dem3.shp\"}",
                    OkPayload()),
                ManualOperation.Create("set_raster_classified_colors",
                    "{\"layer\":\"dem\",\"breaks\":[946.3716430664062,956.9460077],\"colors\":[\"#9F1C6A\",\"#AF3A71\"]}",
                    OkPayload()),
                ManualOperation.Create("export_map",
                    "{\"output_path\":\"E:\\\\out\\\\map.png\",\"format\":\"png\",\"dpi\":240}", OkPayload()),
                ManualOperation.Create("create_hillshade",
                    "{\"layer\":\"dem\",\"output_path\":\"E:\\\\out\\\\hs.tif\"}", FailedPayload())
            };
            string manual = ReplicationManual.Build(operations);
            Assert(manual.Contains("【复刻操作说明"), "说明标题缺失");
            Assert(manual.Contains("Contour") && manual.Contains("等高线"), "等高线步骤缺失");
            Assert(manual.Contains("Contour interval（等高距）: 60"), "等高距参数缺失");
            Assert(manual.Contains("Symbology → Classified"), "分级符号路径缺失");
            Assert(manual.Contains("946.3716431"), "断点值应保留 7 位小数");
            Assert(manual.Contains("#9F1C6A"), "颜色缺失");
            Assert(manual.Contains("Export Map") && manual.Contains("240 DPI"), "导出步骤缺失");
            Assert(manual.Contains("只读读取与核验调用 1 次"), "只读调用必须如实计数");
            Assert(manual.Contains("未成功的调用 1 次"), "失败调用必须如实计数");
            Assert(!manual.Contains("Hillshade"), "失败步骤不应列入");
            Assert(ReplicationManual.Build(null) == "", "没有操作时不应生成说明");
            Assert(ReplicationManual.Build(new List<ManualOperation>()) == "", "空操作列表不应生成说明");

            string fallback = ReplicationManual.Build(new List<ManualOperation>
            {
                ManualOperation.Create("mystery_tool", "{\"a\":1}", OkPayload())
            });
            Assert(fallback.Contains("mystery_tool") && fallback.Contains("a: 1"),
                "未知工具应回退为参数说明");
            Assert(ReplicationManual.Build(new List<ManualOperation>
            {
                ManualOperation.Create("list_layers", "{}", OkPayload())
            }) == "", "只有只读调用时不应生成说明");
            Pass();
        }

        private static void TestLlmContext()
        {
            List<Dictionary<string, object>> messages = new List<Dictionary<string, object>>();
            Dictionary<string, object> system = new Dictionary<string, object>
            {
                { "role", "system" }, { "content", "system" }
            };
            messages.Add(system);
            messages.Add(new Dictionary<string, object> { { "role", "user" }, { "content", "问题1" } });
            messages.Add(new Dictionary<string, object>
            {
                { "role", "assistant" }, { "content", null }, { "tool_calls", new List<object>() }
            });
            messages.Add(new Dictionary<string, object>
            {
                { "role", "tool" }, { "tool_call_id", "c1" }, { "content", "结果" }
            });
            messages.Add(new Dictionary<string, object> { { "role", "assistant" }, { "content", "回答1" } });
            messages.Add(new Dictionary<string, object> { { "role", "user" }, { "content", "问题2" } });
            messages.Add(new Dictionary<string, object> { { "role", "assistant" }, { "content", "回答2" } });
            int removed = LlmContext.Compact(messages);
            Assert(removed == 2, "应移除 assistant tool_calls 与 tool 两条已完成工具消息");
            Assert(messages.Count == 5 && Object.ReferenceEquals(messages[0], system),
                "压缩后必须保留 system 与全部可见问答");
            foreach (Dictionary<string, object> message in messages)
            {
                Assert(!message.ContainsKey("tool_calls"), "压缩后不应残留 tool_calls");
                Assert(Convert.ToString(message["role"]) != "tool", "压缩后不应残留 tool 消息");
            }
            Assert(Convert.ToString(messages[messages.Count - 1]["content"]) == "回答2",
                "压缩后必须保留最近回答");

            List<Dictionary<string, object>> longHistory = new List<Dictionary<string, object>>();
            longHistory.Add(new Dictionary<string, object> { { "role", "system" }, { "content", "s" } });
            for (int index = 0; index < 50; index++)
                longHistory.Add(new Dictionary<string, object>
                {
                    { "role", index % 2 == 0 ? "user" : "assistant" },
                    { "content", new string('x', 1000) + index }
                });
            LlmContext.Compact(longHistory);
            Assert(longHistory.Count <= LlmContext.MaximumVisibleMessages + 1,
                "模型上下文消息数应受限");
            Assert(Convert.ToString(longHistory[longHistory.Count - 1]["content"]).Contains("49"),
                "裁剪必须保留最新消息");

            string shortResult = "short";
            Assert(LlmContext.LimitToolResult(shortResult) == shortResult, "短工具结果不应改写");
            string longResult = LlmContext.LimitToolResult(new string('y', 13000));
            Assert(longResult.Length < 13000 && longResult.Contains("已截断"),
                "超长工具结果必须截断并标记");
            Pass();
        }

        private static void TestExportGeometry()
        {
            ExportDimensions normal = ExportGeometry.Calculate(1056, 816, 300);
            Assert(normal.Width == 3300 && normal.Height == 2550,
                "300 DPI 应按 96 DPI 屏幕矩形等比缩放");
            Assert(normal.ScreenDpi == 96 && normal.OutputDpi == 300,
                "导出几何应记录屏幕和目标 DPI");
            ExportDimensions low = ExportGeometry.Calculate(1056, 816, 72);
            Assert(low.Width == 792 && low.Height == 612, "72 DPI 导出尺寸计算错误");
            Assert(ExportGeometry.Calculate(1056, 816, 96).Width == 1056,
                "96 DPI 应保持原始像素宽度");
            Assert(ExportGeometry.Calculate(1056, 816, 150).Width == 1650,
                "非整数 DPI 比例应四舍五入到最近像素");
            ExpectFailure(delegate { ExportGeometry.Calculate(0, 816, 300); },
                "空导出区域必须拒绝");
            ExpectFailure(delegate { ExportGeometry.Calculate(1056, 816, 71); },
                "低于下限的 DPI 必须拒绝");
            ExpectFailure(delegate { ExportGeometry.Calculate(1056, 816, 601); },
                "超过上限的 DPI 必须拒绝");
            ExpectFailure(delegate { ExportGeometry.Calculate(1056, 816, 300, 0); },
                "屏幕 DPI 必须有效");
            Pass();
        }

        private static void TestToolCallGuard()
        {
            ToolCallGuard guard = new ToolCallGuard();
            Assert(guard.Check("get_map_info", "{}").Count == 1,
                "首次工具调用应允许");
            Assert(guard.Check("get_map_info", "{}").Count == 2,
                "第二次相同调用仍应允许以便核验");
            ToolCallRepetition blocked = guard.Check("get_map_info", "{}");
            Assert(blocked.LimitReached && blocked.Count == 3,
                "连续第三次相同调用应被拦截");
            ToolCallRepetition changed = guard.Check("get_map_info", "{\"detail\":true}");
            Assert(!changed.LimitReached && changed.Count == 1,
                "参数变化后必须重置重复计数");
            Assert(guard.Check("get_map_info", "{}").Count == 1,
                "交替工具调用不应累计为连续重复");

            ToolCallGuard semanticGuard = new ToolCallGuard();
            Dictionary<string, object> first = JsonUtil.Object("{\"layer\":\"道路\"}");
            Dictionary<string, object> sameWithWhitespace = JsonUtil.Object("{ \"layer\" : \"道路\" }");
            semanticGuard.Check("get_layer_fields", first);
            Assert(semanticGuard.Check("get_layer_fields", sameWithWhitespace).Count == 2,
                "仅空格不同的参数应按相同调用计数");
            Dictionary<string, object> different = JsonUtil.Object("{\"layer\":\"地铁线\"}");
            Assert(semanticGuard.Check("get_layer_fields", different).Count == 1,
                "语义参数变化应重置重复计数");
            Pass();
        }

        private static void TestReferenceStyleModel()
        {
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot
            {
                Path = @"C:\ref\map.mxd",
                SizeBytes = 2048,
                PageWidth = 210,
                PageHeight = 297,
                PageUnits = "esriCentimeters",
                UnsupportedRendererCount = 1
            };
            ReferenceDataFrameStyle frame = new ReferenceDataFrameStyle
            {
                Index = 0,
                Name = "图层",
                SpatialReference = "GCS_WGS_1984"
            };
            ReferenceLayerStyle layer = new ReferenceLayerStyle
            {
                Name = "道路",
                Path = "0",
                Type = "feature",
                Visible = true,
                GeometryType = "esriGeometryPolyline"
            };
            ReferenceRendererStyle renderer = new ReferenceRendererStyle
            {
                RendererType = "unique-values",
                Field = "CLASS",
                ClassCount = 2
            };
            ReferenceSymbolStyle symbol = new ReferenceSymbolStyle
            {
                SymbolType = "line",
                Color = "#333333",
                HasSize = true,
                Size = 1.25,
                Value = "主干路",
                Label = "主干路"
            };
            renderer.Symbols.Add(symbol);
            layer.Renderer = renderer;
            ReferenceLabelStyle label = new ReferenceLabelStyle
            {
                Enabled = true,
                ClassName = "默认",
                Expression = "[NAME]",
                Field = "NAME",
                FontSize = 8,
                Color = "#333333"
            };
            layer.Labels.Add(label);
            frame.Layers.Add(layer);
            frame.LayerCount = 1;
            snapshot.DataFrames.Add(frame);
            ReferenceLayoutElementStyle element = new ReferenceLayoutElementStyle
            {
                Name = "ArcMapAI 标题",
                ElementType = "TextElement",
                Text = "研究区地图",
                FontSize = 20,
                Color = "#000000",
                HasMapScale = true,
                MapScale = 250000
            };
            snapshot.LayoutElements.Add(element);
            snapshot.ExtractedSymbolCount = 1;

            Dictionary<string, object> result = snapshot.ToDictionary();
            Assert(Convert.ToBoolean(result["read_only"]), "快照必须标记只读");
            Assert(Convert.ToString(result["note"]).Contains("不得声称完整高保真复刻"),
                "快照必须包含高保真免责说明");
            Assert(Convert.ToInt32(result["unsupported_renderer_count"]) == 1, "未支持 renderer 数错误");
            Assert(Convert.ToInt32(result["data_frame_count"]) == 1, "数据框数量错误");
            Assert(Convert.ToInt32(result["layout_element_count"]) == 1, "布局元素数量错误");
            string json = JsonUtil.Serialize(result);
            Assert(json.Contains("#333333") && json.Contains("主干路"), "符号颜色与值未序列化");
            Assert(json.Contains("[NAME]") && json.Contains("250000"), "标注表达式与比例未序列化");

            List<object> frames = (List<object>)result["data_frames"];
            Dictionary<string, object> frameRow = (Dictionary<string, object>)frames[0];
            Assert(Convert.ToString(frameRow["spatial_reference"]) == "GCS_WGS_1984", "数据框坐标系错误");
            List<object> layers = (List<object>)frameRow["layers"];
            Dictionary<string, object> layerRow = (Dictionary<string, object>)layers[0];
            Assert(Convert.ToBoolean(layerRow["visible"]), "图层可见性丢失");
            Dictionary<string, object> rendererRow = (Dictionary<string, object>)layerRow["renderer"];
            Assert(Convert.ToString(rendererRow["renderer_type"]) == "unique-values", "renderer 类型丢失");
            List<object> symbols = (List<object>)rendererRow["symbols"];
            Dictionary<string, object> symbolRow = (Dictionary<string, object>)symbols[0];
            Assert(Convert.ToDouble(symbolRow["size"]) == 1.25, "符号尺寸丢失");
            Assert(!symbolRow.ContainsKey("outline_width"), "未设置描边时不应输出 outline_width");
            Assert(!symbolRow.ContainsKey("break_value"), "未设置断点时不应输出 break_value");
            Pass();
        }

        private static ReferenceStyleSnapshot BuildDiffSnapshot()
        {
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot
            {
                PageWidth = 210,
                PageHeight = 297,
                PageUnits = "esriCentimeters"
            };
            ReferenceDataFrameStyle frame = new ReferenceDataFrameStyle
            {
                Index = 0,
                Name = "图层",
                SpatialReference = "GCS_WGS_1984"
            };
            ReferenceLayerStyle layer = new ReferenceLayerStyle
            {
                Name = "道路",
                Path = "0",
                Type = "feature",
                Visible = true,
                Transparency = 10,
                GeometryType = "esriGeometryPolyline",
                DataSource = @"C:\data\roads.shp"
            };
            ReferenceRendererStyle renderer = new ReferenceRendererStyle
            {
                RendererType = "unique-values",
                Field = "CLASS",
                ClassCount = 1,
                HasMinimumBreak = true,
                MinimumBreak = 0
            };
            renderer.Symbols.Add(new ReferenceSymbolStyle
            {
                SymbolType = "line",
                GeometryType = "esriGeometryPolyline",
                Color = "#336699",
                OutlineColor = "#111111",
                HasOutlineWidth = true,
                OutlineWidth = 0.5,
                HasSize = true,
                Size = 1.25,
                HasBreakValue = true,
                BreakValue = 0,
                Value = "主干路",
                Label = "主干路"
            });
            layer.Renderer = renderer;
            layer.Labels.Add(new ReferenceLabelStyle
            {
                Enabled = true,
                ClassName = "默认",
                Expression = "[NAME]",
                Field = "NAME",
                FontSize = 8,
                Color = "#222222"
            });
            frame.Layers.Add(layer);
            frame.LayerCount = 1;
            snapshot.DataFrames.Add(frame);
            snapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "标题",
                ElementType = "TextElement",
                GeometryKind = "envelope",
                HasBounds = true,
                XMin = 1,
                YMin = 2,
                XMax = 10,
                YMax = 8,
                Text = "研究区",
                FontSize = 20,
                Color = "#000000",
                NativePayload = "native"
            });
            return snapshot;
        }

        private static ReferenceLayoutElementStyle BuildDiffLegend()
        {
            return new ReferenceLayoutElementStyle
            {
                Name = "Legend",
                ElementType = "MapSurroundFrame",
                GeometryKind = "envelope",
                HasBounds = true,
                XMin = 1,
                YMin = 2,
                XMax = 5,
                YMax = 8,
                MapSurroundKind = "Legend",
                IsLegend = true,
                NativeSurroundPayload = "native"
            };
        }

        private static void TestReferenceStyleDiff()
        {
            ReferenceStyleSnapshot reference = BuildDiffSnapshot();
            ReferenceStyleSnapshot candidate = BuildDiffSnapshot();
            candidate.LayoutElements[0].XMin += 0.00005;
            ReferenceStyleDiffReport identical = ReferenceStyleDiff.Compare(reference, candidate);
            Assert(identical.Differences.Count == 0 && identical.MatchedValueCount > 20,
                "相同样式和容差内数值不应产生差异");
            Dictionary<string, object> identicalJson = identical.ToDictionary();
            Assert(Convert.ToBoolean(identicalJson["identical"]) &&
                Convert.ToBoolean(identicalJson["style_values_match"]),
                "一致报告必须同时通过 identical 和 style_values_match");

            ReferenceLayerStyle changedLayer = candidate.DataFrames[0].Layers[0];
            changedLayer.Transparency = 20;
            changedLayer.Renderer.Symbols[0].Color = "#AA0000";
            changedLayer.Renderer.Symbols[0].Size = 2;
            changedLayer.Renderer.Symbols[0].BreakValue = 5;
            changedLayer.Labels[0].Expression = "[CITY]";
            candidate.LayoutElements[0].Text = "错误标题";
            candidate.LayoutElements[0].FontSize = 22;
            candidate.LayoutElements[0].XMin = 2;
            ReferenceStyleDiffReport changed = ReferenceStyleDiff.Compare(reference, candidate);
            Assert(changed.Differences.Count == 8, "修改的 8 个值必须全部逐项报告");
            ReferenceStyleDifference color = changed.Differences.Find(
                delegate(ReferenceStyleDifference item) { return item.Category == "symbol" && item.Field == "color"; });
            Assert(color != null && Convert.ToString(color.ReferenceValue) == "#336699" &&
                Convert.ToString(color.CandidateValue) == "#AA0000",
                "符号颜色差异必须包含准确的参考值和候选值");
            ReferenceStyleDifference expression = changed.Differences.Find(
                delegate(ReferenceStyleDifference item) { return item.Category == "label" && item.Field == "expression"; });
            Assert(expression != null && Convert.ToString(expression.ReferenceValue) == "[NAME]" &&
                Convert.ToString(expression.CandidateValue) == "[CITY]", "标注表达式差异值不准确");
            ReferenceStyleDifference bounds = changed.Differences.Find(
                delegate(ReferenceStyleDifference item) { return item.Field == "bounds.xmin"; });
            Assert(bounds != null && bounds.Status == "different", "普通布局边界偏差必须标记 different");
            Assert(Convert.ToInt32(changed.ToDictionary()["mismatch_count"]) == 8,
                "差异汇总数量必须与明细一致");

            ReferenceStyleSnapshot missingCandidate = BuildDiffSnapshot();
            missingCandidate.DataFrames[0].Layers.Clear();
            Dictionary<string, object> missing = ReferenceStyleDiff.Compare(
                BuildDiffSnapshot(), missingCandidate).ToDictionary();
            Assert(Convert.ToInt32(missing["missing_count"]) == 1,
                "候选缺少图层必须报告一个 missing 项");
            ReferenceStyleSnapshot extraCandidate = BuildDiffSnapshot();
            extraCandidate.DataFrames[0].Layers[0].Renderer.Symbols.Add(new ReferenceSymbolStyle
            {
                Value = "额外类",
                Color = "#000000"
            });
            Dictionary<string, object> extra = ReferenceStyleDiff.Compare(
                BuildDiffSnapshot(), extraCandidate).ToDictionary();
            Assert(Convert.ToInt32(extra["extra_count"]) == 1,
                "候选多余符号必须报告一个 extra 项");

            ReferenceStyleSnapshot legendReference = BuildDiffSnapshot();
            ReferenceStyleSnapshot legendCandidate = BuildDiffSnapshot();
            legendReference.LayoutElements.Clear();
            legendCandidate.LayoutElements.Clear();
            legendReference.LayoutElements.Add(BuildDiffLegend());
            ReferenceLayoutElementStyle movedLegend = BuildDiffLegend();
            movedLegend.XMin = 3;
            legendCandidate.LayoutElements.Add(movedLegend);
            Dictionary<string, object> legend = ReferenceStyleDiff.Compare(
                legendReference, legendCandidate).ToDictionary();
            Assert(Convert.ToInt32(legend["warning_count"]) == 1 &&
                Convert.ToInt32(legend["mismatch_count"]) == 0,
                "原生图例边界自适应应单列为 warning 而非普通 mismatch");
            Assert(!Convert.ToBoolean(legend["identical"]) &&
                Convert.ToBoolean(legend["style_values_match"]),
                "图例 warning 不得伪装成完全一致，也不得误判其他样式值失败");

            ReferenceStyleSnapshot dedupReference = BuildDiffSnapshot();
            ReferenceStyleSnapshot dedupCandidate = BuildDiffSnapshot();
            dedupReference.LayoutElements.Clear();
            dedupCandidate.LayoutElements.Clear();
            dedupReference.LayoutElements.Add(BuildDiffLegend());
            dedupReference.LayoutElements.Add(BuildDiffLegend());
            dedupCandidate.LayoutElements.Add(BuildDiffLegend());
            ReferenceStyleDiffReport deduplicated = ReferenceStyleDiff.Compare(
                dedupReference, dedupCandidate, true);
            Assert(deduplicated.Differences.Count == 0 && deduplicated.DeduplicatedReferenceCount == 1,
                "按复刻规则去重后应忽略冗余参考元素并使用过滤后的相对顺序");

            ReferenceStyleSnapshot associatedCandidate = BuildDiffSnapshot();
            associatedCandidate.LayoutElements[0].MapName = "当前地图";
            associatedCandidate.LayoutElements[0].MapFrameAssociated = true;
            Dictionary<string, object> association = ReferenceStyleDiff.Compare(
                BuildDiffSnapshot(), associatedCandidate).ToDictionary();
            Assert(Convert.ToInt32(association["warning_count"]) == 2 &&
                Convert.ToInt32(association["mismatch_count"]) == 0,
                "只读参考未解析而当前已补全的地图关联应列为 warning");
            Assert(Convert.ToBoolean(association["style_values_match"]),
                "关联信息补全不得被误判为样式回退");

            ReferenceStyleSnapshot dataCandidate = BuildDiffSnapshot();
            dataCandidate.DataFrames[0].Layers[0].DataSource = @"D:\other\roads.shp";
            Assert(ReferenceStyleDiff.Compare(BuildDiffSnapshot(), dataCandidate).Differences.Count == 0,
                "默认不应把数据源路径差异混入显示样式差异");
            ReferenceStyleDiffReport dataDiff = ReferenceStyleDiff.Compare(
                BuildDiffSnapshot(), dataCandidate, false, true);
            Assert(dataDiff.Differences.Count == 1 && dataDiff.Differences[0].Status == "warning" &&
                dataDiff.Differences[0].Field == "data_source",
                "显式开启数据源比较时应返回 data_source warning");
            Pass();
        }

        private static void TestReferenceStyleChecklist()
        {
            List<ReplicationChecklistItem> failed = ReferenceStyleChecklist.Build(null);
            Assert(failed.Count == 1 && failed[0].Status == "failed",
                "空快照必须生成 failed 项而不是空清单");

            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot
            {
                PageWidth = 210,
                PageHeight = 297,
                PageUnits = "esriCentimeters",
                UnsupportedRendererCount = 1
            };
            ReferenceDataFrameStyle frame = new ReferenceDataFrameStyle { Name = "图层" };
            ReferenceLayerStyle layer = new ReferenceLayerStyle { Name = "道路", Type = "feature" };
            layer.Renderer = new ReferenceRendererStyle
            {
                RendererType = "class-breaks",
                Field = "WIDTH",
                ClassCount = 5
            };
            layer.Renderer.Symbols.Add(new ReferenceSymbolStyle
            {
                SymbolType = "fill",
                Color = "#2166AC",
                Value = "0",
                HasSize = false
            });
            layer.Labels.Add(new ReferenceLabelStyle
            {
                Enabled = true,
                ClassName = "road3",
                Expression = "[NAME]",
                FontSize = 8,
                Color = "#333333"
            });
            frame.Layers.Add(layer);
            frame.LayerCount = 1;
            snapshot.DataFrames.Add(frame);
            ReferenceLayoutElementStyle element = new ReferenceLayoutElementStyle
            {
                Name = "主图框",
                ElementType = "MapFrame",
                HasMapScale = true,
                MapScale = 100000
            };
            snapshot.LayoutElements.Add(element);

            List<ReplicationChecklistItem> items = ReferenceStyleChecklist.Build(snapshot);
            Assert(items.Count > 0, "快照应生成复刻清单");
            HashSet<string> categories = new HashSet<string>(StringComparer.Ordinal);
            foreach (ReplicationChecklistItem item in items)
            {
                Assert(!String.IsNullOrEmpty(item.Category), "清单类别不能为空");
                Assert(!String.IsNullOrEmpty(item.Status), "清单状态不能为空");
                Assert(!String.IsNullOrEmpty(item.Target), "清单目标不能为空");
                categories.Add(item.Category);
                Dictionary<string, object> row = item.ToDictionary();
                Assert(row.ContainsKey("status") && row.ContainsKey("reference_value"),
                    "清单行必须序列化状态与参考值");
            }
            foreach (string required in new[] { "layout", "data-frame", "layer", "renderer", "symbol",
                "label", "layout-element", "map-scale", "verification", "limitation" })
            {
                Assert(categories.Contains(required), "缺少清单类别: " + required);
            }

            ReplicationChecklistItem limitation = Array.Find(items.ToArray(),
                delegate(ReplicationChecklistItem i) { return i.Category == "limitation"; });
            Assert(limitation != null && limitation.Status == "unsupported",
                "存在未支持 renderer 时必须输出 unsupported 局限项");
            ReplicationChecklistItem mapScale = Array.Find(items.ToArray(),
                delegate(ReplicationChecklistItem i) { return i.Category == "map-scale"; });
            Assert(mapScale != null && mapScale.ReferenceValue.Contains("100000"),
                "地图比例必须进入清单参考值");

            ReferenceLayerStyle unsupportedLayer = new ReferenceLayerStyle { Name = "影像", Type = "raster" };
            unsupportedLayer.Renderer = new ReferenceRendererStyle
            {
                RendererType = "raster",
                UnsupportedReason = "栅格 renderer 的色带/拉伸参数暂未纳入本版高保真读取。"
            };
            List<ReplicationChecklistItem> unsupportedItems = ReferenceStyleChecklist.Build(
                new ReferenceStyleSnapshot());
            foreach (ReplicationChecklistItem item in unsupportedItems)
                Assert(item.Category != "layer", "空快照不应伪造图层项");
            Pass();
        }

        private static Dictionary<string, object> StyleLayer(string rendererType, string field,
            List<object> symbols, List<object> labels)
        {
            Dictionary<string, object> renderer = new Dictionary<string, object>
            {
                { "renderer_type", rendererType },
                { "field", field },
                { "symbols", symbols }
            };
            return new Dictionary<string, object>
            {
                { "name", "道路" },
                { "type", "feature" },
                { "visible", true },
                { "transparency", 35 },
                { "renderer", renderer },
                { "labels", labels }
            };
        }

        private static void TestReferenceStyleApplyPlan()
        {
            ExpectFailure(delegate
            {
                ReferenceStyleApplyPlan.Parse(new Dictionary<string, object>());
            }, "缺少 layer_style 必须拒绝");

            Dictionary<string, object> label = new Dictionary<string, object>
            {
                { "enabled", true },
                { "class_name", "Default" },
                { "expression", "[NAME]" },
                { "field", "NAME" },
                { "font_size", 8 },
                { "color", "#333333" }
            };
            List<object> symbols = new List<object>
            {
                new Dictionary<string, object>
                {
                    { "symbol_type", "fill" },
                    { "color", "#ebf7d0" },
                    { "outline_color", "#6E6E6E" },
                    { "outline_width", 0.4 },
                    { "value", "" },
                    { "label", "" }
                }
            };
            Dictionary<string, object> style = StyleLayer("simple", "", symbols,
                new List<object> { label });
            Dictionary<string, object> args = new Dictionary<string, object>
            {
                { "layer_style", style }
            };
            ReferenceStyleApplyPlan plan = ReferenceStyleApplyPlan.Parse(args);
            Assert(plan.TargetLayer == "道路" && plan.ReferenceLayerName == "道路",
                "目标图层应回退到参考图层名");
            Assert(plan.HasVisibility && plan.Visible, "可见性计划解析错误");
            Assert(plan.HasTransparency && plan.Transparency == 35, "透明度计划解析错误");
            Assert(plan.RendererType == "simple" && plan.Symbols.Count == 1,
                "简单 renderer 计划解析错误");
            Assert(plan.Symbols[0].Color == "#EBF7D0", "颜色必须规范化为 #RRGGBB");
            Assert(plan.Symbols[0].HasOutlineWidth && plan.Symbols[0].OutlineWidth == 0.4,
                "描边宽度解析错误");
            Assert(plan.Labels.Count == 1 && plan.Labels[0].Field == "NAME",
                "标注字段解析错误");
            HashSet<string> categories = new HashSet<string>(StringComparer.Ordinal);
            foreach (ReferenceStyleApplyStep step in plan.Steps)
            {
                categories.Add(step.Category);
                Assert(step.Status == "pending" || step.Status == "unsupported",
                    "计划初始状态只能为 pending/unsupported");
                Dictionary<string, object> row = step.ToDictionary();
                Assert(row.ContainsKey("actual_value") && row.ContainsKey("reason"),
                    "步骤行必须包含实际值与原因");
            }
            foreach (string required in new[] { "visibility", "transparency", "renderer", "symbol", "label" })
                Assert(categories.Contains(required), "缺少计划类别: " + required);

            Dictionary<string, object> overrideArgs = new Dictionary<string, object>
            {
                { "layer_style", style },
                { "layer", "0" },
                { "apply_labels", false },
                { "refresh", false }
            };
            ReferenceStyleApplyPlan overridden = ReferenceStyleApplyPlan.Parse(overrideArgs);
            Assert(overridden.TargetLayer == "0", "layer 参数应覆盖目标图层");
            Assert(plan.Refresh, "单独应用图层时默认应立即刷新");
            Assert(!overridden.Refresh, "连续图层写入时应允许延迟刷新");
            ReferenceStyleApplyStep labelStep = Array.Find(overridden.Steps.ToArray(),
                delegate(ReferenceStyleApplyStep s) { return s.Category == "label"; });
            Assert(labelStep != null && labelStep.Status == "unsupported",
                "apply_labels=false 时标注应标记 unsupported");

            Dictionary<string, object> rasterStyle = StyleLayer("raster", "",
                new List<object>(), new List<object>());
            rasterStyle["renderer"] = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "unsupported_reason", "栅格色带暂未纳入" }
            };
            ReferenceStyleApplyPlan raster = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object> { { "layer_style", rasterStyle } });
            ReferenceStyleApplyStep rasterRenderer = Array.Find(raster.Steps.ToArray(),
                delegate(ReferenceStyleApplyStep s) { return s.Category == "renderer"; });
            Assert(rasterRenderer != null && rasterRenderer.Status == "unsupported",
                "栅格 renderer 必须标记 unsupported");
            Assert(rasterRenderer.Reason.Contains("栅格色带"), "unsupported 必须保留真实原因");
            bool hasSymbolStep = false;
            foreach (ReferenceStyleApplyStep step in raster.Steps)
                if (step.Category == "symbol") hasSymbolStep = true;
            Assert(!hasSymbolStep, "unsupported renderer 不应生成符号步骤");

            List<object> manySymbols = new List<object>();
            for (int index = 0; index < 70; index++)
                manySymbols.Add(new Dictionary<string, object>
                {
                    { "color", "#2166AC" },
                    { "value", "v" + index }
                });
            Dictionary<string, object> uniqueStyle = StyleLayer("unique-values", "CLASS",
                manySymbols, new List<object>());
            ReferenceStyleApplyPlan unique = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object> { { "layer_style", uniqueStyle } });
            Assert(unique.Symbols.Count == ReferenceStyleApplyPlan.MaximumSymbols,
                "符号数量必须限制在 64 个");
            Assert(unique.RendererField == "CLASS", "唯一值字段解析错误");
            bool hasLimitation = false;
            foreach (ReferenceStyleApplyStep step in unique.Steps)
                if (step.Category == "limitation") hasLimitation = true;
            Assert(hasLimitation, "符号超限时必须记录 limitation");

            Dictionary<string, object> badColor = new Dictionary<string, object>
            {
                { "color", "not-a-color" },
                { "value", "主干路" }
            };
            Dictionary<string, object> badStyle = StyleLayer("unique-values", "CLASS",
                new List<object> { badColor }, new List<object>());
            ReferenceStyleApplyPlan badPlan = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object> { { "layer_style", badStyle } });
            ReferenceStyleApplyStep badStep = Array.Find(badPlan.Steps.ToArray(),
                delegate(ReferenceStyleApplyStep s) { return s.Category == "symbol"; });
            Assert(badStep != null && badStep.Status == "unsupported",
                "无法解析的颜色不得臆测，必须标 unsupported");

            string styleJson = JsonUtil.Serialize(style);
            ReferenceStyleApplyPlan fromJson = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object> { { "layer_style", styleJson } });
            Assert(fromJson.Symbols.Count == 1 && fromJson.RendererType == "simple",
                "layer_style 应兼容 JSON 字符串输入");
            Assert(ReferenceStyleApplyPlan.NormalizeColor("#abc") == "#AABBCC",
                "短颜色应规范化");
            Assert(ReferenceStyleApplyPlan.NormalizeColor("red") == "",
                "非法颜色应拒绝");
            Pass();
        }

        private static void TestReferenceLayoutApplyPlan()
        {
            ReferenceStyleSnapshot snapshot = new ReferenceStyleSnapshot
            {
                Path = @"C:\ref\layout.mxd",
                PageWidth = 11,
                PageHeight = 8.5,
                PageUnits = "esriInches"
            };
            ReferenceLayoutElementStyle legendOne = new ReferenceLayoutElementStyle
            {
                Name = "图例",
                ElementType = "MapSurroundFrame",
                GeometryKind = "envelope",
                HasBounds = true,
                XMin = 7.5,
                YMin = 1.1,
                XMax = 9.5,
                YMax = 3.5,
                NativeClassId = "{CLSID-FRAME}",
                NativePayload = "FRAME-ONE",
                NativeSurroundClassId = "{CLSID-LEGEND}",
                NativeSurroundPayload = "LEGEND-ONE"
            };
            snapshot.LayoutElements.Add(legendOne);
            snapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "图例",
                ElementType = "MapSurroundFrame",
                GeometryKind = "envelope",
                HasBounds = true,
                XMin = 7.7,
                YMin = 1.2,
                XMax = 8.8,
                YMax = 5.4,
                NativeClassId = "{CLSID-FRAME}",
                NativePayload = "FRAME-TWO",
                NativeSurroundClassId = "{CLSID-LEGEND}",
                NativeSurroundPayload = "LEGEND-TWO"
            });
            snapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "上海市行政区划图",
                ElementType = "MapFrame",
                GeometryKind = "envelope",
                HasBounds = true,
                XMin = 0.7097,
                YMin = 0.75,
                XMax = 10.2097,
                YMax = 7.75,
                HasMapScale = true,
                MapScale = 24073.65553
            });
            snapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "",
                ElementType = "TextElement",
                GeometryKind = "point",
                HasBounds = true,
                XMin = 5.5,
                YMin = 7.7645,
                XMax = 5.5,
                YMax = 7.7645,
                Text = "上海市行政区划图",
                FontSize = 26,
                NativeClassId = "{CLSID-TEXT}",
                NativePayload = "TITLE"
            });
            snapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "North Arrow",
                ElementType = "MapSurroundFrame",
                NativeError = "对象不支持 IPersistStream。"
            });
            snapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "Scale Bar",
                ElementType = "MapSurroundFrame",
                GeometryKind = "envelope",
                HasBounds = true,
                XMin = 1.3,
                YMin = 0.7,
                XMax = 5.1,
                YMax = 1.0,
                NativeError = "对象不支持 IPersistStream。"
            });

            ReferenceLayoutApplyPlan plan = ReferenceLayoutApplyPlan.FromSnapshot(
                snapshot, snapshot.Path);
            Assert(plan.Steps.Count == snapshot.LayoutElements.Count + 1,
                "页面核对与每个布局元素都必须产生独立步骤");
            Assert(plan.Elements.Count == 6, "布局元素数量必须与参考一致");
            Assert(plan.Elements[0].Name == "图例" && plan.Elements[1].Name == "图例",
                "同名图例必须保留为两个独立计划项");
            Assert(plan.Elements[0].NativePayload == "FRAME-ONE" &&
                plan.Elements[1].NativePayload == "FRAME-TWO",
                "同名图例不得合并或覆盖原生载荷");
            Assert(plan.Elements[0].StepIndex != plan.Elements[1].StepIndex,
                "同名图例必须分别对应独立核验步骤");
            Assert(plan.OverlapReport.RedundantIndices.Count == 1 &&
                plan.OverlapReport.RedundantIndices[0] == 0,
                "高重叠同名图例应只跳过较早的冗余实例");
            Assert(plan.Steps[1].Status == "deduplicated" &&
                plan.Steps[2].Status == "pending",
                "默认复刻应跳过底层重复图例并保留最上层实例");
            Assert(plan.ReferenceElements.Count == 3 &&
                Object.ReferenceEquals(plan.ReferenceElements[0], snapshot.LayoutElements[1]) &&
                Object.ReferenceEquals(plan.ReferenceElements[1], snapshot.LayoutElements[2]) &&
                Object.ReferenceEquals(plan.ReferenceElements[2], snapshot.LayoutElements[3]),
                "删除候选只能包含实际待恢复元素，不能包含去重或不支持项");
            ReferenceLayoutApplyPlan strictPlan = ReferenceLayoutApplyPlan.FromSnapshot(
                snapshot, snapshot.Path, false);
            Assert(strictPlan.Steps[1].Status == "pending" &&
                strictPlan.Steps[2].Status == "pending" &&
                strictPlan.OverlapReport.RedundantIndices.Count == 1,
                "关闭去重后仍应保留两个图例，但重叠报告必须持续可见");
            Assert(strictPlan.ReferenceElements.Count == 4,
                "关闭去重后仅两个不支持元素应被排除在删除候选之外");
            ReferenceStyleSnapshot unsupportedSnapshot = new ReferenceStyleSnapshot
            {
                Path = @"C:\ref\unsupported.mxd",
                PageWidth = 11,
                PageHeight = 8.5,
                PageUnits = "esriInches"
            };
            unsupportedSnapshot.LayoutElements.Add(new ReferenceLayoutElementStyle
            {
                Name = "不可恢复元素",
                ElementType = "TextElement",
                HasBounds = false
            });
            ReferenceLayoutApplyPlan unsupportedPlan = ReferenceLayoutApplyPlan.FromSnapshot(
                unsupportedSnapshot, unsupportedSnapshot.Path);
            Assert(unsupportedPlan.Elements.Count == 1 &&
                unsupportedPlan.Steps[1].Status == "unsupported" &&
                unsupportedPlan.ReferenceElements.Count == 0,
                "全部不支持的布局计划不得产生任何删除候选");
            Assert(plan.Steps[0].Category == "page" && plan.Steps[0].Status == "pending",
                "第一个步骤必须是页面核对");
            Assert(plan.Steps[3].Category == "map-frame" && plan.Steps[3].Status == "pending",
                "参考 MapFrame 应保留当前主图框并调整边界/比例");
            Assert(plan.Steps[5].Status == "unsupported" &&
                plan.Steps[5].Reason.Contains("边界"),
                "没有可用边界的布局元素必须如实标记 unsupported，避免默认位置堆叠");
            Assert(plan.Steps[6].Status == "unsupported" &&
                plan.Steps[6].Reason.Contains("IPersistStream"),
                "有边界但没有原生载荷的布局元素必须如实标记 unsupported");
            Assert(plan.Elements[3].GeometryKind == "point",
                "文本元素的点几何必须保留，不能误当成矩形");

            Dictionary<string, object> verification = legendOne.ToVerificationDictionary();
            Assert(!verification.ContainsKey("native_payload") &&
                !verification.ContainsKey("native_surround_payload"),
                "布局核验输出不得携带 Base64 原生载荷");
            Assert(Convert.ToBoolean(verification["native_payload_present"]) &&
                Convert.ToBoolean(verification["native_surround_payload_present"]),
                "布局核验输出必须标明原生载荷存在");
            Assert(Convert.ToString(verification["geometry_kind"]) == "envelope" &&
                Convert.ToString(verification["map_surround_name"]) == "",
                "布局核验输出必须包含几何类型与地图环绕名称");
            string serialized = JsonUtil.Serialize(snapshot.ToDictionary());
            Assert(serialized.Contains("native_surround_payload") &&
                serialized.Contains("LEGEND-ONE"),
                "参考快照必须把地图环绕原生载荷传给应用端");
            Pass();
        }

        private static void TestLayoutOverlapResolver()
        {
            List<ReferenceLayoutElementStyle> elements =
                new List<ReferenceLayoutElementStyle>();
            elements.Add(Rect("图例", "MapSurroundFrame", 7.5, 1.1, 9.5, 3.5));
            elements.Add(Rect("图例", "MapSurroundFrame", 7.7, 1.2, 8.8, 5.4));
            elements.Add(Rect("North Arrow", "MapSurroundFrame", 8.98, 6.56, 9.26, 7.20));
            elements.Add(Rect("North Arrow", "MapSurroundFrame", 9.03, 6.57, 9.32, 7.23));
            elements.Add(Rect("上海市行政区划图", "MapFrame", 0.7, 0.75, 10.2, 7.75));
            elements.Add(Rect("Alternating Scale Bar", "MapSurroundFrame", 1.35, 0.75, 5.1, 1.0));
            elements.Add(Rect("", "TextElement", 5.5, 7.76, 5.5, 7.76));

            LayoutOverlapReport report = LayoutOverlapResolver.Analyze(elements);
            Assert(report.RedundantIndices.Count == 2 &&
                report.RedundantIndices[0] == 0 && report.RedundantIndices[1] == 2,
                "应识别两组同名高重叠元素并保留每组后一个实例");
            Assert(report.DuplicatePairs.Count == 2,
                "每组重复元素必须有一条可追溯的重叠记录");
            Assert(report.RemainingCollisions.Count == 0,
                "MapFrame 内嵌整饰元素属于正常布局，不应误报为组件碰撞");
            Assert(!report.Clean && !Convert.ToBoolean(report.ToDictionary()["clean"]),
                "参考存在重复元素时结构化报告不能标记 clean");

            List<ReferenceLayoutElementStyle> kept =
                new List<ReferenceLayoutElementStyle>();
            for (int index = 0; index < elements.Count; index++)
                if (!report.RedundantIndices.Contains(index)) kept.Add(elements[index]);
            LayoutOverlapReport cleaned = LayoutOverlapResolver.Analyze(kept);
            Assert(cleaned.Clean && Convert.ToBoolean(cleaned.ToDictionary()["clean"]),
                "去重后的布局应通过无重叠核验");

            List<ReferenceLayoutElementStyle> distinctCollision =
                new List<ReferenceLayoutElementStyle>
                {
                    Rect("图例", "MapSurroundFrame", 7.5, 1.1, 9.5, 3.5),
                    Rect("North Arrow", "MapSurroundFrame", 8.5, 2.0, 9.2, 3.0)
                };
            LayoutOverlapReport collision = LayoutOverlapResolver.Analyze(distinctCollision);
            Assert(collision.RedundantIndices.Count == 0 &&
                collision.RemainingCollisions.Count == 1 && !collision.Clean,
                "不同组件相交必须报告为剩余碰撞，不能当作同名重复静默删除");

            List<LayoutPlacement> placements = new List<LayoutPlacement>
            {
                new LayoutPlacement { Key = "legend", X = 1, Y = 1, Width = 2, Height = 1 },
                new LayoutPlacement { Key = "scale_bar", X = 1, Y = 1, Width = 2, Height = 1 }
            };
            LayoutOverlapResolver.ResolvePlacements(placements, 11, 8.5);
            Assert(placements[0].Resolved && placements[1].Resolved,
                "通用整饰的碰撞应能自动找到可用位置");
            double intersectWidth = Math.Min(placements[0].X + placements[0].Width,
                placements[1].X + placements[1].Width) -
                Math.Max(placements[0].X, placements[1].X);
            double intersectHeight = Math.Min(placements[0].Y + placements[0].Height,
                placements[1].Y + placements[1].Height) -
                Math.Max(placements[0].Y, placements[1].Y);
            Assert(intersectWidth <= 0 || intersectHeight <= 0,
                "避让后的两个整饰元素边界不得相交");

            List<LayoutPlacement> impossible = new List<LayoutPlacement>
            {
                new LayoutPlacement { Key = "legend", X = 0, Y = 0, Width = 9, Height = 6 },
                new LayoutPlacement { Key = "north_arrow", X = 0, Y = 0, Width = 8, Height = 5 }
            };
            LayoutOverlapResolver.ResolvePlacements(impossible, 10, 7);
            Assert(!impossible[1].Resolved,
                "页面无可用空间时必须如实返回未解决，不能假称避让成功");

            // Cross-language legend identity: Legend and 图例 are the same kind.
            List<ReferenceLayoutElementStyle> crossLanguage =
                new List<ReferenceLayoutElementStyle>
                {
                    Rect("Legend", "MapSurroundFrame", 8.1, 1.15, 9.55, 5.14),
                    Rect("图例", "MapSurroundFrame", 7.7, 1.12, 8.87, 5.44)
                };
            crossLanguage[0].MapSurroundKind = "legend";
            crossLanguage[1].MapSurroundKind = "legend";
            LayoutOverlapReport crossReport = LayoutOverlapResolver.Analyze(crossLanguage);
            Assert(crossReport.RedundantIndices.Count == 1 &&
                crossReport.RedundantIndices[0] == 0,
                "中英文图例同类型高重叠应识别为重复并保留后一个实例");

            // Different kinds must never be deduplicated even when they overlap.
            List<ReferenceLayoutElementStyle> differentKinds =
                new List<ReferenceLayoutElementStyle>
                {
                    Rect("图例", "MapSurroundFrame", 7.0, 1.0, 9.5, 5.0),
                    Rect("North Arrow", "MapSurroundFrame", 8.5, 2.0, 9.3, 4.5)
                };
            differentKinds[0].MapSurroundKind = "legend";
            differentKinds[1].MapSurroundKind = "north-arrow";
            LayoutOverlapReport diffReport = LayoutOverlapResolver.Analyze(differentKinds);
            Assert(diffReport.RedundantIndices.Count == 0 &&
                diffReport.RemainingCollisions.Count == 1,
                "不同类整饰即使重叠也不得当作重复删除，必须报为碰撞");

            // Same-kind existing element replacement.
            ReferenceLayoutElementStyle existingLegend = Rect(
                "Legend", "MapSurroundFrame", 8.1, 1.15, 9.55, 5.14);
            existingLegend.MapSurroundKind = "legend";
            List<ReferenceLayoutElementStyle> refElements =
                new List<ReferenceLayoutElementStyle> { crossLanguage[1] };
            Assert(LayoutOverlapResolver.ShouldReplaceExistingElement(
                    existingLegend, refElements),
                "同类型旧图例应被替换，即使名称语言不同");

            ReferenceLayoutElementStyle existingScaleBar = Rect(
                "Alternating Scale Bar", "MapSurroundFrame", 1.3, 0.75, 5.1, 1.0);
            existingScaleBar.MapSurroundKind = "scale-bar";
            Assert(!LayoutOverlapResolver.ShouldReplaceExistingElement(
                    existingScaleBar, refElements),
                "不同类整饰不得被替换，即使名称相似");

            // MapFrame must never be replaced.
            ReferenceLayoutElementStyle existingFrame = Rect(
                "上海市行政区划图", "MapFrame", 0.7, 0.75, 10.2, 7.75);
            Assert(!LayoutOverlapResolver.ShouldReplaceExistingElement(
                    existingFrame, refElements),
                "MapFrame 必须保留，不得被替换");

            // TextElement replacement only matches same text.
            ReferenceLayoutElementStyle existingTitle = new ReferenceLayoutElementStyle
            {
                Name = "",
                ElementType = "TextElement",
                GeometryKind = "point",
                HasBounds = true,
                Text = "上海市行政区划图"
            };
            ReferenceLayoutElementStyle refTitle = new ReferenceLayoutElementStyle
            {
                Name = "",
                ElementType = "TextElement",
                GeometryKind = "point",
                HasBounds = true,
                Text = "上海市行政区划图"
            };
            ReferenceLayoutElementStyle otherTitle = new ReferenceLayoutElementStyle
            {
                Name = "",
                ElementType = "TextElement",
                GeometryKind = "point",
                HasBounds = true,
                Text = "另一幅地图"
            };
            Assert(LayoutOverlapResolver.ShouldReplaceExistingElement(
                    existingTitle, new List<ReferenceLayoutElementStyle> { refTitle }),
                "同文本旧标题应被替换");
            Assert(!LayoutOverlapResolver.ShouldReplaceExistingElement(
                    existingTitle, new List<ReferenceLayoutElementStyle> { otherTitle }),
                "不同文本标题不得被替换");

            Pass();
        }

        private static void TestReferenceRasterApplyPlan()
        {
            // A fully readable stretch-color-ramp raster reference must plan a
            // pending renderer write with normalized colours.
            Dictionary<string, object> raster = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "stretch-color-ramp" },
                { "band_index", 0 },
                { "band_count", 1 },
                { "stretch_type", "esriRasterStretch_MinimumMaximum" },
                { "color_ramp_kind", "algorithmic" },
                { "color_ramp_colors", new List<object> { "#abc", "440154" } },
                { "invert", true },
                { "standard_deviations", 2.5 }
            };
            ReferenceStyleApplyPlan plan = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "高程" },
                            { "renderer", raster }
                        }
                    }
                });
            Assert(plan.RendererType == "raster", "栅格 renderer 类型必须保留为 raster");
            Assert(plan.RasterRendererKind == "stretch-color-ramp",
                "拉伸色带类型必须原样传递");
            Assert(plan.BandIndex == 0 && plan.BandCount == 1, "波段信息必须原样传递");
            Assert(plan.StretchType == "esriRasterStretch_MinimumMaximum",
                "拉伸类型必须保留原始枚举名");
            Assert(plan.ColorRampColors.Count == 2 &&
                plan.ColorRampColors[0] == "#AABBCC" &&
                plan.ColorRampColors[1] == "#440154",
                "色带颜色必须规范化为 #RRGGBB");
            Assert(plan.HasInvert && plan.Invert, "invert 必须原样传递");
            Assert(plan.HasStandardDeviations && plan.StandardDeviations == 2.5,
                "标准差参数必须原样传递");
            Assert(plan.Steps.Count == 1 && plan.Steps[0].Category == "renderer" &&
                plan.Steps[0].Status == "pending",
                "可读取的拉伸色带栅格必须计划为 pending 写入");

            // An unreadable raster renderer keeps its reason and stays unsupported.
            Dictionary<string, object> unreadable = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "unique-value" },
                { "unsupported_reason", "本版只读取与写入拉伸色带。" }
            };
            ReferenceStyleApplyPlan blocked = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "高程" },
                            { "renderer", unreadable }
                        }
                    }
                });
            Assert(blocked.Steps.Count == 1 && blocked.Steps[0].Status == "unsupported" &&
                blocked.Steps[0].Reason.Contains("拉伸色带"),
                "带 unsupported_reason 的栅格必须保持 unsupported 且保留原因");

            // A raster renderer without a stretch type must never be guessed.
            Dictionary<string, object> noStretch = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "stretch-color-ramp" },
                { "color_ramp_colors", new List<object> { "#000000", "#FFFFFF" } }
            };
            ReferenceStyleApplyPlan missingStretch = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "高程" },
                            { "renderer", noStretch }
                        }
                    }
                });
            Assert(missingStretch.Steps[0].Status == "unsupported" &&
                missingStretch.Steps[0].Reason.Contains("stretch_type"),
                "缺少拉伸类型时不得猜测，必须标 unsupported");

            // Fewer than two parseable colours must not be guessed either.
            Dictionary<string, object> oneColor = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "stretch-color-ramp" },
                { "stretch_type", "esriRasterStretch_NONE" },
                { "color_ramp_colors", new List<object> { "not-a-color" } }
            };
            ReferenceStyleApplyPlan missingColors = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "高程" },
                            { "renderer", oneColor }
                        }
                    }
                });
            Assert(missingColors.Steps[0].Status == "unsupported" &&
                missingColors.Steps[0].Reason.Contains("色带"),
                "可解析颜色不足 2 个时必须标 unsupported，不得猜测色带");

            // Non-stretch raster kinds stay unsupported even without a reason.
            Dictionary<string, object> rgb = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "rgb" },
                { "stretch_type", "esriRasterStretch_NONE" },
                { "color_ramp_colors", new List<object> { "#000000", "#FFFFFF" } }
            };
            ReferenceStyleApplyPlan rgbPlan = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "影像" },
                            { "renderer", rgb }
                        }
                    }
                });
            Assert(rgbPlan.Steps[0].Status == "unsupported" &&
                rgbPlan.Steps[0].Reason.Contains("stretch-color-ramp"),
                "非拉伸色带栅格类型必须标 unsupported");

            // Colour lists stay bounded at eight entries.
            List<object> many = new List<object>();
            for (int index = 0; index < 12; index++)
                many.Add("#" + index.ToString("X6"));
            Dictionary<string, object> tooMany = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "stretch-color-ramp" },
                { "stretch_type", "esriRasterStretch_NONE" },
                { "color_ramp_colors", many }
            };
            ReferenceStyleApplyPlan bounded = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "高程" },
                            { "renderer", tooMany }
                        }
                    }
                });
            Assert(bounded.ColorRampColors.Count == 8,
                "色带颜色必须有界，最多保留 8 个");
            Pass();
        }

        private static ReferenceLayoutElementStyle Rect(string name, string elementType,
            double xmin, double ymin, double xmax, double ymax)
        {
            return new ReferenceLayoutElementStyle
            {
                Name = name,
                MapSurroundName = name,
                ElementType = elementType,
                GeometryKind = String.Equals(elementType, "TextElement",
                    StringComparison.Ordinal) ? "point" : "envelope",
                HasBounds = true,
                XMin = xmin,
                YMin = ymin,
                XMax = xmax,
                YMax = ymax
            };
        }

        private static void TestBatchScope()
        {
            Assembly plugin = Assembly.Load("ArcMapAI");
            Type executor = plugin.GetType("ArcMapAI.MapToolExecutor", true);
            Type scope = executor.GetNestedType("BatchScope", BindingFlags.Public);
            FieldInfo depth = executor.GetField("_batchDepth", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo pending = executor.GetField("_batchRefreshPending", BindingFlags.NonPublic | BindingFlags.Static);
            FieldInfo document = executor.GetField("_batchDocument", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo endBatch = executor.GetMethod("EndBatch", BindingFlags.Public | BindingFlags.Static);
            IDisposable outer = null;
            IDisposable inner = null;
            try
            {
                outer = (IDisposable)Activator.CreateInstance(scope);
                inner = (IDisposable)Activator.CreateInstance(scope);
                Assert((int)depth.GetValue(null) == 2, "嵌套批处理深度应累计为 2");
                pending.SetValue(null, true);
                document.SetValue(null, null);

                inner.Dispose();
                Assert((int)depth.GetValue(null) == 1 && (bool)pending.GetValue(null),
                    "内层批处理释放不得提前结束外层或清除待刷新状态");
                inner.Dispose();
                Assert((int)depth.GetValue(null) == 1,
                    "重复释放同一批处理不得重复递减深度");

                outer.Dispose();
                Assert((int)depth.GetValue(null) == 0 && !(bool)pending.GetValue(null) &&
                    document.GetValue(null) == null,
                    "最外层批处理释放后必须清空深度、待刷新状态与文档引用");
                outer.Dispose();
                endBatch.Invoke(null, null);
                Assert((int)depth.GetValue(null) == 0,
                    "没有活动批处理时 EndBatch 不得产生负深度");
            }
            finally
            {
                if (inner != null)
                    inner.Dispose();
                if (outer != null)
                    outer.Dispose();
                while ((int)depth.GetValue(null) > 0)
                    endBatch.Invoke(null, null);
            }
            Pass();
        }

        private static void TestToolExecutionTrace()
        {
            Dictionary<string, object> success = new Dictionary<string, object>
            {
                { "ok", true },
                { "result", new Dictionary<string, object>
                    {
                        { "layer", "道路" }, { "applied", 5 },
                        { "failed", 0 }, { "unsupported", 0 }
                    }
                }
            };
            ToolExecutionTraceEntry done = ToolExecutionTrace.Create(
                "apply_reference_layer_style", "{\"layer\":\"道路\"}", success);
            Assert(done.Status == "done" && done.Summary.Contains("layer=道路"),
                "成功工具必须显示 done 与真实结果摘要");

            Dictionary<string, object> mixedPayload = new Dictionary<string, object>
            {
                { "ok", true },
                { "result", new Dictionary<string, object>
                    {
                        { "applied", 1 }, { "failed", 1 }
                    }
                }
            };
            ToolExecutionTraceEntry partial = ToolExecutionTrace.Create(
                "apply_reference_layer_style", "{}", mixedPayload);
            Assert(partial.Status == "partial", "部分成功部分失败必须显示 partial");
            Assert(ToolExecutionTrace.ClassifyOutcome(true, new Dictionary<string, object>
            {
                { "failed", 1 }
            }) == "failed", "全部失败的逐项结果不得显示成功");
            Assert(ToolExecutionTrace.ClassifyOutcome(true, new Dictionary<string, object>
            {
                { "unsupported", 1 }
            }) == "unsupported", "全部不支持的逐项结果必须显示 unsupported");
            Assert(ToolExecutionTrace.ClassifyOutcome(true, new Dictionary<string, object>
            {
                { "applied", 1 }, { "unsupported", 1 }
            }) == "partial", "部分支持部分不支持必须显示 partial");
            Assert(ToolExecutionTrace.ClassifyOutcome(true, new Dictionary<string, object>
            {
                { "verified", "1" }
            }) == "done", "verified 计数应识别为已完成工作");
            Assert(ToolExecutionTrace.ClassifyOutcome(false, new Dictionary<string, object>()) == "failed",
                "传输失败状态优先于逐项计数");

            Assert(ToolExecutionTrace.Format(7, done).Contains("命令 #7") &&
                ToolExecutionTrace.Format(7, done).Contains("apply_reference_layer_style"),
                "面板轨迹必须显示命令序号和工具名");

            Dictionary<string, object> failure = new Dictionary<string, object>
            {
                { "ok", false }, { "error", "原生符号恢复失败" }
            };
            ToolExecutionTraceEntry failed = ToolExecutionTrace.Create(
                "apply_reference_layer_style", "{}", failure);
            Assert(failed.Status == "failed" && failed.Summary.Contains("原生符号"),
                "失败工具必须显示 failed 与真实错误");

            Dictionary<string, object> blocked = new Dictionary<string, object>
            {
                { "ok", false }, { "blocked_repetition", true },
                { "error", "重复调用被拦截" }
            };
            ToolExecutionTraceEntry blockedEntry = ToolExecutionTrace.Create(
                "get_map_info", "{}", blocked);
            Assert(blockedEntry.Status == "blocked" &&
                blockedEntry.Summary.Contains("未执行"),
                "被重复调用护栏拦截的命令不得写成已执行");

            Dictionary<string, object> cancelled = new Dictionary<string, object>
            {
                { "ok", false }, { "cancelled", true },
                { "error", "用户已取消，本次未执行。" }
            };
            ToolExecutionTraceEntry cancelledEntry = ToolExecutionTrace.Create(
                "get_map_info", "{}", cancelled);
            Assert(cancelledEntry.Status == "blocked" &&
                cancelledEntry.Summary.Contains("取消") &&
                cancelledEntry.Summary.Contains("未执行"),
                "取消后合成的工具响应必须明确标记为未执行");

            string longPayload = new string('A', 5000);
            string compact = ToolExecutionTrace.CompactArguments(
                "{\"layer_style\":{\"name\":\"区县政府\",\"native_payload\":\"" +
                longPayload + "\"},\"layout_style\":{\"layout_elements\":[]}," +
                "\"reference_path\":\"C:\\\\ref\\\\map.mxd\"}");
            Assert(!compact.Contains(longPayload), "参数预览不得输出完整原生载荷");
            Assert(compact.Contains("区县政府") && compact.Contains("省略长载荷"),
                "参数预览应保留参考图层名并明确标注载荷省略");
            Assert(compact.Length <= ToolExecutionTrace.MaximumPreviewLength,
                "参数预览必须受长度上限约束");
            Assert(ToolExecutionTrace.CompactArguments("not-json") == "<参数 JSON 无效>",
                "无效参数 JSON 必须如实报告");

            ToolExecutionTraceEntry external = ToolExecutionTrace.Create(
                "get_map_info", "{}", success);
            external.Source = "MCP";
            external.Index = 12;
            external.ElapsedMs = 12.5;
            string compactLine = ToolExecutionTrace.FormatCompactLine(12, external);
            Assert(compactLine.Contains("外部工具执行记录 #12") &&
                compactLine.Contains("done") && compactLine.Contains("get_map_info") &&
                compactLine.Contains("12.5 ms"),
                "折叠面板单行记录应包含角色、序号、状态、工具与耗时");
            Assert(!compactLine.Contains("\n") && !compactLine.Contains("\r") &&
                compactLine.Length <= ToolExecutionTrace.MaximumCompactLineLength,
                "折叠面板记录必须是受长度上限约束的单行文本");
            Pass();
        }

        private static void TestToolTracePanel()
        {
            ToolExecutionTraceEntry entry = new ToolExecutionTraceEntry
            {
                Tool = "get_map_info",
                ArgumentsJson = "{}",
                Status = "done",
                Summary = "执行完成",
                Source = "Agent"
            };
            using (Form host = new Form())
            using (ToolTracePanel panel = new ToolTracePanel())
            {
                host.Width = 900;
                host.Height = 320;
                host.Controls.Add(panel);
                host.Show();
                panel.SetExpanded(true);
                Application.DoEvents();
                FieldInfo detailsField = typeof(ToolTracePanel).GetField("_details",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                FieldInfo linesField = typeof(ToolTracePanel).GetField("_lines",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                MethodInfo firstVisibleMethod = typeof(ToolTracePanel).GetMethod(
                    "GetFirstVisibleLine", BindingFlags.NonPublic | BindingFlags.Instance);
                TextBox details = (TextBox)detailsField.GetValue(panel);
                List<string> lines = (List<string>)linesField.GetValue(panel);
                panel.CreateControl();
                details.CreateControl();
                Assert(details.Handle != IntPtr.Zero, "轨迹测试需要真实文本框句柄");
                for (int i = 1; i <= 500; i++)
                    panel.Add(i, entry);
                Assert(panel.EntryCount == 500 && lines.Count == 500 &&
                    panel.DetailText == String.Join(Environment.NewLine, lines.ToArray()),
                    "轨迹达到 500 行时文本必须与滚动窗口一致");

                details.SelectionStart = 0;
                details.SelectionLength = 0;
                details.ScrollToCaret();
                int firstBefore = (int)firstVisibleMethod.Invoke(panel, null);
                int secondLine = details.GetFirstCharIndexFromLine(1);
                if (secondLine < 0) secondLine = 0;
                details.SelectionStart = Math.Min(details.TextLength - 1, secondLine + 2);
                details.SelectionLength = Math.Min(5,
                    details.TextLength - details.SelectionStart);
                int selectionStart = details.SelectionStart;
                int selectionLength = details.SelectionLength;
                int removedCharacters = lines[0].Length + Environment.NewLine.Length;
                panel.Add(501, entry);
                int firstAfter = (int)firstVisibleMethod.Invoke(panel, null);
                Assert(panel.EntryCount == 501 && lines.Count == 500 &&
                    lines[0].Contains("#2") && lines[499].Contains("#501"),
                    "轨迹淘汰旧行后必须保留 500 行且编号连续");
                Assert(firstAfter == firstBefore,
                    "用户阅读历史时新增轨迹不得改变首个可见行");
                Assert(details.SelectionStart == Math.Max(0, selectionStart - removedCharacters) &&
                    details.SelectionLength == selectionLength,
                    "淘汰旧行后必须调整并保留用户选区");

                details.SelectionStart = details.TextLength;
                details.SelectionLength = 0;
                details.ScrollToCaret();
                panel.Add(502, entry);
                int lastLine = details.GetLineFromCharIndex(details.TextLength - 1);
                int firstAtBottom = (int)firstVisibleMethod.Invoke(panel, null);
                int visibleLines = Math.Max(1, details.ClientSize.Height /
                    Math.Max(1, details.Font.Height));
                Assert(firstAtBottom + visibleLines >= lastLine + 1,
                    "用户位于底部时新增轨迹必须继续跟踪最新记录 (first=" +
                    firstAtBottom + ", visible=" + visibleLines + ", last=" + lastLine +
                    ", height=" + details.ClientSize.Height + ", font=" + details.Font.Height + ")");
                Assert(lines.Count == 500 && lines[0].Contains("#3") &&
                    lines[499].Contains("#502") &&
                    panel.DetailText == String.Join(Environment.NewLine, lines.ToArray()),
                    "连续淘汰后轨迹文本和编号仍必须一致");
            }
            Pass();
        }

        private static void TestFileToolThreadRouting()
        {
            Assembly plugin = Assembly.Load("ArcMapAI");
            Type fileTools = plugin.GetType("ArcMapAI.FileTools", true);
            MethodInfo canRun = fileTools.GetMethod("CanRunOnBackgroundThread",
                BindingFlags.Public | BindingFlags.Static);
            string[] backgroundTools = { "list_directory", "read_text_file", "copy_file", "extract_zip", "inspect_map_image", "compare_map_images" };
            foreach (string tool in backgroundTools)
                Assert((bool)canRun.Invoke(null, new object[] { tool }),
                    "纯文件工具应允许后台执行: " + tool);
            string[] uiTools = { "delete_file", "inspect_mxd", "open_mxd", "get_map_info",
                "buffer_features", "clip_features", "spatial_join_features" };
            foreach (string tool in uiTools)
                Assert(!(bool)canRun.Invoke(null, new object[] { tool }),
                    "文档或交互工具必须留在 UI 线程: " + tool);
            Assert(!(bool)canRun.Invoke(null, new object[] { null }),
                "空工具名不得进入后台文件分支");
            Pass();
        }

        private static void TestLlmTimeoutClassification()
        {
            // 本地只接受连接、永不响应的 TCP 服务，真实触发 HttpClient 超时路径。
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                Assembly plugin = Assembly.Load("ArcMapAI");
                Type agentType = plugin.GetType("ArcMapAI.LlmAgent", true);
                object agent = Activator.CreateInstance(agentType);
                try
                {
                    FieldInfo httpField = agentType.GetField("_http",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    object http = httpField.GetValue(agent);
                    PropertyInfo timeoutProperty = http.GetType().GetProperty("Timeout");
                    timeoutProperty.SetValue(http, TimeSpan.FromSeconds(2), null);

                    Type settingsType = plugin.GetType("ArcMapAI.LlmSettings", true);
                    object settings = Activator.CreateInstance(settingsType);
                    settingsType.GetProperty("ApiBase").SetValue(settings,
                        "http://127.0.0.1:" + port.ToString(), null);

                    MethodInfo send = agentType.GetMethod("SendAsync",
                        BindingFlags.NonPublic | BindingFlags.Instance);
                    Dictionary<string, object> payload = new Dictionary<string, object>();

                    Task timeoutTask = (Task)send.Invoke(agent,
                        new object[] { settings, "test-key", payload, CancellationToken.None });
                    Exception timeoutError = CaptureTaskError(timeoutTask);
                    Assert(timeoutError is TimeoutException,
                        "用户未取消时超时应翻译为 TimeoutException，实际: " + timeoutError.GetType().Name);
                    Assert(timeoutError.Message.Contains("超时"),
                        "超时错误应明确提示超时: " + timeoutError.Message);
                    Assert(timeoutError.InnerException is OperationCanceledException,
                        "超时错误应保留原始取消异常");

                    using (CancellationTokenSource cancelled = new CancellationTokenSource())
                    {
                        cancelled.Cancel();
                        Task cancelTask = (Task)send.Invoke(agent,
                            new object[] { settings, "test-key", payload, cancelled.Token });
                        Exception cancelError = CaptureTaskError(cancelTask);
                        Assert(cancelError is OperationCanceledException,
                            "用户取消应保持 OperationCanceledException，实际: " + cancelError.GetType().Name);
                        Assert(!(cancelError is TimeoutException),
                            "用户取消不得被翻译为超时");
                    }
                }
                finally
                {
                    try { ((IDisposable)agent).Dispose(); } catch { }
                }
            }
            finally
            {
                listener.Stop();
            }
            Pass();
        }

        private static Exception CaptureTaskError(Task task)
        {
            try
            {
                bool completed = task.Wait(TimeSpan.FromSeconds(30));
                Assert(completed, "请求应在 30 秒内结束");
            }
            catch (AggregateException ex)
            {
                Assert(ex.InnerExceptions.Count > 0, "失败任务应包含异常");
                return ex.InnerExceptions[0];
            }
            Assert(false, "请求应失败而不是成功");
            return null;
        }

        private static void TestReferenceSnapshotCache()
        {
            ReferenceSnapshotCache.Reset();
            string directory = Path.Combine(Path.GetTempPath(),
                "ArcMapAI-cache-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "reference.mxd");
            try
            {
                File.WriteAllText(path, "first");
                ReferenceStyleSnapshot first = new ReferenceStyleSnapshot { Path = path };
                bool hit;
                ReferenceStyleSnapshot loaded = ReferenceSnapshotCache.GetOrCreate(
                    path, delegate { return first; }, out hit);
                Assert(!hit && Object.ReferenceEquals(loaded, first),
                    "第一次读取参考快照必须调用工厂且不能命中缓存");

                ReferenceStyleSnapshot cached = ReferenceSnapshotCache.GetOrCreate(
                    path, delegate { return new ReferenceStyleSnapshot(); }, out hit);
                Assert(hit && Object.ReferenceEquals(cached, first),
                    "文件未变化时必须复用同一份只读快照");

                File.WriteAllText(path, "changed with a different length");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
                ReferenceStyleSnapshot second = new ReferenceStyleSnapshot { Path = path };
                ReferenceStyleSnapshot refreshed = ReferenceSnapshotCache.GetOrCreate(
                    path, delegate { return second; }, out hit);
                Assert(!hit && Object.ReferenceEquals(refreshed, second),
                    "参考文件大小或修改时间变化后必须重新读取，不能返回陈旧快照");

                Dictionary<string, object> stats = ReferenceSnapshotCache.Stats();
                Assert(Convert.ToInt64(stats["hits"]) == 1,
                    "缓存命中统计应为 1");
                Assert(Convert.ToInt64(stats["misses"]) == 2,
                    "缓存未命中统计应为 2");
                Assert(Convert.ToInt64(stats["invalidated"]) >= 1,
                    "文件签名变化必须记为失效");
                Assert(Convert.ToInt32(stats["max_entries"]) == 4,
                    "缓存条目上限应为 4");
            }
            finally
            {
                ReferenceSnapshotCache.Reset();
                try { Directory.Delete(directory, true); } catch { }
            }
            Pass();
        }

        private static void TestToolPerformanceStats()
        {
            ToolPerformanceStats.Reset();
            ToolPerformanceStats.Record("get_map_info", 10, true);
            ToolPerformanceStats.Record("apply_reference_layout", 600, false);
            ToolPerformanceStats.Record("get_layer_style", 30, true);
            Dictionary<string, object> stats = ToolPerformanceStats.Snapshot();
            Assert(Convert.ToInt64(stats["calls"]) == 3, "工具调用总数应为 3");
            Assert(Convert.ToInt64(stats["failures"]) == 1, "失败工具数应为 1");
            Assert(Convert.ToInt64(stats["slow_calls"]) == 1, "超过 500 ms 的慢调用应为 1");
            Assert(Convert.ToDouble(stats["p95_ms"]) == 600, "三项样本的 P95 应为 600 ms");
            Assert(Convert.ToDouble(stats["max_ms"]) == 600, "最大耗时应为 600 ms");
            Assert(Convert.ToDouble(stats["mean_ms"]) > 213 &&
                Convert.ToDouble(stats["mean_ms"]) < 214, "平均耗时应约为 213.33 ms");
            Assert(Convert.ToString(stats["last_tool"]) == "get_layer_style",
                "最后调用工具名错误");
            List<object> recent = (List<object>)stats["recent_calls"];
            Assert(recent.Count == 3, "最近调用应保留 3 项");

            ToolPerformanceStats.Reset();
            ToolPerformanceStats.Record("apply_reference_layer_style", 10, "partial");
            ToolPerformanceStats.Record("apply_reference_layer_style", 20, "unsupported");
            ToolPerformanceStats.Record("get_document", 30, "failed");
            ToolPerformanceStats.Record("get_document", 40, "done");
            stats = ToolPerformanceStats.Snapshot();
            Assert(Convert.ToInt64(stats["failures"]) == 1, "硬失败必须单独统计");
            Assert(Convert.ToInt64(stats["partial"]) == 1, "部分完成必须单独统计");
            Assert(Convert.ToInt64(stats["unsupported"]) == 1, "不支持必须单独统计");
            Assert(Math.Abs(Convert.ToDouble(stats["success_rate"]) - 25.0) < 0.001,
                "成功率不得包含 partial 或 unsupported");
            Assert(Convert.ToString(stats["last_outcome"]) == "done", "必须返回最后执行结果");
            recent = (List<object>)stats["recent_calls"];
            Dictionary<string, object> partialRecord = (Dictionary<string, object>)recent[0];
            Dictionary<string, object> unsupportedRecord = (Dictionary<string, object>)recent[1];
            Assert(Convert.ToString(partialRecord["outcome"]) == "partial" &&
                Convert.ToString(unsupportedRecord["outcome"]) == "unsupported" &&
                !Convert.ToBoolean(partialRecord["ok"]), "历史记录必须保留详细结果");
            ToolPerformanceStats.Reset();
            Dictionary<string, object> empty = ToolPerformanceStats.Snapshot();
            Assert(Convert.ToInt64(empty["calls"]) == 0, "重置后统计必须清零");
            Pass();
        }

        private static void TestToolExecutionMonitor()
        {
            ToolExecutionMonitor.ResetSequence();
            List<ToolExecutionTraceEntry> received = new List<ToolExecutionTraceEntry>();
            using (ToolExecutionMonitor.Subscribe(
                delegate(ToolExecutionTraceEntry entry) { received.Add(entry); }))
            {
                ToolExecutionMonitor.PublishExternal("get_map_info", "{}", true, "",
                    new Dictionary<string, object> { { "document", "demo.mxd" } }, 12.5);
                ToolExecutionMonitor.PublishExternal("bad_tool", "{}", false,
                    "工具失败", null, 7.0);
            }
            Assert(received.Count == 2, "订阅者应收到两条外部 MCP 工具记录");
            Assert(received[0].Status == "done" && received[0].Source == "MCP" &&
                received[0].Index == 1 && received[0].ElapsedMs == 12.5,
                "成功 MCP 记录应包含 done、来源、序号和真实耗时");
            Assert(received[1].Status == "failed", "失败的 MCP 命令必须显示 failed");
            string formatted = ToolExecutionTrace.FormatExternal(received[0]);
            Assert(formatted.Contains("命令 #1") && formatted.Contains("get_map_info") &&
                formatted.Contains("MCP") && formatted.Contains("12.5 ms"),
                "外部命令格式必须显示序号、工具名、来源与耗时");
            ToolExecutionMonitor.PublishExternal("get_map_info", "{}", true, "",
                new Dictionary<string, object>(), 3.0);
            Assert(received.Count == 2, "订阅释放后不应继续收到工具记录");
            Pass();
        }

        private static void TestToolCatalogCache()
        {
            List<Dictionary<string, object>> first = ToolCatalog.CreateOpenAiTools();
            List<Dictionary<string, object>> second = ToolCatalog.CreateOpenAiTools();
            Assert(first.Count == 50, "工具 schema 数量应为 50");
            bool hasStyleInspector = false;
            bool hasStyleApplier = false;
            bool hasStyleReader = false;
            bool hasLayoutApplier = false;
            bool hasLayoutReader = false;
            Dictionary<string, Dictionary<string, object>> functions =
                new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (Dictionary<string, object> tool in first)
            {
                string json = JsonUtil.Serialize(tool);
                if (json.Contains("inspect_mxd_style"))
                    hasStyleInspector = true;
                if (json.Contains("apply_reference_layer_style"))
                    hasStyleApplier = true;
                if (json.Contains("get_layer_style"))
                    hasStyleReader = true;
                if (json.Contains("apply_reference_layout"))
                    hasLayoutApplier = true;
                if (json.Contains("get_layout_style"))
                    hasLayoutReader = true;
                Dictionary<string, object> function = (Dictionary<string, object>)tool["function"];
                functions.Add(Convert.ToString(function["name"]), function);
            }
            Assert(hasStyleInspector, "工具目录应包含 inspect_mxd_style");
            Assert(hasStyleApplier, "工具目录应包含 apply_reference_layer_style");
            Assert(hasStyleReader, "工具目录应包含 get_layer_style");
            Assert(hasLayoutApplier, "工具目录应包含 apply_reference_layout");
            Assert(hasLayoutReader, "工具目录应包含 get_layout_style");
            ValidateAnalysisSchema(functions, "buffer_features", new[] { "layer", "distance", "output_path" });
            ValidateAnalysisSchema(functions, "clip_features", new[] { "layer", "clip_layer", "output_path" });
            ValidateAnalysisSchema(functions, "spatial_join_features", new[] { "target_layer", "join_layer", "output_path" });
            ValidateAnalysisSchema(functions, "intersect_layers", new[] { "input_layers", "output_path" });
            ValidateAnalysisSchema(functions, "replicate_terrain", new[] { "source_path", "destination_directory" });
            Dictionary<string, object> intersection = (Dictionary<string, object>)functions["intersect_layers"]["parameters"];
            Dictionary<string, object> arguments = (Dictionary<string, object>)intersection["properties"];
            Dictionary<string, object> layers = (Dictionary<string, object>)arguments["input_layers"];
            Assert((string)layers["type"] == "array" && (int)layers["minItems"] == 2 && (int)layers["maxItems"] == 8,
                "相交工具必须声明 2 到 8 个输入图层");
            Assert((string)((Dictionary<string, object>)layers["items"])["type"] == "string",
                "相交工具必须声明每个数组成员的类型");
            ValidateAnalysisSchema(functions, "compare_mxd_style", new[] { "reference_path" });
            ValidateAnalysisSchema(functions, "inspect_map_image", new[] { "path" });
            ValidateAnalysisSchema(functions, "compare_map_images", new[] { "reference_path", "candidate_path" });
            ValidateAnalysisSchema(functions, "extract_zip", new[] { "archive_path", "destination_directory" });
            ValidateAnalysisSchema(functions, "get_raster_info", new[] { "layer" });
            ValidateAnalysisSchema(functions, "set_raster_classified_colors", new[] { "layer", "colors" });
            ValidateAnalysisSchema(functions, "move_layer", new[] { "layer", "position" });
            ValidateAnalysisSchema(functions, "set_layer_transparency", new[] { "layer", "transparency" });
            ValidateAnalysisSchema(functions, "add_raster_layer", new[] { "data_path" });
            ValidateAnalysisSchema(functions, "create_contours", new[] { "layer", "contour_interval", "output_path" });
            ValidateAnalysisSchema(functions, "create_hillshade", new[] { "layer", "output_path" });
            Assert(Object.ReferenceEquals(first, second), "工具 schema 应复用缓存实例");
            Pass();
        }

        private static void ValidateAnalysisSchema(
            Dictionary<string, Dictionary<string, object>> functions,
            string name,
            string[] expectedRequired)
        {
            Assert(functions.ContainsKey(name), "工具目录缺少 " + name);
            Dictionary<string, object> parameters =
                (Dictionary<string, object>)functions[name]["parameters"];
            Dictionary<string, object> properties =
                (Dictionary<string, object>)parameters["properties"];
            string[] required = (string[])parameters["required"];
            Assert(required.Length == expectedRequired.Length, name + " 必填参数数量错误");
            foreach (string parameter in expectedRequired)
            {
                Assert(properties.ContainsKey(parameter), name + " 缺少参数 " + parameter);
                Assert(Array.IndexOf(required, parameter) >= 0, name + " 未将 " + parameter + " 标记为必填");
            }
        }

        private static void TestRunStatus()
        {
            Assert(RunStatus.FormatElapsed(TimeSpan.Zero) == "0s", "耗时应从 0s 开始");
            Assert(RunStatus.FormatElapsed(TimeSpan.FromSeconds(12.9)) == "12s", "秒数应向下取整");
            Assert(RunStatus.FormatElapsed(TimeSpan.FromSeconds(59)) == "59s", "59 秒仍按秒显示");
            Assert(RunStatus.FormatElapsed(TimeSpan.FromSeconds(60)) == "1m00s", "60 秒应进位为分");
            Assert(RunStatus.FormatElapsed(TimeSpan.FromSeconds(125)) == "2m05s", "秒位应补零");
            Assert(RunStatus.FormatElapsed(TimeSpan.FromSeconds(-3)) == "0s", "负耗时应钳制为 0");
            Assert(RunStatus.Format("正在思考", TimeSpan.FromSeconds(23)) == "正在思考 · 23s",
                "运行状态应拼接进度与耗时");
            Assert(RunStatus.Format("", TimeSpan.FromSeconds(5)) == "正在处理 · 5s",
                "空进度应有默认文案");
            Assert(RunStatus.Format("  执行工具  ", TimeSpan.FromSeconds(61)) == "执行工具 · 1m01s",
                "进度文本应去除首尾空白");
        }

        private static void TestChatMessageQueue()
        {
            PendingChatRequest first = new PendingChatRequest();
            first.UpdateText("第一条");
            PendingChatRequest second = new PendingChatRequest();
            second.UpdateText("第二条");
            PendingChatRequest urgent = new PendingChatRequest();
            urgent.UpdateText("插话");
            ChatMessageQueue queue = new ChatMessageQueue();
            queue.AddLast(first);
            queue.AddLast(second);
            queue.AddFirst(urgent);
            Assert(queue.Count == 3 && Object.ReferenceEquals(queue.First, urgent),
                "插话消息应进入队首，普通消息应保持队尾顺序");
            List<PendingChatRequest> items = new List<PendingChatRequest>(queue.Items);
            Assert(Object.ReferenceEquals(items[1], first) && Object.ReferenceEquals(items[2], second),
                "普通队列应保持先进先出");

            Assert(queue.Move(urgent, 1), "队首消息应允许下移");
            items = new List<PendingChatRequest>(queue.Items);
            Assert(Object.ReferenceEquals(items[0], first) && Object.ReferenceEquals(items[1], urgent),
                "下移后顺序应立即生效");
            Assert(queue.Move(second, -1), "后方消息应允许上移");
            items = new List<PendingChatRequest>(queue.Items);
            Assert(Object.ReferenceEquals(items[1], second) && Object.ReferenceEquals(items[2], urgent),
                "上移后顺序应立即生效");
            Assert(!queue.Move(first, -1), "队首不能继续上移");
            Assert(!queue.Move(urgent, 1), "队尾不能继续下移");
            Assert(!queue.Move(new PendingChatRequest(), 1), "不在队列中的消息不得移动");
            ExpectFailure(delegate { queue.Move(first, 0); }, "移动方向只能为 -1 或 1");

            Assert(Object.ReferenceEquals(queue.RemoveFirst(), first), "取出消息必须严格按当前队首");
            Assert(queue.Count == 2 && !queue.Contains(first), "取出后应更新数量和包含状态");
            queue.Clear();
            Assert(queue.Count == 0 && queue.RemoveFirst() == null, "空队列取出应安全返回 null");

            PendingChatRequest editable = new PendingChatRequest
            {
                Role = "你 · 排队",
                Files = new List<ChatFileAttachment>
                {
                    new ChatFileAttachment { FilePath = @"C:\data\notes.txt", Name = "notes.txt", SizeBytes = 12 }
                }
            };
            editable.UpdateText("原始问题");
            Assert(editable.Display.Contains("[文件 notes.txt]") && editable.Display.Contains("原始问题"),
                "队列显示文本应同时保留附件和原始问题");
            Assert(editable.Prompt.Contains(@"C:\data\notes.txt"), "附件路径应进入模型提示词");
            editable.UpdateText("修改后的问题");
            Assert(editable.Text == "修改后的问题" && editable.Display.Contains("修改后的问题"),
                "编辑后应更新原始文本和显示文本");
            Assert(editable.Prompt.Contains("修改后的问题") && !editable.Prompt.Contains("原始问题"),
                "编辑后模型提示词必须同步替换旧文本");
            Assert(editable.Role == "你 · 排队" && editable.Files.Count == 1,
                "编辑文本不得改变消息角色或附件");
            using (Bitmap reference = new Bitmap(8, 8))
                editable.Image = ChatImageAttachment.FromImage(reference);
            editable.Replication = true;
            editable.UpdateText("按图复刻");
            Assert(editable.Display.Contains("全方位复刻") && editable.Display.Contains("[图片 8×8]") &&
                !editable.Display.Contains(editable.Image.DataUrl), "会话显示文本应只记录复刻图片尺寸");
            Pass();
        }

        private static void TestLlmStreaming()
        {
            ServerSentEventParser parser = new ServerSentEventParser();
            Assert(parser.Push(": ping\n\n").Count == 0, "SSE 注释心跳不应产生数据事件");
            List<string> events = parser.Push("data: {\"ok\":true}\r");
            Assert(events.Count == 0, "SSE 未遇到空行时不应提前组包");
            events = parser.Push("\n\r\n");
            Assert(events.Count == 1 && events[0] == "{\"ok\":true}",
                "SSE CRLF 跨分片时应正确组包");
            Assert(parser.Push("data: [DONE]\n\n")[0] == "[DONE]", "SSE 应保留 DONE 标记");

            ServerSentEventParser multiline = new ServerSentEventParser();
            Assert(multiline.Push("data: first\ndata: second\n").Count == 0,
                "多行 data 在空行前不应完成");
            events = multiline.Finish();
            Assert(events.Count == 1 && events[0] == "first\nsecond",
                "流结束时应刷新多行 data 并按换行连接");

            OpenAiStreamAccumulator text = new OpenAiStreamAccumulator();
            Assert(text.AddChunk(JsonUtil.Object(
                "{\"choices\":[{\"delta\":{\"content\":\"你好\"}}]}")) == "你好",
                "首个文本 delta 应立即返回");
            Assert(text.AddChunk(JsonUtil.Object(
                "{\"choices\":[{\"delta\":{\"content\":\"，世界\"}}]}")) == "，世界",
                "后续文本 delta 应原样返回");
            Dictionary<string, object> textResponse = text.Complete();
            Dictionary<string, object> textMessage = JsonUtil.Child(JsonUtil.AsObject(
                JsonUtil.List(textResponse, "choices")[0]), "message");
            Assert(JsonUtil.String(textMessage, "content", "") == "你好，世界",
                "完整响应应聚合所有文本 delta");
            Assert(JsonUtil.List(textMessage, "tool_calls").Count == 0,
                "纯文本响应不应伪造工具调用");

            OpenAiStreamAccumulator tools = new OpenAiStreamAccumulator();
            string firstTool = "{\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0," +
                "\"id\":\"call_1\",\"function\":{\"name\":\"get_\"," +
                "\"arguments\":\"{\\\"layer\\\":\"}}]}}]}";
            string secondTool = "{\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0," +
                "\"function\":{\"name\":\"map_info\",\"arguments\":\"\\\"道路\\\"}\"}}]}}]}";
            Assert(tools.AddChunk(JsonUtil.Object(firstTool)) == "", "工具调用分片不应冒充可见文本");
            tools.AddChunk(JsonUtil.Object(secondTool));
            Dictionary<string, object> toolMessage = JsonUtil.Child(JsonUtil.AsObject(
                JsonUtil.List(tools.Complete(), "choices")[0]), "message");
            List<object> calls = JsonUtil.List(toolMessage, "tool_calls");
            Assert(calls.Count == 1, "同一 index 的工具调用分片应合并为一条");
            Dictionary<string, object> call = JsonUtil.AsObject(calls[0]);
            Dictionary<string, object> function = JsonUtil.Child(call, "function");
            Assert(JsonUtil.String(call, "id", "") == "call_1", "工具调用 ID 应保留");
            Assert(JsonUtil.String(function, "name", "") == "get_map_info",
                "工具名称碎片应按顺序重组");
            Assert(JsonUtil.String(function, "arguments", "") == "{\"layer\":\"道路\"}",
                "工具参数 JSON 碎片应按顺序重组");

            OpenAiStreamAccumulator error = new OpenAiStreamAccumulator();
            error.AddChunk(JsonUtil.Object("{\"error\":{\"message\":\"bad\"}}"));
            Assert(JsonUtil.Child(error.Complete(), "error") != null,
                "流式 API 错误应保留给现有错误处理");

            string sse = "data: {\"choices\":[{\"delta\":{\"content\":\"实时\"}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"content\":\"输出\"}}]}\n\n" +
                "data: [DONE]\n\n";
            CollectProgress<string> deltas = new CollectProgress<string>();
            Task<Dictionary<string, object>> readTask;
            using (OneByteStream stream = new OneByteStream(Encoding.UTF8.GetBytes(sse)))
            {
                readTask = LlmStreaming.ReadAsync(stream, deltas, CancellationToken.None);
                Assert(readTask.Wait(5000), "逐字节 SSE 读取应在 5 秒内完成");
            }
            Assert(deltas.Values.Count == 2 && deltas.Values[0] == "实时" && deltas.Values[1] == "输出",
                "中文 UTF-8 字符跨字节分片时仍应逐段上抛");
            Dictionary<string, object> readMessage = JsonUtil.Child(JsonUtil.AsObject(
                JsonUtil.List(readTask.Result, "choices")[0]), "message");
            Assert(JsonUtil.String(readMessage, "content", "") == "实时输出",
                "逐字节读取后的完整中文响应应正确");
            Pass();
        }

        private static void TestAnalysisToolSupport()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ArcMapAI-analysis-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string valid = Path.Combine(directory, "result.SHP");
                Assert(AnalysisToolSupport.ValidateOutputPath(valid) == Path.GetFullPath(valid),
                    "绝对 Shapefile 路径应规范化返回");
                Assert(!File.Exists(valid), "路径校验不得创建输出文件");
                ExpectFailure(delegate { AnalysisToolSupport.ValidateOutputPath("result.shp"); },
                    "相对输出路径必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ValidateOutputPath(@"\result.shp"); },
                    "缺少盘符的根相对路径必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ValidateOutputPath(Path.Combine(directory, "result.txt")); },
                    "非 Shapefile 输出必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ValidateOutputPath(Path.Combine(directory, "missing", "result.shp")); },
                    "不存在的父目录必须拒绝");

                string conflict = Path.Combine(directory, "occupied.cpg");
                File.WriteAllText(conflict, "UTF-8");
                ExpectFailure(delegate { AnalysisToolSupport.ValidateOutputPath(Path.Combine(directory, "occupied.shp")); },
                    "任意同基础名 sidecar 都必须阻止覆盖");
                Assert(File.ReadAllText(conflict) == "UTF-8", "拒绝覆盖后原 sidecar 不得变化");

                AnalysisBufferResolution projected = AnalysisToolSupport.ResolveBuffer(
                    2, "kilometers", AnalysisSpatialReferenceKind.Projected);
                Assert(projected.DistanceText == "2000 Meters" && projected.Method == "PLANAR",
                    "投影坐标系千米应换算为米并使用 PLANAR");
                AnalysisBufferResolution geographic = AnalysisToolSupport.ResolveBuffer(
                    1000, "feet", AnalysisSpatialReferenceKind.Geographic);
                Assert(geographic.DistanceText == "304.8 Meters" && geographic.Method == "GEODESIC",
                    "地理坐标系英尺应换算为米并使用 GEODESIC");
                AnalysisBufferResolution unknown = AnalysisToolSupport.ResolveBuffer(
                    0.005, "map-units", AnalysisSpatialReferenceKind.Unknown);
                Assert(unknown.DistanceText == "0.005" && unknown.Method == "PLANAR" &&
                    unknown.Warning.Contains("未知"), "未知坐标系 map-units 应保留数值并警告");
                AnalysisBufferResolution degrees = AnalysisToolSupport.ResolveBuffer(
                    0.005, "map-units", AnalysisSpatialReferenceKind.Geographic);
                Assert(degrees.Warning.Contains("度"), "地理坐标系 map-units 应提示按度解释");
                ExpectFailure(delegate { AnalysisToolSupport.ResolveBuffer(1, "meters", AnalysisSpatialReferenceKind.Unknown); },
                    "未知坐标系必须在 GP 前拒绝米制距离");
                ExpectFailure(delegate { AnalysisToolSupport.ResolveBuffer(1, "miles", AnalysisSpatialReferenceKind.Projected); },
                    "未知距离单位必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ResolveBuffer(0, "meters", AnalysisSpatialReferenceKind.Projected); },
                    "零距离必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ResolveBuffer(-1, "meters", AnalysisSpatialReferenceKind.Projected); },
                    "负距离必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ResolveBuffer(Double.NaN, "meters", AnalysisSpatialReferenceKind.Projected); },
                    "NaN 距离必须拒绝");
                ExpectFailure(delegate { AnalysisToolSupport.ResolveBuffer(Double.PositiveInfinity, "meters", AnalysisSpatialReferenceKind.Projected); },
                    "无限距离必须拒绝");
                Pass();
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        private static void TestAnalysisOutputGuards()
        {
            string directory = Path.Combine(Path.GetTempPath(),
                "ArcMapAI-guards-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string outputPath = Path.Combine(directory, "输出 结果.shp");
                // Chinese and spaces in the path must be accepted.
                string validated = AnalysisToolSupport.ValidateOutputPath(outputPath);
                Assert(validated == Path.GetFullPath(outputPath),
                    "中文与空格路径必须被接受并规范化为绝对路径");

                List<string> empty = AnalysisToolSupport.SnapshotOutputFiles(outputPath);
                Assert(empty.Count == 0, "执行前不应存在同基础名文件");

                // A directory that already occupies the output path must be
                // rejected before Geoprocessor runs.
                string directoryAsOutput = Path.Combine(directory, "已存在目录.shp");
                Directory.CreateDirectory(directoryAsOutput);
                ExpectFailure(delegate { AnalysisToolSupport.ValidateOutputPath(directoryAsOutput); },
                    "output_path 指向已存在目录时必须拒绝");

                File.WriteAllText(Path.Combine(directory, "输出 结果.shp"), "partial");
                File.WriteAllText(Path.Combine(directory, "输出 结果.dbf"), "partial");
                File.WriteAllText(Path.Combine(directory, "输出 结果.shx"), "partial");
                File.WriteAllText(Path.Combine(directory, "其他.shp"), "unrelated");

                List<string> created = AnalysisToolSupport.PlanCleanup(outputPath, empty);
                Assert(created.Count == 3, "本次产生的 3 个 sidecar 必须被识别为待清理");
                foreach (string file in created)
                    Assert(!file.EndsWith("其他.shp", StringComparison.Ordinal),
                        "无关文件绝不能进入清理清单");

                List<string> removed = AnalysisToolSupport.CleanupCreatedOutputFiles(outputPath, empty);
                Assert(removed.Count == 3, "本次产生的文件必须被清理");
                Assert(AnalysisToolSupport.SnapshotOutputFiles(outputPath).Count == 0,
                    "清理后不应残留同基础名文件");
                Assert(File.Exists(Path.Combine(directory, "其他.shp")),
                    "无关文件必须保留");

                // A pre-existing file must never be deleted by cleanup.
                string protectedPath = Path.Combine(directory, "受保护.shp");
                File.WriteAllText(protectedPath, "keep");
                List<string> before = AnalysisToolSupport.SnapshotOutputFiles(protectedPath);
                List<string> nothing = AnalysisToolSupport.CleanupCreatedOutputFiles(protectedPath, before);
                Assert(nothing.Count == 0 && File.Exists(protectedPath),
                    "执行前已存在的文件绝不能被清理");

                // Failure classification must be explicit, never a silent guess.
                Assert(AnalysisToolSupport.ClassifyGeoProcessorFailure("").Length == 0,
                    "空消息不得伪造分类");
                Assert(AnalysisToolSupport.ClassifyGeoProcessorFailure("ERROR 000824: The tool is not licensed")
                    .Contains("许可"), "许可不足必须被明确分类");
                Assert(AnalysisToolSupport.ClassifyGeoProcessorFailure("Access denied")
                    .Contains("不可写"), "目录不可写必须被明确分类");
                Assert(AnalysisToolSupport.ClassifyGeoProcessorFailure("磁盘已满")
                    .Contains("空间不足"), "磁盘空间不足必须被明确分类");
                Assert(AnalysisToolSupport.ClassifyGeoProcessorFailure("some unrelated failure").Length == 0,
                    "未知失败不得伪造分类");

                // The new tool and dry-run switches must exist in the catalog.
                List<Dictionary<string, object>> tools = ToolCatalog.CreateOpenAiTools();
                bool hasIntersect = false;
                bool bufferHasDryRun = false;
                foreach (Dictionary<string, object> tool in tools)
                {
                    Dictionary<string, object> function = (Dictionary<string, object>)tool["function"];
                    string name = Convert.ToString(function["name"]);
                    if (name == "intersect_layers")
                        hasIntersect = true;
                    if (name == "buffer_features")
                    {
                        Dictionary<string, object> parameters =
                            (Dictionary<string, object>)function["parameters"];
                        Dictionary<string, object> properties =
                            (Dictionary<string, object>)parameters["properties"];
                        bufferHasDryRun = properties.ContainsKey("dry_run");
                    }
                }
                Assert(hasIntersect, "工具目录应包含 intersect_layers");
                Assert(bufferHasDryRun, "buffer_features 应暴露 dry_run 预检参数");
                Pass();
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        private static void TestSpatialAnalysisSupport()
        {
            // Spatial relation and selection method names must be normalized and
            // anything else must fail loudly instead of defaulting silently.
            Assert(SpatialAnalysisSupport.NormalizeRelation("") == "intersects",
                "空空间关系应默认为 intersects");
            Assert(SpatialAnalysisSupport.NormalizeRelation(" WITHIN ") == "within",
                "空间关系应忽略大小写与空白");
            Assert(SpatialAnalysisSupport.NormalizeRelation("contains") == "contains",
                "contains 必须被识别");
            Assert(SpatialAnalysisSupport.NormalizeRelation("touches") == "touches",
                "touches 必须被识别");
            ExpectFailure(delegate { SpatialAnalysisSupport.NormalizeRelation("crosses"); },
                "未知空间关系必须拒绝");
            Assert(SpatialAnalysisSupport.NormalizeSelectionMethod("") == "new",
                "空选择方式应默认为 new");
            Assert(SpatialAnalysisSupport.NormalizeSelectionMethod("ADD") == "add",
                "选择方式应忽略大小写");
            ExpectFailure(delegate { SpatialAnalysisSupport.NormalizeSelectionMethod("xor"); },
                "未知选择方式必须拒绝");

            // Scan limit must stay bounded and positive.
            Assert(SpatialAnalysisSupport.ResolveScanLimit(null) ==
                SpatialAnalysisSupport.DefaultScanLimit, "缺省扫描上限应为默认值");
            Assert(SpatialAnalysisSupport.ResolveScanLimit(500) == 500, "显式扫描上限必须生效");
            ExpectFailure(delegate { SpatialAnalysisSupport.ResolveScanLimit(0L); },
                "非正扫描上限必须拒绝");
            ExpectFailure(delegate { SpatialAnalysisSupport.ResolveScanLimit(
                SpatialAnalysisSupport.MaximumScanLimit + 1); },
                "超过上限的扫描数必须拒绝");

            // Only real numeric ArcObjects field types may be aggregated.
            Assert(SpatialAnalysisSupport.IsNumericFieldType("esriFieldTypeDouble"),
                "Double 字段应可统计");
            Assert(SpatialAnalysisSupport.IsNumericFieldType("esriFieldTypeSmallInteger"),
                "SmallInteger 字段应可统计");
            Assert(!SpatialAnalysisSupport.IsNumericFieldType("esriFieldTypeString"),
                "字符串字段不得统计");
            Assert(!SpatialAnalysisSupport.IsNumericFieldType("esriFieldTypeDate"),
                "日期字段不得统计");
            Assert(!SpatialAnalysisSupport.IsNumericFieldType(""),
                "未知字段类型不得统计");

            // Bounded statistics: values, nulls, truncation and NaN handling.
            FieldStatisticsAccumulator accumulator = new FieldStatisticsAccumulator(3);
            Assert(accumulator.Add(1.0) && accumulator.Add(2.0) && accumulator.Add(3.0),
                "上限内的数值必须全部接受");
            Assert(!accumulator.Add(4.0), "超过上限的数值必须被拒绝并标记截断");
            Dictionary<string, object> stats = accumulator.ToDictionary();
            Assert(Convert.ToInt64(stats["scanned"]) == 3, "扫描数必须如实记录");
            Assert(Convert.ToInt64(stats["value_count"]) == 3, "有效值数必须如实记录");
            Assert(Convert.ToBoolean(stats["truncated"]), "截断必须如实标记");
            Assert(Convert.ToDouble(stats["min"]) == 1.0 && Convert.ToDouble(stats["max"]) == 3.0,
                "最小最大值必须正确");
            Assert(Convert.ToDouble(stats["sum"]) == 6.0, "总和必须正确");
            Assert(Math.Abs(Convert.ToDouble(stats["mean"]) - 2.0) < 0.000001, "均值必须正确");
            Assert(Math.Abs(Convert.ToDouble(stats["standard_deviation"]) -
                Math.Sqrt(2.0 / 3.0)) < 0.000001, "标准差必须按总体公式计算");

            FieldStatisticsAccumulator withNulls = new FieldStatisticsAccumulator(10);
            withNulls.AddNull();
            withNulls.Add(5.0);
            withNulls.AddNull();
            Dictionary<string, object> nullStats = withNulls.ToDictionary();
            Assert(Convert.ToInt64(nullStats["null_count"]) == 2, "空值数必须如实记录");
            Assert(Convert.ToInt64(nullStats["value_count"]) == 1, "空值不得计入有效值");
            Assert(!Convert.ToBoolean(nullStats["truncated"]), "未超限不得标记截断");

            FieldStatisticsAccumulator empty = new FieldStatisticsAccumulator(10);
            Dictionary<string, object> emptyStats = empty.ToDictionary();
            Assert(!emptyStats.ContainsKey("min"), "空统计不得伪造最小值");
            ExpectFailure(delegate { new FieldStatisticsAccumulator(0); },
                "非正扫描上限必须拒绝");
            ExpectFailure(delegate { new FieldStatisticsAccumulator(5).Add(Double.NaN); },
                "NaN 必须拒绝而不是计入统计");

            // Extent area and density must reject degenerate input.
            Assert(Math.Abs(SpatialAnalysisSupport.EnvelopeArea(0, 0, 2, 3) - 6.0) < 0.000001,
                "范围面积必须为宽乘高");
            Assert(Math.Abs(SpatialAnalysisSupport.Density(12, 6.0) - 2.0) < 0.000001,
                "密度必须为数量除以面积");
            ExpectFailure(delegate { SpatialAnalysisSupport.EnvelopeArea(2, 0, 0, 3); },
                "xmax 小于 xmin 必须拒绝");
            ExpectFailure(delegate { SpatialAnalysisSupport.EnvelopeArea(0, 3, 2, 0); },
                "ymax 小于 ymin 必须拒绝");
            ExpectFailure(delegate { SpatialAnalysisSupport.Density(1, 0); },
                "面积为零必须拒绝");

            // The four new tools must be present in the catalog.
            List<Dictionary<string, object>> tools = ToolCatalog.CreateOpenAiTools();
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Dictionary<string, object> tool in tools)
            {
                Dictionary<string, object> function = (Dictionary<string, object>)tool["function"];
                names.Add(Convert.ToString(function["name"]));
            }
            Assert(names.Contains("select_by_location"), "工具目录应包含 select_by_location");
            Assert(names.Contains("get_layer_statistics"), "工具目录应包含 get_layer_statistics");
            Assert(names.Contains("set_definition_query"), "工具目录应包含 set_definition_query");
            Assert(names.Contains("get_layer_extent_features"), "工具目录应包含 get_layer_extent_features");
            Pass();
        }

        private static void TestCommandSuggestionLayout()
        {
            Rectangle normal = CommandSuggestionLayout.Calculate(
                new Size(630, 1259), 1070, 21, 17, 233, 14);
            Assert(normal.Width == 614, "候选框应保留面板左右边距");
            Assert(normal.Right <= 630, "候选框不能越出面板右边界");
            Assert(normal.Height == 233, "正常面板应保留用户设置的候选框高度");
            Assert(normal.Bottom == 1066, "候选框应紧贴输入框上方");

            Rectangle narrow = CommandSuggestionLayout.Calculate(
                new Size(160, 1259), 1070, 21, 17, 233, 14);
            Assert(narrow.IsEmpty, "Pin 切换出现窄宿主时应暂时收起候选框");

            Rectangle minimum = CommandSuggestionLayout.Calculate(
                new Size(236, 500), 300, 21, 17, 233, 14);
            Assert(minimum.Width == 220 && minimum.Right == 228, "最小宽度候选框不能越界");
            Assert(minimum.Bottom == 296, "最小宽度不应改变候选框位置");

            Rectangle shortHost = CommandSuggestionLayout.Calculate(
                new Size(630, 300), 100, 21, 17, 442, 14);
            Assert(shortHost.Height == 74, "临时缩小高度时应限制候选框高度");
            Assert(CommandSuggestionLayout.Calculate(
                new Size(630, 1259), 1070, 21, 17, 233, 14) == normal,
                "相同宿主尺寸重复布局应保持稳定");
            Pass();
        }

        private static void TestConversationMemory()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ArcMapAI-memory-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "current.json");
            try
            {
                ConversationMemory memory = ConversationMemory.LoadFrom(path);
                Assert(memory.Count == 0, "新会话记忆应为空");
                Assert(memory.AppendExchange("查看当前图层", "当前共有 7 个图层。"), "会话记忆应保存成功");
                Assert(memory.AppendExchange("给道路换色", "道路已改为蓝色。"), "第二会话记忆应保存成功");
                Assert(memory.Count == 4, "两轮对话应保存四条消息");

                ConversationMemory reloaded = ConversationMemory.LoadFrom(path);
                Assert(reloaded.Count == 4, "会话记忆应能跨实例恢复");
                Assert(reloaded.Turns[0].Role == "user" && reloaded.Turns[1].Role == "assistant",
                    "恢复后的会话角色顺序错误");
                List<ChatMemoryTurn> model = reloaded.ForModel();
                Assert(model.Count == 4 && model[0].Text == "查看当前图层", "模型上下文恢复错误");
                for (int index = 0; index < 55; index++)
                    reloaded.AppendExchange("问题" + index, "回答" + index);
                Assert(reloaded.Count <= ConversationMemory.MaximumTurns, "会话记忆条数未受限");
                Assert(reloaded.Count % 2 == 0 && reloaded.Turns[0].Role == "user",
                    "截断后必须保持完整问答对");

                string large = new string('图', 24000);
                ConversationMemory limited = ConversationMemory.LoadFrom(Path.Combine(directory, "limited.json"));
                limited.AppendExchange(large, large);
                limited.AppendExchange(large, large);
                limited.AppendExchange(large, large);
                Assert(limited.ForModel().Count > 0, "超长问答也必须保留最近一轮记忆");
                Assert(limited.ForModel().Count <= ConversationMemory.ModelTurnLimit,
                    "模型记忆轮数未受限");
                List<ChatMemoryTurn> recent = limited.ForModel();
                int characters = 0;
                foreach (ChatMemoryTurn turn in recent) characters += turn.Text.Length;
                Assert(characters <= ConversationMemory.ModelCharacterLimit + 64,
                    "模型记忆字符数未受限");

                string sessionsDirectory = directory + "-sessions";
                ConversationStore store = ConversationStore.LoadFrom(sessionsDirectory);
                ConversationMemory firstSession = store.Current;
                Assert(firstSession.AppendExchange("第一段会话", "第一段回答"), "首会话保存失败");
                string firstPath = firstSession.FilePath;
                ConversationMemory secondSession = store.StartNew();
                Assert(secondSession.FilePath != firstPath, "新会话必须使用独立文件");
                Assert(secondSession.AppendExchange("第二段会话", "第二段回答"), "新会话保存失败");
                File.SetLastWriteTimeUtc(secondSession.FilePath, DateTime.UtcNow.AddSeconds(1));

                List<ConversationSessionInfo> history = store.ListSessions();
                Assert(history.Count == 2, "新开会话不能覆盖旧会话，历史应有两条");
                ConversationStore reopenedStore = ConversationStore.LoadFrom(sessionsDirectory);
                Assert(reopenedStore.Current.Title == "第二段会话", "重启后应恢复最近会话");
                Assert(reopenedStore.Open(firstPath), "应能重新打开旧会话");
                Assert(reopenedStore.Current.Turns[0].Text == "第一段会话", "旧会话内容恢复错误");
                try { Directory.Delete(sessionsDirectory, true); } catch { }

                File.WriteAllText(path, "{not valid json");
                ConversationMemory corrupt = ConversationMemory.LoadFrom(path);
                Assert(corrupt.Count == 0 && !String.IsNullOrEmpty(corrupt.LastError),
                    "损坏的会话文件应安全回退并记录错误");
                Assert(Directory.GetFiles(directory, "current.json.corrupt-*").Length == 1,
                    "损坏的会话文件应留备份");
                Pass();
            }
            finally
            {
                try { if (Directory.Exists(directory)) Directory.Delete(directory, true); } catch { }
            }
        }

        private static void TestColorParsing()
        {
            Assert(CartographyMath.ParseHexRgb("#2166AC") == 0x2166AC, "#RRGGBB 解析错误");
            Assert(CartographyMath.ParseHexRgb("#abc") == 0xAABBCC, "#RGB 解析错误");
            Assert(CartographyMath.ParseHexRgb("4E79A7") == 0x4E79A7, "无 # 颜色解析错误");
            ExpectFailure(delegate { CartographyMath.ParseHexRgb("red"); }, "非法颜色应抛错");
            ExpectFailure(delegate { CartographyMath.ParseHexRgb("#12345"); }, "短颜色应抛错");
            Pass();
        }

        private static void TestClassificationBreaks()
        {
            double[] values = { 1, 3, 5, 7, 9 };
            double[] equal = CartographyMath.EqualIntervalBreaks(values, 4);
            Assert(equal.Length == 5, "等间距分级数量错误");
            AssertClose(equal[0], 1, "等间距最小值");
            AssertClose(equal[4], 9, "等间距最大值");
            AssertClose(equal[1], 3, "等间距第一断点");

            double[] ten = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
            double[] quantile = CartographyMath.QuantileBreaks(ten, 4);
            Assert(quantile.Length == 5, "分位数分级数量错误");
            AssertClose(quantile[0], 1, "分位数最小值");
            AssertClose(quantile[1], 3, "分位数第一断点");
            AssertClose(quantile[2], 6, "分位数第二断点");
            AssertClose(quantile[3], 8, "分位数第三断点");
            AssertClose(quantile[4], 10, "分位数最大值");
            for (int i = 1; i < quantile.Length; i++)
                Assert(quantile[i] > quantile[i - 1], "分位断点必须递增");
            double[] tiedQuantile = CartographyMath.QuantileBreaks(new[] { 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 }, 2);
            Assert(tiedQuantile.Length == 3, "并列中位数仍应保留两个有效分级");
            AssertClose(tiedQuantile[0], 0, "并列分位数最小值");
            AssertClose(tiedQuantile[1], 0.5, "并列分位数应回退到相邻不同值中点");
            AssertClose(tiedQuantile[2], 1, "并列分位数最大值");

            ExpectFailure(delegate { CartographyMath.EqualIntervalBreaks(new[] { 2.0, 2.0 }, 3); }, "相同值应抛错");
            ExpectFailure(delegate { CartographyMath.QuantileBreaks(new[] { 1.0 }, 3); }, "单值应抛错");
            Pass();
        }

        private static void TestThinkingRequest()
        {
            string qwen = "https://token-plan.maas.qianwenaiapi.com/compatible-mode/v1/chat/completions";
            Dictionary<string, object> payload = new Dictionary<string, object>();
            ThinkingRequest.Apply(payload, qwen, ThinkingRequest.ModeOn, ThinkingRequest.EffortHigh);
            Assert(Convert.ToBoolean(payload["enable_thinking"]), "Qwen 开启思考参数错误");
            Assert(Convert.ToInt32(payload["thinking_budget"]) == 16384, "Qwen 高强度预算错误");
            Assert(!payload.ContainsKey("reasoning_effort"), "Qwen 不应发送 reasoning_effort");

            payload.Clear();
            ThinkingRequest.Apply(payload, qwen, ThinkingRequest.ModeOff, ThinkingRequest.EffortLow);
            Assert(!Convert.ToBoolean(payload["enable_thinking"]), "Qwen 关闭思考参数错误");
            Assert(!payload.ContainsKey("thinking_budget"), "关闭思考不应发送 budget");

            payload.Clear();
            ThinkingRequest.Apply(payload, qwen, ThinkingRequest.ModeAuto, ThinkingRequest.EffortHigh);
            Assert(payload.Count == 0, "自动模式不应附加任何思考参数");

            payload.Clear();
            ThinkingRequest.Apply(payload, "https://api.openai.com/v1/chat/completions",
                ThinkingRequest.ModeOn, ThinkingRequest.EffortMedium);
            Assert(Convert.ToString(payload["reasoning_effort"]) == "medium", "OpenAI reasoning_effort 错误");

            payload.Clear();
            ThinkingRequest.Apply(payload, "https://api.openai.com/v1/chat/completions",
                ThinkingRequest.ModeOff, ThinkingRequest.EffortHigh);
            Assert(payload.Count == 0, "OpenAI 不支持显式关闭时不应附加参数");

            payload.Clear();
            ThinkingRequest.Apply(payload, "https://open.bigmodel.cn/api/paas/v4/chat/completions",
                ThinkingRequest.ModeOn, ThinkingRequest.EffortMedium);
            Dictionary<string, object> thinking = payload["thinking"] as Dictionary<string, object>;
            Assert(thinking != null && Convert.ToString(thinking["type"]) == "enabled", "thinking 对象协议错误");

            Assert(ThinkingRequest.NormalizeMode("bad") == ThinkingRequest.ModeAuto, "非法思考模式应回退 auto");
            Assert(ThinkingRequest.NormalizeEffort("bad") == ThinkingRequest.EffortHigh, "非法强度应回退 high");
            Assert(ThinkingRequest.NormalizeEffort(ThinkingRequest.EffortMedium) == ThinkingRequest.EffortMedium, "中等强度应保留");
            Pass();
        }

        private static void TestModelProfileDefaults()
        {
            ModelProfile profile = new ModelProfile();
            Assert(profile.ThinkingMode == ThinkingRequest.ModeAuto, "新模型思考模式默认应为 auto");
            Assert(profile.ReasoningEffort == ThinkingRequest.EffortHigh, "新模型思考强度默认应为 high");
            Pass();
        }

        private static void TestGuidelines()
        {
            Dictionary<string, object> snapshot = CartographyGuidelines.Snapshot() as Dictionary<string, object>;
            Assert(snapshot != null, "制图准则必须返回对象");
            Assert(Convert.ToString(snapshot["version"]) == "1.0", "制图准则版本错误");
            Assert(snapshot.ContainsKey("color_rules"), "缺少配色规则");
            Assert(snapshot.ContainsKey("classification_rules"), "缺少分级规则");
            Assert(snapshot.ContainsKey("checklist"), "缺少检查表");
            string json = JsonUtil.Serialize(snapshot);
            Assert(json.Contains("ColorBrewer") && json.Contains("USGS"), "准则来源未序列化");
            Pass();
        }

        private static void TestJsonRoundTrip()
        {
            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "layer", "测试图层" },
                { "enabled", true },
                { "count", 3 }
            };
            string json = JsonUtil.Serialize(payload);
            Dictionary<string, object> parsed = JsonUtil.Object(json);
            Assert(JsonUtil.String(parsed, "layer", "") == "测试图层", "中文字段 JSON 往返错误");
            Assert(JsonUtil.Bool(parsed, "enabled", false), "布尔字段 JSON 往返错误");
            Assert(JsonUtil.Int(parsed, "count", 0) == 3, "整数字段 JSON 往返错误");
            Pass();
        }

        private static void TestMapImageAnalysis()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ArcMapAI-image-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string referencePath = Path.Combine(directory, "reference.png");
                string candidatePath = Path.Combine(directory, "candidate.png");
                using (Bitmap reference = new Bitmap(64, 64, PixelFormat.Format24bppRgb))
                {
                    using (Graphics graphics = Graphics.FromImage(reference))
                    {
                        graphics.Clear(Color.White);
                        graphics.FillRectangle(Brushes.Red, 0, 0, 32, 32);
                        graphics.FillRectangle(Brushes.Blue, 32, 32, 32, 32);
                    }
                    reference.Save(referencePath, ImageFormat.Png);
                    using (Bitmap candidate = new Bitmap(reference))
                    {
                        candidate.Save(candidatePath, ImageFormat.Png);
                        Dictionary<string, object> identical = (Dictionary<string, object>)MapImageAnalysis.Compare(
                            new Dictionary<string, object>
                            {
                                { "reference_path", referencePath }, { "candidate_path", candidatePath }
                            });
                        Assert(Convert.ToBoolean(identical["identical"]) &&
                            Convert.ToDouble(identical["similarity_percent"]) == 100.0 &&
                            Convert.ToInt32(identical["changed_cell_count"]) == 0,
                            "相同照片必须零差异且相似度为 100%");

                        using (Graphics graphics = Graphics.FromImage(candidate))
                            graphics.FillRectangle(Brushes.Green, 0, 0, 8, 8);
                        candidate.Save(candidatePath, ImageFormat.Png);
                    }
                }
                Dictionary<string, object> changed = (Dictionary<string, object>)MapImageAnalysis.Compare(
                    new Dictionary<string, object>
                    {
                        { "reference_path", referencePath }, { "candidate_path", candidatePath }
                    });
                Assert(Convert.ToInt32(changed["changed_cell_count"]) == 1 &&
                    Convert.ToInt32(changed["returned_region_count"]) == 1,
                    "单个 8×8 网格变化必须被精确定位");
                List<object> regions = (List<object>)changed["regions"];
                Dictionary<string, object> region = (Dictionary<string, object>)regions[0];
                Assert(Convert.ToInt32(region["row"]) == 0 && Convert.ToInt32(region["column"]) == 0,
                    "变化区域应定位到第 0 行第 0 列");
                Assert(Convert.ToDouble(changed["changed_cell_percentage"]) == 1.56,
                    "1/64 网格变化比例应四舍五入为 1.56%");

                Dictionary<string, object> crop = new Dictionary<string, object>
                {
                    { "x", 0.5 }, { "y", 0.0 }, { "width", 0.5 }, { "height", 1.0 }
                };
                Dictionary<string, object> cropped = (Dictionary<string, object>)MapImageAnalysis.Compare(
                    new Dictionary<string, object>
                    {
                        { "reference_path", referencePath }, { "candidate_path", candidatePath },
                        { "reference_crop", crop }, { "candidate_crop", crop }
                    });
                Assert(Convert.ToBoolean(cropped["pixel_identical_after_normalization"]),
                    "归一化裁剪应排除地图区域外的已知干扰");

                Dictionary<string, object> inspection = (Dictionary<string, object>)MapImageAnalysis.Inspect(
                    new Dictionary<string, object> { { "path", referencePath } });
                Assert(Convert.ToInt32(inspection["width"]) == 64 &&
                    Convert.ToInt32(inspection["height"]) == 64, "照片尺寸读取错误");
                string inspectionJson = JsonUtil.Serialize(inspection);
                Assert(inspectionJson.Contains("#F80808") && inspectionJson.Contains("#0808F8"),
                    "主色分析应包含量化后的红色和蓝色");
                Assert(inspectionJson.Contains("has_content") && inspectionJson.Contains("bounds_normalized"),
                    "照片分析必须返回内容边界");
                ChatImageAttachment attachment = ChatImageAttachment.FromFile(referencePath);
                Assert(attachment != null && attachment.SourcePath == Path.GetFullPath(referencePath),
                    "本地照片附件必须保留源路径供结构化分析");

                string solidReference = Path.Combine(directory, "solid-reference.png");
                string solidCandidate = Path.Combine(directory, "solid-candidate.png");
                using (Bitmap bitmap = new Bitmap(64, 64))
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Red);
                    bitmap.Save(solidReference, ImageFormat.Png);
                }
                using (Bitmap bitmap = new Bitmap(32, 32))
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Red);
                    bitmap.Save(solidCandidate, ImageFormat.Png);
                }
                Dictionary<string, object> resized = (Dictionary<string, object>)MapImageAnalysis.Compare(
                    new Dictionary<string, object>
                    {
                        { "reference_path", solidReference }, { "candidate_path", solidCandidate }
                    });
                Assert(Convert.ToDouble(resized["similarity_percent"]) > 99.9,
                    "相同颜色不同尺寸归一化后相似度应高于 99.9%");
                ExpectFailure(delegate
                {
                    MapImageAnalysis.Inspect(new Dictionary<string, object>
                    {
                        { "path", referencePath },
                        { "crop", new Dictionary<string, object>
                            {
                                { "x", 0.8 }, { "y", 0.0 }, { "width", 0.5 }, { "height", 1.0 }
                            }
                        }
                    });
                }, "裁剪区越界必须拒绝");
                Pass();
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        private static void TestImageAttachment()
        {
            using (Bitmap source = new Bitmap(2000, 1000, PixelFormat.Format24bppRgb))
            {
                using (Graphics graphics = Graphics.FromImage(source))
                    graphics.Clear(Color.FromArgb(30, 100, 180));
                ChatImageAttachment attachment = ChatImageAttachment.FromImage(source);
                Assert(attachment != null, "图片转换失败");
                Assert(attachment.Width == 1600 && attachment.Height == 800, "图片应缩放到最长边 1600");
                Assert(attachment.DataUrl.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal), "图片 MIME 前缀错误");
                Assert(attachment.JpegBytes.Length > 100, "JPEG 输出为空");
                Assert(attachment.JpegBytes[0] == 0xFF && attachment.JpegBytes[1] == 0xD8, "JPEG 文件头错误");
            }
            Pass();
        }

        private static void TestReferenceClassifyRasterApplyPlan()
        {
            Dictionary<string, object> renderer = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "classify-color-ramp" },
                { "band_index", 0 },
                { "band_count", 1 },
                { "class_count", 3 },
                { "sort_classes_ascending", true },
                { "symbols", new List<object>
                    {
                        new Dictionary<string, object> { { "color", "#9F1C6A" }, { "break_value", 956.9460077 }, { "label", "946.37 - 956.95" } },
                        new Dictionary<string, object> { { "color", "#B84880" }, { "break_value", 980.5349747 }, { "label", "956.95 - 980.53" } },
                        new Dictionary<string, object> { { "color", "#656F30" }, { "break_value", 1153.7918701 }, { "label", "980.53 - 1153.79" } }
                    }
                }
            };
            ReferenceStyleApplyPlan plan = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "dem" },
                            { "renderer", renderer }
                        }
                    }
                });
            Assert(plan.RasterRendererKind == "classify-color-ramp", "分级色带类型必须原样传递");
            Assert(plan.ClassBreaks.Count == 3 && plan.ClassColors.Count == 3 && plan.ClassLabels.Count == 3,
                "分级断点、颜色与标签数量必须等于分级数");
            AssertClose(plan.ClassBreaks[0], 956.9460077, "第一级断点必须原样传递");
            Assert(plan.ClassColors[0] == "#9F1C6A" && plan.ClassLabels[2] == "980.53 - 1153.79",
                "颜色与标签必须原样传递");
            Assert(plan.HasSortClassesAscending && plan.SortClassesAscending, "排序标志必须原样传递");
            Assert(plan.Steps.Count == 1 && plan.Steps[0].Status == "pending",
                "完整可读的分级色带必须计划为 pending 写入");

            Dictionary<string, object> missingColor = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "classify-color-ramp" },
                { "class_count", 2 },
                { "symbols", new List<object>
                    {
                        new Dictionary<string, object> { { "color", "#9F1C6A" }, { "break_value", 10.0 } },
                        new Dictionary<string, object> { { "break_value", 20.0 } }
                    }
                }
            };
            ReferenceStyleApplyPlan blocked = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "dem" },
                            { "renderer", missingColor }
                        }
                    }
                });
            Assert(blocked.Steps[0].Status == "unsupported", "缺少颜色的分级必须标 unsupported");

            Dictionary<string, object> notAscending = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "classify-color-ramp" },
                { "class_count", 2 },
                { "symbols", new List<object>
                    {
                        new Dictionary<string, object> { { "color", "#9F1C6A" }, { "break_value", 20.0 } },
                        new Dictionary<string, object> { { "color", "#656F30" }, { "break_value", 10.0 } }
                    }
                }
            };
            ReferenceStyleApplyPlan descending = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "dem" },
                            { "renderer", notAscending }
                        }
                    }
                });
            Assert(descending.Steps[0].Status == "unsupported", "断点非严格递增必须标 unsupported");

            Dictionary<string, object> countMismatch = new Dictionary<string, object>
            {
                { "renderer_type", "raster" },
                { "raster_renderer_kind", "classify-color-ramp" },
                { "class_count", 3 },
                { "symbols", new List<object>
                    {
                        new Dictionary<string, object> { { "color", "#9F1C6A" }, { "break_value", 10.0 } },
                        new Dictionary<string, object> { { "color", "#656F30" }, { "break_value", 20.0 } }
                    }
                }
            };
            ReferenceStyleApplyPlan mismatch = ReferenceStyleApplyPlan.Parse(
                new Dictionary<string, object>
                {
                    { "layer_style", new Dictionary<string, object>
                        {
                            { "name", "dem" },
                            { "renderer", countMismatch }
                        }
                    }
                });
            Assert(mismatch.Steps[0].Status == "unsupported",
                "符号数量与 class_count 不一致必须标 unsupported");
            Pass();
        }

        private static void TestTerrainProfiles()
        {
            TerrainRecipe valley = TerrainRecipe.Create("auto", "id", 486, 327, 946.371643, 1153.79187);
            TerrainRecipe province = TerrainRecipe.Create("auto", "elevation", 11540, 10980, -125, 3814);
            Assert(valley.Profile == "valley" && valley.LabelField == "Id" && valley.CyanInterval == 75 &&
                valley.SecondaryInterval == 15, "山谷样式应使用两套等高距并支持线编号");
            Assert(province.Profile == "province" && province.LabelField == "Contour" && province.CyanInterval == 400 &&
                province.SecondaryInterval == 1000, "省域样式及高程标注字段不正确");
            Assert(province.Breaks[1] > 92 && province.Breaks[1] < 93 && province.Labels[0] == "-125 - 92",
                "整数分级的上界应包含在前一级");
            Assert(valley.Breaks[0] == 946.371643 && valley.Labels[19].EndsWith("1,153.79187"),
                "分级应覆盖数据的完整统计范围");
            foreach (TerrainRecipe recipe in new[] { valley, province })
            {
                Assert(recipe.ReferenceRange && recipe.Colors.Length == 20 && recipe.Labels.Length == 20 &&
                    recipe.Breaks.Length == 20, "两套样式都必须是 20 级");
                for (int i = 1; i < 20; i++)
                    Assert(recipe.Breaks[i] > recipe.Breaks[i - 1], "断点必须递增");
            }
            TerrainRecipe scaled = TerrainRecipe.Create("valley", "none", 800, 500, -10, 190);
            Assert(!scaled.ReferenceRange && scaled.Breaks[0] == -10 && scaled.Breaks[19] == 180 &&
                scaled.LabelField == "", "其他 DEM 必须按真实数据范围重算，关闭标注时没有标注字段");
            ExpectFailure(delegate { TerrainRecipe.Create("auto", "id", 486, 327, 0, 200); },
                "仅尺寸相同不得套用示例高程");
            ExpectFailure(delegate { TerrainRecipe.Create("auto", "elevation", 4, 4, 9, 9); }, "拒绝退化范围");
            ExpectFailure(delegate { TerrainRecipe.Create("valley", "xx", 4, 4, 0, 2); }, "拒绝未知标注模式");
            Assert(ReplicationWorkflow.ReferenceKind("DEM.zip") == "archive", "压缩包在复刻流程中应有明确类型");
            using (Bitmap image = new Bitmap(960, 720))
            {
                using (Graphics graphics = Graphics.FromImage(image))
                {
                    graphics.Clear(Color.White);
                    for (int i = 0; i < 20; i++)
                        using (Brush brush = new SolidBrush(ColorTranslator.FromHtml(i == 4 ? "#CB7899" : valley.Colors[i])))
                            graphics.FillRectangle(brush, 46, 156 + i * 25, 19, 13);
                }
                valley.SampleLegend(image);
                Assert(valley.PaletteSource == "screenshot" && valley.Colors[4] == "#CB7899",
                    "必须读取参考色块的实际值");
                ExpectFailure(delegate { province.SampleLegend(image); }, "不同风格的截图应拒绝套用");
                Assert(TerrainRecipe.Create("valley", "id", 8, 8, 2, 100).Colors[4] == "#CB7490",
                    "截图取色不能污染下次任务的预设");
            }
            string root = Path.Combine(Path.GetTempPath(), "terrain-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string archive = Path.Combine(root, "dem.zip");
                using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                {
                    foreach (string file in new[] { "Ex1/dem/hdr.adf", "Ex1/dem/w001001.adf", "Ex1/info/arc.dir",
                        "Ex1/dem.aux", "Ex1/Result/slope/hdr.adf", "Ex1/Test.mxd", "Ex1/notes.txt" })
                        zip.CreateEntry(file);
                }
                string dest = Path.Combine(root, "result");
                string chosen = null;
                Dictionary<string, object> report = ZipToolSupport.Extract(archive, dest, 20, 2048,
                    files => { chosen = TerrainRecipe.ResolveDem(files); return f => TerrainRecipe.IsComponent(chosen, f); });
                Assert(chosen == Path.Combine(dest, "Ex1", "dem") && (int)report["extracted_file_count"] == 4,
                    "ESRI Grid 应包含自身数据及同级辅助文件");
                Assert(!File.Exists(Path.Combine(dest, "Ex1", "Test.mxd")) && !Directory.Exists(Path.Combine(dest, "Ex1", "Result")),
                    "不应复制无关 MXD 和分析结果");
                string tif = Path.Combine(root, "tif1.tif");
                Assert(TerrainRecipe.ResolveDem(new[] { tif, tif + ".ovr" }) == tif &&
                    TerrainRecipe.IsComponent(tif, Path.ChangeExtension(tif, ".tfw")) &&
                    TerrainRecipe.IsComponent(tif, tif + ".vat.dbf") && !TerrainRecipe.IsComponent(tif, tif + ".jpg"),
                    "省域 TIFF 的定位和配套文件筛选错误");
                ExpectFailure(delegate { TerrainRecipe.ResolveDem(new[] { tif, Path.Combine(root, "tif2.tif") }); },
                    "多栅格不得任意选择");
            }
            finally { Directory.Delete(root, true); }
            Pass();
        }

        private static void TestZipToolSupport()
        {
            string root = Path.Combine(Path.GetTempPath(), "arcmap-ai-ziptest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string archive = Path.Combine(root, "sample.zip");
                using (FileStream stream = new FileStream(archive, FileMode.Create, FileAccess.Write))
                using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry nested = zip.CreateEntry("folder/a.txt");
                    using (StreamWriter writer = new StreamWriter(nested.Open()))
                        writer.Write("hello");
                    ZipArchiveEntry top = zip.CreateEntry("b.txt");
                    using (StreamWriter writer = new StreamWriter(top.Open()))
                        writer.Write("world");
                    zip.CreateEntry("folder/");
                }

                string destination = Path.Combine(root, "out");
                Dictionary<string, object> result = ZipToolSupport.Extract(archive, destination,
                    ZipToolSupport.DefaultMaxEntries, ZipToolSupport.DefaultMaxTotalBytes);
                Assert(Convert.ToInt32(result["extracted_file_count"]) == 2, "应解压 2 个文件");
                Assert(File.Exists(Path.Combine(destination, "folder", "a.txt")), "嵌套条目必须被解压");
                Assert(File.Exists(Path.Combine(destination, "b.txt")), "顶层条目必须被解压");
                Assert(Convert.ToBoolean(result["overwritten"]) == false, "不得覆盖");

                ExpectFailure(delegate { ZipToolSupport.Extract(archive, destination, 10, 1024 * 1024); },
                    "目标已存在时必须拒绝解压");
                ExpectFailure(delegate { ZipToolSupport.Extract(archive, Path.Combine(root, "limited"), 1, 1024 * 1024); },
                    "条目数超限必须拒绝");
                Assert(Directory.Exists(Path.Combine(root, "limited")) == false,
                    "校验失败时不得留下目标目录");

                string hostile = Path.Combine(root, "hostile.zip");
                using (FileStream stream = new FileStream(hostile, FileMode.Create, FileAccess.Write))
                using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry entry = zip.CreateEntry("../escape.txt");
                    using (StreamWriter writer = new StreamWriter(entry.Open()))
                        writer.Write("bad");
                }
                ExpectFailure(delegate { ZipToolSupport.Extract(hostile, Path.Combine(root, "hostile-out"), 100, 1024 * 1024); },
                    "越界条目必须拒绝");

                Assert(ZipToolSupport.ResolveEntryPath(root, "a/b.txt") ==
                    Path.GetFullPath(Path.Combine(root, "a", "b.txt")),
                    "正常条目路径必须落在根目录内");
                ExpectFailure(delegate { ZipToolSupport.ResolveEntryPath(root, "../x.txt"); }, ".. 必须拒绝");
                ExpectFailure(delegate { ZipToolSupport.ResolveEntryPath(root, "C:\\x.txt"); }, "盘符必须拒绝");
                ExpectFailure(delegate { ZipToolSupport.ResolveEntryPath(root, "\\\\server\\share\\x.txt"); }, "UNC 必须拒绝");
                ExpectFailure(delegate { ZipToolSupport.ResolveEntryPath(root, "a/../../x.txt"); }, "混合越界必须拒绝");
                ExpectFailure(delegate { ZipToolSupport.ValidateArchivePath(Path.Combine(root, "missing.zip")); },
                    "不存在的压缩包必须拒绝");
                ExpectFailure(delegate { ZipToolSupport.ValidateArchivePath(Path.Combine(root, "sample.txt")); },
                    "非 .zip 必须拒绝");
                Pass();
            }
            finally
            {
                try { Directory.Delete(root, true); }
                catch { }
            }
        }

        private static void TestRasterToolSupport()
        {
            string root = Path.Combine(Path.GetTempPath(), "arcmap-ai-rastertest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string target = Path.Combine(root, "hillshade.tif");
                Assert(RasterToolSupport.ValidateRasterOutputPath(target) == Path.GetFullPath(target),
                    "不存在的 .tif 输出应通过校验");
                Assert(RasterToolSupport.ValidateRasterOutputPath(Path.Combine(root, "grid")) ==
                    Path.GetFullPath(Path.Combine(root, "grid")),
                    "无扩展名的 Grid 目录输出应通过校验");
                ExpectFailure(delegate { RasterToolSupport.ValidateRasterOutputPath("relative.tif"); },
                    "相对路径必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateRasterOutputPath(Path.Combine(root, "x.png")); },
                    "不支持的扩展名必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateRasterOutputPath(Path.Combine(root, "missing", "x.tif")); },
                    "父目录不存在必须拒绝");
                File.WriteAllText(target, "x");
                ExpectFailure(delegate { RasterToolSupport.ValidateRasterOutputPath(target); },
                    "已存在的目标必须拒绝覆盖");

                double[] breaks = RasterToolSupport.ValidateBreaks(new List<object> { 10.0, 20.5, 30 });
                Assert(breaks.Length == 3 && breaks[1] == 20.5, "断点必须按原值解析");
                ExpectFailure(delegate { RasterToolSupport.ValidateBreaks(new List<object> { 10.0 }); },
                    "少于 2 个断点必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateBreaks(new List<object> { 10.0, 10.0 }); },
                    "非严格递增必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateBreaks(new List<object> { 10.0, "abc" }); },
                    "非数值必须拒绝");

                List<string> exact = RasterToolSupport.ValidateClassColors(
                    new List<object> { "#9f1c6a", "#656f30" }, 2);
                Assert(exact.Count == 2 && exact[0] == "#9F1C6A", "颜色必须规范化");
                List<string> interpolated = RasterToolSupport.ValidateClassColors(
                    new List<object> { "#000000", "#FFFFFF" }, 3);
                Assert(interpolated.Count == 3 && interpolated[0] == "#000000" && interpolated[2] == "#FFFFFF",
                    "色带必须插值到分级数");
                ExpectFailure(delegate { RasterToolSupport.ValidateClassColors(new List<object> { "red" }, 1); },
                    "非法颜色必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateClassColors(new List<object> { "#000000" }, 3); },
                    "单个颜色无法插值必须拒绝");

                Assert(RasterToolSupport.ValidateClassLabels(null, 3) == null, "未提供标签时返回 null");
                ExpectFailure(delegate { RasterToolSupport.ValidateClassLabels(new List<object> { "a" }, 3); },
                    "标签数量不符必须拒绝");

                double[] equal = RasterToolSupport.EqualIntervalLowerBreaks(100, 200, 4);
                Assert(equal.Length == 4, "等间距下界数量必须等于分级数");
                AssertClose(equal[0], 100, "等间距第一级下界必须等于最小值");
                AssertClose(equal[1], 125, "等间距第二级下界");
                AssertClose(equal[3], 175, "等间距最后一级下界");
                ExpectFailure(delegate { RasterToolSupport.EqualIntervalLowerBreaks(200, 100, 4); },
                    "最大值不大于最小值必须拒绝");

                List<double> counts = new List<double> { 10, 10, 10, 10 };
                List<double> edges = new List<double> { 1, 2, 3, 4 };
                double[] quantile = RasterToolSupport.QuantileLowerBreaks(counts, edges, 0, 4);
                Assert(quantile.Length == 4, "分位数下界数量必须等于分级数");
                AssertClose(quantile[0], 0, "分位数第一级下界必须等于最小值");
                AssertClose(quantile[1], 1, "分位数第二级下界");
                AssertClose(quantile[3], 3, "分位数最后一级下界");
                ExpectFailure(delegate
                {
                    RasterToolSupport.QuantileLowerBreaks(new List<double>(), new List<double>(), 0, 4);
                }, "空直方图必须拒绝");

                AssertClose(RasterToolSupport.ValidateContourInterval(10), 10, "等高距应原样通过");
                ExpectFailure(delegate { RasterToolSupport.ValidateContourInterval(0); }, "等高距必须为正");
                ExpectFailure(delegate { RasterToolSupport.ValidateAzimuth(400); }, "方位角越界必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateAltitude(95); }, "高度角越界必须拒绝");
                ExpectFailure(delegate { RasterToolSupport.ValidateZFactor(0); }, "z_factor 必须为正");
                Pass();
            }
            finally
            {
                try { Directory.Delete(root, true); }
                catch { }
            }
        }

        private static void ExpectFailure(Action action, string message)
        {
            try
            {
                action();
            }
            catch
            {
                _passed++;
                return;
            }
            throw new Exception(message);
        }

        private static void AssertClose(double actual, double expected, string message)
        {
            Assert(Math.Abs(actual - expected) < 0.000001, message + "，实际 " + actual + "，期望 " + expected);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new Exception(message);
            _passed++;
        }

        private static void Pass()
        {
            Console.WriteLine("  ok " + (_passed));
        }
    }
}
