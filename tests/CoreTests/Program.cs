using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using ArcMapAI;

namespace CoreTests
{
    internal static class Program
    {
        private static int _passed;

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                TestQuickCommands();
                TestCommandSorting();
                TestReplicationWorkflow();
                TestLlmContext();
                TestExportGeometry();
                TestToolCallGuard();
                TestReferenceStyleModel();
                TestReferenceStyleChecklist();
                TestReferenceStyleApplyPlan();
                TestReferenceLayoutApplyPlan();
                TestLayoutOverlapResolver();
                TestReferenceSnapshotCache();
                TestToolPerformanceStats();
                TestToolExecutionTrace();
                TestBatchScope();
                TestToolExecutionMonitor();
                TestToolCatalogCache();
                TestCommandSuggestionLayout();
                TestConversationMemory();
                TestColorParsing();
                TestClassificationBreaks();
                TestThinkingRequest();
                TestModelProfileDefaults();
                TestGuidelines();
                TestJsonRoundTrip();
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
            Assert(QuickCommands.All.Length == 18, "快捷指令数量应为 18");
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
            ReferenceLayoutApplyPlan strictPlan = ReferenceLayoutApplyPlan.FromSnapshot(
                snapshot, snapshot.Path, false);
            Assert(strictPlan.Steps[1].Status == "pending" &&
                strictPlan.Steps[2].Status == "pending" &&
                strictPlan.OverlapReport.RedundantIndices.Count == 1,
                "关闭去重后仍应保留两个图例，但重叠报告必须持续可见");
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
            Assert(first.Count == 30, "工具 schema 数量应为 30");
            bool hasStyleInspector = false;
            bool hasStyleApplier = false;
            bool hasStyleReader = false;
            bool hasLayoutApplier = false;
            bool hasLayoutReader = false;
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
            }
            Assert(hasStyleInspector, "工具目录应包含 inspect_mxd_style");
            Assert(hasStyleApplier, "工具目录应包含 apply_reference_layer_style");
            Assert(hasStyleReader, "工具目录应包含 get_layer_style");
            Assert(hasLayoutApplier, "工具目录应包含 apply_reference_layout");
            Assert(hasLayoutReader, "工具目录应包含 get_layout_style");
            Assert(Object.ReferenceEquals(first, second), "工具 schema 应复用缓存实例");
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
