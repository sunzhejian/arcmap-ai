# Changelog

本项目的所有重要变更记录在此。版本号遵循语义化版本，Git 标签使用 `v` 前缀。

## [Unreleased]

- 等待进入 Phase 2：只读空间分析与版面质量检查。

## [0.13.0] - 2026-11-05

### Added

- 会话记忆：成功完成的用户问题与助手回答按会话自动保存到 `%APPDATA%\ArcMapAI\conversations\sessions`，关闭面板或重启 ArcMap 后恢复最近会话。
- 多会话历史：每次点击“新对话”都会创建独立会话，旧会话文件不会被覆盖；“历史”入口可查看并重新打开旧会话继续对话。
- 恢复会话时同时重建模型上下文，可继续追问上一轮地图操作；切换模型也会保留当前会话上下文。
- 每个会话限制最近 100 条、最多 12 万字符；注入模型时进一步限制为最近 40 条、4 万字符，并始终保留最近一轮。
- 会话文件损坏时安全回退，并保留 `.corrupt-时间戳` 副本；历史列表会跳过损坏或空白文件。

### Fixed

- 修复道路图层损坏的 `road3` 标注类导致的 `FDO error` / `An invalid SQL statement was used`：重建标注时显式清空 `WhereClause`，避免继承残缺 SQL 过滤条件。
- 标注工具现在返回 `where_clause` 和被替换的标注类数量，便于诊断。

### Privacy

- 只保存用户可见的问题和最终回答，不保存截图 Base64、图片二进制或工具调用中间结果。
- 会话记忆以 UTF-8 明文保存在当前 Windows 用户的本地 AppData，不会额外上传到其他服务；模型请求仍会携带最近上下文。

### Verification

- C# 核心断言 188 项通过，覆盖记忆持久化、跨实例恢复、独立新会话、历史会话重开、角色顺序、条数/字符截断、模型上下文窗口和损坏文件回退。
- MCP 25 工具发现和安装器 6 项回归通过。
- v0.13.0 构建成功，SHA256 `f9eef7be...`；待关闭 ArcMap 后安装并做恢复/新会话/历史切换的实机验收。

## [0.12.0] - 2026-11-05

### Added

- 输入框支持从资源管理器直接粘贴文件、粘贴单个完整文件路径，并在附件栏列出和移除文件；移除只取消对话引用，不删除磁盘文件。
- 发送带附件的消息时，模型会收到文件绝对路径与读取说明；文本文件用 `read_text_file`，MXD 用 `inspect_mxd`，只有明确要求时才用 `open_mxd`。
- 新增 `list_directory`、`read_text_file`、`inspect_mxd`、`open_mxd`、`copy_file`、`delete_file` 六个文件工具，`delete_file` 只移入回收站且不支持目录。

### Changed

- Agent 工具循环取消 8 轮硬上限；模型持续返回工具调用时继续执行，直到任务完成、用户取消或 ArcMap 关闭。
- Pin/自动隐藏切换时合并短暂 Resize 事件；面板临时变窄时收起候选框，恢复宽度后按用户保存的高度重新显示，候选框不再越出面板右边界。

### Verification

- C# 核心断言 167 项通过，覆盖候选框正常/窄宿主/低高度/重复布局。
- MCP 25 工具发现通过，6 项安装器测试通过。
- v0.12.0 构建成功并已安装，SHA256 `dbb2e3cd...`；面板显示 `v0.12.0`，`/health` 返回 `plugin_version=0.12.0`、`tool_count=25`。
- Pin 候选框几何已通过 167 项核心断言；真实停靠视觉切换与附件、无限轮次仍需在实际任务中持续验收。

### Known limitations

- Pin 切换后 ArcMap 原生自动隐藏容器宽度仍由 ArcMap 管理；本版只修复面板内部越界和重复布局，不强制锁定宿主宽度。
- `delete_file` 依赖 Windows 回收站；网络共享或禁用回收站的环境可能失败，工具会如实返回错误。

## [0.11.0] - 2026-11-04

### Added

- 每个模型可保存“思考模式”：自动、开启、关闭。
- 每个模型可保存“思考强度”：低、中、高，默认高。
- 思考请求按接口域名自动适配：
  - Qwen/DashScope/阿里云/SiliconFlow/ModelScope：`enable_thinking`、`thinking_budget`（1024/4096/16384）。
  - OpenAI：`reasoning_effort`。
  - GLM/智谱/火山/DeepSeek：`thinking` 对象。
- 默认“自动”不附加任何思考字段，旧模型配置自动迁移且不改变请求行为；开启思考时默认使用高强度。
- 思考强度控件在自动/关闭模式下禁用，避免误配置。

### Verification

- C# 核心断言增至 158 项，覆盖三种思考协议、自动模式和非法值回退。
- v0.11.0 实机加载，面板显示版本号，设置窗口布局完整。
- 旧配置迁移后显示“自动 + 高”，未发送任何真实模型请求。
- 构建、MCP 协议和模拟桥回归通过。

### Known limitations

- 未使用真实付费模型验证各服务商的思考参数；建议先以“自动”模式确认接口兼容，再开启低强度测试。
- OpenAI 兼容服务通常无法强制关闭内置推理，选择“关闭”时可能只是省略参数。

## [0.10.1] - 2026-11-04

### Added

- 面板标题旁显示插件版本。
- `/health` 返回插件版本、工具数、启动时间和运行时长；`get_map_info` 返回插件版本。
- 日志统一写入 `%LOCALAPPDATA%\ArcMapAI\logs\arcmap-ai.log`，1 MB 轮转，最多保留 3 份。
- `build.py` 自动探测 ArcGIS 安装目录、GAC 中的 ArcObjects 版本和 MSBuild；支持环境变量和命令行覆盖。
- 构建时校验 `ArcMapAIInfo.cs`、`Config.esriaddinx` 和插件包版本一致。
- `install.py` 提供 status/install/rollback，校验 AddInID、包结构、SHA256，并自动备份上一版。
- 新增 144 项 C# 核心逻辑断言、6 项 Python 交付测试和 Windows GitHub Actions。

### Fixed

- 面板销毁时取消进行中的模型 HTTP 请求并释放 HttpClient，避免关闭 ArcMap 后残留无窗口进程（待实机复验）。
- 安装器进程检测改为大小写不敏感，避免 ArcMap 运行时误判为未运行。

### Verification

- v0.10.1 实机安装成功，旧版自动备份。
- `/health` 返回 `plugin_version=0.10.1`、`tool_count=19`、运行时长。
- 指令框从 207px 拖到 287px，`PopupRows=11` 成功持久化。
- 候选内 Enter 只填入指令，不发送。
- 布局整饰成功生成标题、图例、比例尺、指北针和来源；连续执行两次截图零差异。
- ArcMap 关闭后无残留进程，`bridge.json` 清理，日志记录 bridge stopped。
- ArcMap 测试副本已删除，原始 MXD 保留。
- GitHub Actions：MCP 协议、模拟桥、C# 核心逻辑、Python 交付测试全部通过。

### Known limitations

- “候选关闭后 Enter 发送”和中文输入法确认尚未在自动 UI 测试中覆盖。
- 图片视觉请求、文件 GDB、JPEG/PDF 导出仍待补充实机场景。

## [0.10.0] - 2026-11-04

### Added

- 指令候选框顶部可拖动调整高度，并记住用户选择的行数。
- `compose_map_layout`：向当前布局添加标题、图例、比例尺、指北针和来源说明，支持切换到布局视图。
- 制图准则提示可通过 `compose_map_layout` 自动添加版面要素。

### Changed

- 候选项保持原生列表框；高度受面板可用空间约束。
- 布局整饰重跑只替换 `ArcMapAI.*` 同名元素。

### Fixed

- 拖动候选框时避免因输入框失焦而被误关闭。

### Known limitations

- `compose_map_layout` 和拖动候选框仍需完成发布前 UI 验收。
- 布局元素位置为自动估算，复杂版面需要人工微调。

## [0.9.0] - 2026-11-04

### Added

- `get_cartography_guidelines` 内置通用制图准则：设计原则、配色、分级、标注、版面、导出和检查表。
- 准则来源：Esri 五项制图设计原则、ColorBrewer、USGS US Topo Product Standard。

### Changed

- 栅格和分级配色默认色带改为 `viridis`；新增 `blues`、`yl-or-rd`、`brbg`。
- 唯一值配色默认使用 ColorBrewer `Dark2` 八色，不再随机生成。
- 分级默认 5 级，并在少于 3 级或多于 7 级时给出建议。

## [0.8.1] - 2026-11-04

### Changed

- 指令候选打开时 `Enter`/`Tab` 只填入指令；候选关闭时 `Enter` 直接发送。
- `Shift+Enter` 换行。

### Fixed

- 中文输入法确认候选词时不再误发送或误选指令。

## [0.8.0] - 2026-11-04

### Added

- `set_graduated_colors`：面/线/点图层按数值字段做分位数或等间距分级配色。
- `set_unique_value_colors`：按分类字段生成唯一值配色。
- “专题配色”快捷指令。

## [0.7.0] - 2026-11-04

### Added

- `set_raster_symbology`：栅格色带、拉伸、波段、反转。
- `set_vector_symbology`：矢量单色填充、描边、线宽、点大小、透明度。
- `set_layer_labels`：按字段开启标注并设置字号和颜色。
- 新增“栅格配色”“矢量配色”“图层标注”快捷指令。

### Fixed

- 栅格图层可直接从黑白改为彩色，源数据保持不变。

## [0.6.0] - 2026-11-04

### Added

- AI 面板支持 `Ctrl+V` 粘贴截图或图片文件。
- 图片最长边自动压缩到 1600 像素，并以 OpenAI `image_url` 视觉消息发送。
- 支持图片预览、替换、移除和仅图片发送。

## [0.5.1] - 2026-11-04

### Changed

- 指令候选改为原生列表框，移除自绘徽标、说明和多余视觉层级。
- 候选只显示指令名与使用次数。

## [0.5.0] - 2026-11-04

### Added

- 记录快捷指令使用次数和最后使用时间，默认高频优先。
- 支持 A–Z 首字母排序切换，并持久化排序偏好。
- 新增“专题配色”前置的指令使用统计能力。

## [0.4.1] - 2026-11-04

### Added

- 输入 `/` 或 `/ai` 时在输入框上方直接弹出候选列表。
- 支持继续输入筛选、↑↓ 选择、Enter/Tab 填入、鼠标点击、Esc 关闭。
- 候选列表高度初始为 6 行。

## [0.4.0] - 2026-11-04

### Added

- 首个公开仓库版本：ArcMap AI Add-in。
- 本地安全 HTTP 桥与 FastMCP 服务。
- 12 个基础地图工具：地图/图层读取、缩放、选择、图层显隐和增删、导出。
- 多模型 OpenAI Chat Completions 配置、DPAPI Key 存储。
- 指令集与基础 GIS 快捷指令。
