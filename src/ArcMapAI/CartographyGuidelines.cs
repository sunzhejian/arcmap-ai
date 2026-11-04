using System.Collections.Generic;

namespace ArcMapAI
{
    internal static class CartographyGuidelines
    {
        public const string PromptSummary = "制作或修改地图时遵循内置《通用制图准则》：有序数值用顺序/连续色带，发散色带只用于有明确中点（如 0、均值）的数据，分类数据用定性色带，不默认使用彩虹色；分级优先 3-7 级、默认 5 级，避免空类和重叠；主题图层视觉优先、底图弱化；标注清楚、避免遮挡并写明单位；成图检查标题、图例、比例尺、必要时的指北针、数据来源、坐标系/投影和日期；打印/PDF 默认 300 DPI。可用 compose_map_layout 添加标题、图例、比例尺、指北针和来源，但必须如实检查是否成功，不能声称未执行的结果。";

        public static object Snapshot()
        {
            return new Dictionary<string, object>
            {
                { "name", "ArcMap AI 通用制图准则" },
                { "version", "1.0" },
                { "basis", "Esri 五项制图设计原则、ColorBrewer 配色规则、USGS US Topo 地图要素规范" },
                { "applicability", "适用于一般专题图与参考图制作；正式出版或法定地图还应遵循本单位、行业和国家地图标准。" },
                { "principles", new List<object>
                    {
                        Principle("可读性", "文字与符号在目标输出尺寸下必须清楚；复杂符号和文字需要更大尺寸与留白。"),
                        Principle("视觉对比", "通过明度、饱和度、线宽和字号建立清晰对比；不要只依赖色相区分。"),
                        Principle("图底关系", "明确主体与背景；主题图削弱底图细节，让主题图层位于最上层视觉平面。"),
                        Principle("视觉层级", "标题、主题、标注、底图按重要性分层；参考图层不能抢过主题内容。"),
                        Principle("比例与平衡", "版面、图例和地图主体保持平衡；地图通常应是版面中面积最大的元素。")
                    }
                },
                { "color_rules", new Dictionary<string, object>
                    {
                        { "ordered", "有序/连续数值使用顺序色带，低值浅、高值深；默认 viridis，亦可使用 blues 或 yl-or-rd。" },
                        { "diverging", "只在数据有明确中点（0、均值、阈值）时使用蓝红等发散色带；中点必须对应中性色。" },
                        { "categorical", "无序分类使用定性色带，只改变色相，不暗示大小；默认 Dark2 八色，类别过多时合并小类。" },
                        { "avoid", "避免默认用 rainbow/spectral 表示有序数据；避免仅靠红绿区分；避免相邻类别颜色过近。" },
                        { "accessibility", "优先色盲友好配色，并做灰度检查；颜色之外辅以形状、线型、纹理或直接标注。" },
                        { "terrain", "terrain 仅用于高程/地形等有自然语义的数据。" }
                    }
                },
                { "classification_rules", new Dictionary<string, object>
                    {
                        { "class_count", "常用 3-7 级，默认 5 级；等级过多会降低可读性。" },
                        { "quantile", "数据分布偏斜时使用分位数分级，使每级要素数量接近。" },
                        { "equal_interval", "需要稳定数值间隔、便于比较绝对差值时使用等间距。" },
                        { "breaks", "分级不得重叠或留空；图例写出单位，数值按合理精度取整。" },
                        { "legend", "图例顺序与地图和色带顺序一致；必要时把小类合并为其他。" }
                    }
                },
                { "map_elements", new Dictionary<string, object>
                    {
                        { "required", "标题、图例、比例尺、数据来源、坐标系/投影、制作日期；指北针在方向不是默认上方或地图旋转时添加。" },
                        { "optional", "作者/单位、审图号、投影参数、图幅编号、更新日期。" },
                        { "layout", "先确定纸张和输出尺寸，再设计版面；保持边距和对齐，地图主体最大，图例不遮挡主题。" },
                        { "automation", "compose_map_layout 可添加标题、图例、比例尺、指北针和来源并切换到布局视图；添加后仍应人工检查版面，重跑会替换同名 ArcMapAI 元素。" }
                    }
                },
                { "label_rules", new Dictionary<string, object>
                    {
                        { "style", "优先使用常规大小写，不超过两种字体；标题、图层名和标注形成字号层级。" },
                        { "placement", "避免压盖关键要素和互相重叠；复杂底图上使用晕圈或文字掩膜提高可读性。" },
                        { "content", "只标注有意义的信息；单位和缩写应清楚，必要时在图例说明。" }
                    }
                },
                { "raster_rules", new Dictionary<string, object>
                    {
                        { "continuous", "连续栅格使用 min-max、标准差或百分比裁剪拉伸，并配顺序色带；默认 viridis。" },
                        { "categorical", "分类栅格使用唯一值渲染，不要用连续渐变暗示不存在的顺序。" },
                        { "nodata", "明确 NoData 和背景显示，避免与真实低值混淆。" },
                        { "stretch", "优先保留有意义的极值；极端离群值可考虑标准差或百分比裁剪并在图例说明。" }
                    }
                },
                { "export_rules", new Dictionary<string, object>
                    {
                        { "print", "打印或 PDF 建议 300 DPI；大型展板可按实际尺寸调整。" },
                        { "screen", "屏幕用途通常 150-200 DPI，并控制文件大小。" },
                        { "format", "需要无损和文字清晰时优先 PNG/PDF；照片底图可用高质量 JPEG。" },
                        { "check", "导出前检查图例、比例尺、文字是否清楚，以及裁切和页面边界。" }
                    }
                },
                { "checklist", new List<object>
                    {
                        "地图目的和目标读者是否明确？",
                        "主题图层是否比底图更突出？",
                        "配色类型是否与数据类型一致，并通过色盲/灰度检查？",
                        "分级数量、断点和图例是否合理且无空类？",
                        "标题、图例、比例尺、来源、坐标系、日期是否齐全？",
                        "标注是否清楚、无遮挡并包含单位？",
                        "输出尺寸、分辨率和格式是否适合用途？"
                    }
                },
                { "sources", new List<object>
                    {
                        Source("Esri - Five Design Principles for Cartography", "https://www.esri.com/about/newsroom/arcuser/make-maps-people-want-to-look-at-five-primary-design-principles-for-cartography"),
                        Source("ColorBrewer 2.0 - Color scheme types", "https://colorbrewer2.org/learnmore/schemes_full.html"),
                        Source("USGS US Topo Product Standard (TM11-B2)", "https://pubs.usgs.gov/tm/tm11b2/downloads/TM11-B2.pdf")
                    }
                }
            };
        }

        private static Dictionary<string, object> Principle(string name, string rule)
        {
            return new Dictionary<string, object> { { "name", name }, { "rule", rule } };
        }

        private static Dictionary<string, object> Source(string name, string url)
        {
            return new Dictionary<string, object> { { "name", name }, { "url", url } };
        }
    }
}
