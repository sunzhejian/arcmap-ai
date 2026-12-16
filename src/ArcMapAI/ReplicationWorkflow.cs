using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ArcMapAI
{
    // Builds a deterministic, verifiable replication protocol. The prompt does
    // not claim that any attachment has been read: it instructs the model which
    // read-only tool should inspect each reference first.
    internal static class ReplicationWorkflow
    {
        internal const string CommandId = "full-replication";

        internal const string CommandPrompt =
            "以我提供的参考文件或截图为基准，全方位复刻当前 ArcMap 地图：读取参考信息、核对当前文档和图层字段，制定复刻清单，依次处理数据/图层、符号与配色、标注、版面整饰、视图范围，最后逐项核验并如实报告已完成与无法自动完成的部分。";

        public static bool HasReference(ChatImageAttachment image, IEnumerable<ChatFileAttachment> files)
        {
            if (image != null)
                return true;
            if (files == null)
                return false;
            foreach (ChatFileAttachment file in files)
            {
                if (file != null)
                    return true;
            }
            return false;
        }

        public static string ReferenceKind(string path)
        {
            string extension = Path.GetExtension(path ?? "").ToLowerInvariant();
            switch (extension)
            {
                case ".mxd":
                    return "mxd";
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".bmp":
                case ".gif":
                    return "image";
                case ".txt":
                case ".csv":
                case ".tsv":
                case ".json":
                case ".xml":
                case ".md":
                case ".sql":
                case ".log":
                    return "text";
                case ".shp":
                case ".gdb":
                case ".tif":
                case ".tiff":
                case ".jpgw":
                case ".tfw":
                case ".sid":
                case ".img":
                    return "spatial";
                case ".zip":
                    return "archive";
                case ".pdf":
                case ".docx":
                case ".doc":
                case ".xlsx":
                case ".xls":
                    return "document";
                default:
                    return "other";
            }
        }

        public static bool IsVisualReference(string path)
        {
            return ReferenceKind(path) == "image";
        }

        // A replication request must not stop at a plan on the first model reply.
        // One nudge is enough; a genuine request for missing material must stop.
        public static bool ShouldRequestExecution(string finalContent, long completedToolRounds,
            int nudges)
        {
            if (completedToolRounds > 0 || nudges > 0)
                return false;
            string value = finalContent ?? "";
            string[] blockers = { "请上传", "请提供", "请补充", "无法读取", "无法继续", "需要用户" };
            foreach (string blocker in blockers)
            {
                if (value.IndexOf(blocker, StringComparison.Ordinal) >= 0)
                    return false;
            }
            return true;
        }

        public static string BuildPrompt(string userText, ChatImageAttachment image,
            IEnumerable<ChatFileAttachment> files)
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("【全方位复刻任务｜用户已授权连续执行多轮工具】");
            builder.AppendLine(String.IsNullOrWhiteSpace(userText)
                ? CommandPrompt
                : userText.Trim());
            builder.AppendLine();
            builder.AppendLine("参考材料状态：附件路径只是引用，不代表你已读取文件。");
            if (image != null)
            {
                builder.Append("- 参考截图：已作为视觉输入附加，")
                    .Append(image.Width).Append("×").Append(image.Height)
                    .AppendLine("；先识别图中地图类型、图层、颜色、符号、标注、图例、标题、比例尺、指北针、来源和可见文字，看不清的部分必须明确说明。");
                if (!String.IsNullOrWhiteSpace(image.SourcePath))
                {
                    builder.Append("- 参考照片本地路径：").Append(image.SourcePath)
                        .AppendLine("；除视觉识别外，必须调用 inspect_map_image 提取主色、内容颜色和内容边界；照片含软件界面时用归一化 crop 聚焦地图区域，不得把界面颜色当作地图配色。");
                }
            }
            List<ChatFileAttachment> list = new List<ChatFileAttachment>();
            if (files != null)
            {
                foreach (ChatFileAttachment file in files)
                {
                    if (file != null)
                        list.Add(file);
                }
            }
            foreach (ChatFileAttachment file in list)
            {
                string kind = ReferenceKind(file.FilePath);
                builder.Append("- ").Append(file.Name).Append(" | ").Append(file.FilePath)
                    .Append(" | ").Append(DescribeKind(kind)).AppendLine();
            }
            if (image == null && list.Count == 0)
                builder.AppendLine("- 没有可用参考材料：先要求用户上传截图或文件，不要猜测目标外观。");

            builder.AppendLine();
            builder.AppendLine("严格按以下阶段执行，工具可连续多轮调用，直到完成或遇到真实阻塞：");
            builder.AppendLine("地形图专项：若参考是 20 级分层设色、山体阴影和两套等高线，用户提供了 DEM ZIP、TIFF 或 Grid 并允许新建输出目录，优先用 replicate_terrain。紫绿山谷用 valley，浅青省域用 province。可用 reference_path 读取完整截图图例。截图上的线编号用 id，真实海拔用 elevation，不能混称。该工具在新目录中生成独立 MXD 和 PNG，核验应读取返回的文件，不要将当前地图误作结果。");
            builder.AppendLine("1. 读取参考：图片用视觉能力，本地照片路径必须再用 inspect_map_image 提取主色、内容颜色和内容边界；.mxd 必须优先调用 inspect_mxd_style 提取高保真样式（renderer、符号颜色与尺寸、标注、透明度、图层顺序、页面与布局元素、结构化复刻清单），必要时用 inspect_mxd 补充数据框元数据（均不切换当前文档）；文本/CSV/JSON/XML 用 read_text_file；空间数据先用 list_directory 核对路径，再在适用时调用 add_feature_layer；目录用 list_directory。不得把路径当作已读取的内容。");
            builder.AppendLine("2. 读取基准：调用 get_map_info、list_layers、get_layer_fields、get_cartography_guidelines，确认当前文档、活动视图、坐标系、图层顺序、字段和可用工具。");
            builder.AppendLine("3. 制定复刻清单：若有 inspect_mxd_style 返回的 checklist，必须以它为基准逐项核对，不得另编一份脱离参考的清单；无 checklist 时才自行逐项列出可复刻的数据/图层、分级或唯一值配色、单色符号、栅格色带、标注、图层显隐、版面要素、视图范围和导出。无法从参考材料确认的内容标记为待确认，不要臆测。参考为 MXD 时，执行前必须调用 compare_mxd_style(reference_path=参考路径) 生成参考与当前文档的逐项差异清单；若用户要求比较两个磁盘文件，传入 candidate_path，不切换当前文档。");
            builder.AppendLine("4. 按清单执行：对每个矢量图层，优先把 inspect_mxd_style 返回的该图层 `data_frames[].layers[]` 对象原样作为 `layer_style` 传给 apply_reference_layer_style，一次性应用可见性、透明度、renderer 逐类颜色与尺寸、标注；连续写入多个图层时，前面的调用可传 refresh=false，最后一次写入或 apply_reference_layout 负责统一刷新，减少重复全量重绘。该工具返回的 items 中 status 为 failed/unsupported 的项再用现有符号工具或人工说明补齐。调用任何字段工具前必须先用 get_layer_fields 核对真实字段名；参考未提供配色时，连续数据默认 viridis，分类数据默认 ColorBrewer Dark2，分级默认 3–7 级。不得改写参考数值、不得臆测颜色。");
            builder.AppendLine("5. 标注与版面：apply_reference_layer_style 会按参考恢复原生符号、标注和过滤条件；普通 set_layer_labels 使用真实字段并清空旧过滤条件。参考是 MXD 时，调用 apply_reference_layout(reference_path=参考路径) 按原生载荷恢复页面元素，先核对页面尺寸，再保留当前主图框并恢复边界/比例；默认跳过同名高重叠的重复图例/指北针，仅保留最上层可见实例以避免叠压，严格逐元素复制才传 deduplicate_overlaps=false。不得用 compose_map_layout 生成一套近似布局冒充参考。compose_map_layout 仅用于无参考原样式时的通用整饰，标题、图例、比例尺、指北针、来源仍需以参考材料为依据，缺失时如实说明或询问。");
            builder.AppendLine("6. 核验：每批操作后优先调用 compare_mxd_style(reference_path=参考路径，deduplicate_overlaps=true) 获取结构化逐项差异，再用 get_map_info、list_layers、get_layer_fields、get_layer_style 和 get_layout_style 重新读取实际状态；get_layer_style 与参考图层对象逐项比对符号族、颜色、描边、字号、过滤条件、可见性和透明度，get_layout_style 与去重后的参考布局元素逐项比对类型、名称、边界、文字、字号、比例和地图关联，并检查 layout_overlaps.clean 为 true；原生图例可能因内容自适应而改变边界，必须把该差异单独如实列出，不得写成像素级完全一致，且与 apply_reference_layer_style / apply_reference_layout 返回的逐项 items 对照；deduplicated 是主动去重，不得写成 failed/unsupported，failed/unsupported 项不得计为完成。最终必须以 compare_mxd_style 的 differences 为准逐项销号：different/missing/extra 需继续修正或如实说明，warning 单独列出，unsupported 不得计为完成；只有 difference_count=0 才能声称数值项一致。只改当前 MXD 显示，不改源数据。");
            builder.AppendLine("7. 导出与照片核验：只有用户给出目标路径时才调用 export_map，明确 PNG/JPEG/PDF 与 DPI；禁止覆盖已有文件。参考为本地照片且已导出 PNG/JPEG 时，必须调用 compare_map_images(reference_path=参考照片，candidate_path=导出图) 获取 MAE、相似度、主色和 8×8 区域差异；截图含界面时分别设置 reference_crop/candidate_crop 对齐地图区域。按 regions 定位标题、图例、地图框等偏差并继续修正，数值相似不等于文字和语义一致。");
            builder.AppendLine("8. 最终汇报：以复刻清单、apply_reference_layer_style 和 apply_reference_layout 返回的逐项 items 为单位汇报 done / failed / unsupported，并说明证据（实际读取到的属性或工具返回）；status 为 unsupported 的项必须如实报告局限（如栅格色带、复杂 renderer），严禁把 unsupported 或 failed 写成完成。最后按执行顺序列出实际调用的工具名、关键参数、真实结果和核验证据，只列真实执行过的命令；并说明剩余人工步骤和仍无法确认的视觉细节；照片复刻必须报告 compare_map_images 的实际 MAE、相似度和变化区域，未导出或未比较时明确说明。复刻结束后插件会自动追加【复刻操作说明】（按实际执行过的工具生成 ArcMap 英文界面步骤加中文对照），你不需要在汇报里重复写这份说明。");
            builder.AppendLine();
            builder.AppendLine("安全边界：不得自动调用 open_mxd 切换当前文档，不得自动保存当前 MXD，不得自动复制或删除磁盘文件；移除图层、导出、打开其他 MXD、copy_file、delete_file 均需用户明确确认具体对象。不要伪造颜色数值、字段值、图层数量、坐标系统或导出结果。");
            return builder.ToString();
        }

        private static string DescribeKind(string kind)
        {
            switch (kind)
            {
                case "mxd": return "参考 MXD，必须优先 inspect_mxd_style 高保真样式提取（含复刻清单），可配合 inspect_mxd";
                case "image": return "参考图片，优先视觉识别；也可从本地路径读取";
                case "text": return "参考文本/表格，优先 read_text_file";
                case "spatial": return "候选空间数据，核对路径后再考虑 add_feature_layer";
                case "archive": return "压缩包，DEM 地形图可直接使用 replicate_terrain，其他数据用 extract_zip 解压到新目录";
                case "document": return "文档附件；当前无本地解析工具，先告知限制并询问可用文本摘录";
                default: return "其他附件，先用 list_directory/read_text_file 判断，无法读取则如实说明";
            }
        }
    }
}
