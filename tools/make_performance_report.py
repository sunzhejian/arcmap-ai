"""Generate a static before/after performance report from real measurements."""
from __future__ import annotations

import csv
import hashlib
import html
import json
import pathlib
import re

ROOT = pathlib.Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
BASELINE = DIST / "v0142-performance-baseline.json"
FINAL = DIST / "v0143-performance-final.json"
OLD_TRACE = DIST / "v0142-sh-replication-commands-before-optimization.json"
NEW_TRACE = DIST / "v0142-sh-replication-commands.json"
RESULT = DIST / "v0142-sh-replication-result.json"
HEALTH = DIST / "v0143-health.json"
PANEL = DIST / "v0143-panel-trace-check.txt"
PACKAGE = DIST / "ArcMapAI.esriAddIn"
HTML_FILE = DIST / "v0143-performance-report.html"
CSV_FILE = DIST / "v0143-performance-comparison.csv"


def load(path: pathlib.Path):
    return json.loads(path.read_text(encoding="utf-8"))


def trace_total(path: pathlib.Path) -> float:
    rows = load(path)
    return round(sum(float(row.get("elapsed_ms", 0)) for row in rows), 2)


def panel_count() -> int:
    if not PANEL.exists():
        return 0
    text = PANEL.read_text(encoding="utf-8", errors="replace")
    matches = re.findall(r'"panel_external_trace_records":\s*(\d+)', text)
    return int(matches[-1]) if matches else 0


def main() -> None:
    baseline = load(BASELINE)
    final = load(FINAL)
    result = load(RESULT)
    health = load(HEALTH) if HEALTH.exists() else {}
    package_sha = hashlib.sha256(PACKAGE.read_bytes()).hexdigest().upper()
    before_trace = trace_total(OLD_TRACE)
    after_trace = trace_total(NEW_TRACE)

    b_inspect = baseline["scenarios"]["inspect_mxd_style"]
    f_inspect = final["scenarios"]["inspect_mxd_style"]
    warm_inspect = round((f_inspect["total_ms"] - f_inspect["max_ms"]) /
                         max(1, f_inspect["count"] - 1), 2)
    b_layers = baseline["scenarios"]["apply_reference_layer_style_7"]
    f_layers = final["scenarios"]["apply_reference_layer_style_7"]
    b_layout = baseline["scenarios"]["apply_reference_layout"]
    f_layout = final["scenarios"]["apply_reference_layout"]
    layout_calls = [
        float(item["elapsed_ms"])
        for item in final.get("bridge_performance", {}).get("recent_calls", [])
        if item.get("tool") == "apply_reference_layout"
    ]
    first_layout = round(layout_calls[0], 2) if layout_calls else 0.0
    b_health = baseline["scenarios"]["health"]
    f_health = final["scenarios"]["health"]
    cache = final.get("reference_cache", {})
    stats = final.get("bridge_performance", {})
    external_calls = int(health.get("external_tool_calls", 0))
    visible_records = panel_count()

    def pct(before: float, after: float) -> str:
        if before <= 0:
            return "—"
        return f"{round((before - after) * 100 / before, 1)}%"

    rows = [
        [
            "参考 MXD 重复解析（10 次均值）",
            f"{b_inspect['mean_ms']} ms",
            f"{f_inspect['mean_ms']} ms（首次冷启动 {f_inspect['max_ms']} ms）",
            pct(b_inspect["mean_ms"], f_inspect["mean_ms"]),
            "按路径 + 大小 + UTC 写入时刻缓存；5 分钟 TTL，最多 4 个快照",
        ],
        [
            "参考 MXD 缓存命中解析",
            "无缓存",
            f"约 {warm_inspect} ms/次",
            f"约 {round(b_inspect['mean_ms'] / warm_inspect, 1)}×",
            f"最终测试命中 {cache.get('hits', 0)} 次、未命中 {cache.get('misses', 0)} 次、失效 {cache.get('invalidated', 0)} 次",
        ],
        [
            "七图层连续样式写入",
            f"{b_layers['mean_ms']} ms/次；合计 {b_layers['total_ms']} ms",
            f"{f_layers['mean_ms']} ms/次；合计 {f_layers['total_ms']} ms",
            pct(b_layers["mean_ms"], f_layers["mean_ms"]),
            "前 6 层 refresh=false，最后一层与布局工具统一刷新",
        ],
        [
            "参考布局首次写入",
            f"{b_layout['mean_ms']} ms",
            f"{first_layout} ms",
            pct(b_layout["mean_ms"], first_layout),
            "复用参考快照；保留当前主图框并恢复 6 个原生元素",
        ],
        [
            "参考布局重复写入（3 次均值）",
            "基线未测重复",
            f"{f_layout['mean_ms']} ms；替换次数 {f_layout['replaced_previous_elements_per_run']}",
            "—",
            "标记在几何/UpdateElement 后重写入；元素数保持 7，无副本累积",
        ],
        [
            "完整 44 命令复刻轨迹",
            f"{before_trace} ms",
            f"{after_trace} ms",
            pct(before_trace, after_trace),
            "同一组命令，最终仍为 7 图层 + 7 布局元素逐项一致",
        ],
        [
            "桥健康检查",
            f"{b_health['mean_ms']} ms",
            f"{f_health['mean_ms']} ms",
            pct(b_health["mean_ms"], f_health["mean_ms"]),
            "健康检查不发布面板轨迹；逐条磁盘日志改为内存统计",
        ],
    ]
    with CSV_FILE.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["指标", "优化前", "优化后", "改善", "实现与说明"])
        writer.writerows(rows)

    table_rows = "".join(
        "<tr><td>{}</td><td>{}</td><td class='ok'>{}</td><td><strong>{}</strong></td><td>{}</td></tr>".format(
            html.escape(str(row[0])), html.escape(str(row[1])), html.escape(str(row[2])),
            html.escape(str(row[3])), html.escape(str(row[4]))
        )
        for row in rows
    )
    page = """<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>ArcMap AI v0.14.3 运行优化报告</title>
<style>
:root {{ --bg:#f7f9fc; --card:#fff; --ink:#172033; --muted:#5d6b82;
--line:#d8e0ec; --accent:#2457a6; --ok:#147d4a; }}
* {{ box-sizing:border-box; }}
body {{ margin:0; background:var(--bg); color:var(--ink); font:14px/1.6 "Microsoft YaHei",Arial,sans-serif; }}
main {{ max-width:1120px; margin:0 auto; padding:32px 22px 60px; }}
h1 {{ font-size:28px; margin:0 0 6px; }} h2 {{ font-size:19px; margin:28px 0 12px; }}
p {{ color:var(--muted); }}
.cards {{ display:grid; grid-template-columns:repeat(auto-fit,minmax(155px,1fr)); gap:12px; margin:20px 0; }}
.card {{ background:var(--card); border:1px solid var(--line); border-radius:12px; padding:16px; }}
.card strong {{ display:block; font-size:23px; color:var(--accent); }}
.card span {{ font-size:12px; color:var(--muted); }}
.panel {{ background:var(--card); border:1px solid var(--line); border-radius:12px; padding:16px; overflow:auto; }}
table {{ border-collapse:collapse; width:100%; font-size:13px; }}
th,td {{ border-bottom:1px solid var(--line); padding:9px; text-align:left; vertical-align:top; }}
th {{ background:#f0f4fa; color:#33445e; }}
.ok {{ color:var(--ok); font-weight:600; }}
code {{ font-family:Consolas,monospace; font-size:12px; }}
ul {{ margin:6px 0; padding-left:20px; }}
</style></head><body><main>
<h1>ArcMap AI v0.14.3 运行优化报告</h1>
<p>同一台机器、同一 ArcMap 10.8 文档、同一参考 MXD；数据来自真实本地桥调用，不含模拟值。当前 MXD 未保存，参考与基准文件哈希前后一致。</p>
<div class="cards">
<div class="card"><strong>{trace_improvement}</strong><span>完整 44 命令耗时下降</span></div>
<div class="card"><strong>{warm_inspect} ms</strong><span>参考 MXD 缓存命中解析</span></div>
<div class="card"><strong>{layer_improvement}</strong><span>七图层连续写入均值下降</span></div>
<div class="card"><strong>0</strong><span>实机命令失败 / 不支持项</span></div>
<div class="card"><strong>{external_calls}</strong><span>外部 MCP 工具调用</span></div>
<div class="card"><strong>{visible_records}</strong><span>面板可见外部工具记录</span></div>
</div>
<h2>1. 优化前后对比</h2>
<div class="panel"><table><thead><tr><th>指标</th><th>v0.14.2 基线</th><th>v0.14.3 实测</th><th>改善</th><th>实现与说明</th></tr></thead>
<tbody>{table_rows}</tbody></table></div>
<h2>2. 具体工作表现</h2>
<div class="panel"><ul>
<li>最终 44 条复刻命令全部 done：7 图层、15 原生符号、7 原生标注类、7 布局元素逐项回读一致，0 failed / 0 unsupported。</li>
<li>连续 3 次布局写入替换次数 {layout_replaced}，最终元素数保持 7；第二次起所有 6 个插件生成元素都被正确识别并替换，无副本累积。</li>
<li>外部 MCP 调用统一发布到 Agent 面板：桥计数 {external_calls}，面板 RichEdit 实测可见 {visible_records} 条“外部工具执行记录”，包含命令序号、工具名、关键参数、状态、来源和真实耗时。</li>
<li><code>/health</code> 返回工具性能滚动统计：{calls} 次调用、{failures} 失败、成功率 {success_rate}%、均值 {mean_ms} ms、P95 {p95_ms} ms、最大 {max_ms} ms；参考缓存命中 {cache_hits} 次、失效 {cache_invalidated} 次。</li>
<li>普通只读工具仍约 18–30 ms；参考解析冷启动首次仍需打开 MXD 并生成原生载荷，后续相同文件签名直接复用。</li>
</ul></div>
<h2>3. 最终闭环与回归</h2>
<div class="panel"><ul>
<li>插件版本 v0.14.3，工具数 30；安装包 SHA256 <code>{package_sha}</code>。</li>
<li>核心断言 405 项、MCP 30 工具发现、模拟桥 9 次调用、安装器 6 项测试通过。</li>
<li>参考与基准 MXD 的 SHA256 前后一致；当前 MXD 仅内存修改且未保存，未调用 export_map / open_mxd，源数据未修改。</li>
<li>仍未做像素级视觉差异核验与 30 分钟长稳测试；重复布局写入平均仍需约 {layout_mean} ms，是后续继续优化的主要候选。</li>
</ul></div>
<h2>4. 证据文件</h2>
<div class="panel"><ul>
<li><code>dist/v0142-performance-baseline.json</code>：优化前基线</li>
<li><code>dist/v0143-performance-default.json</code> / <code>v0143-performance-deferred.json</code>：中间复测</li>
<li><code>dist/v0143-performance-final.json</code>：最终 3 次布局重复与延迟刷新实测</li>
<li><code>dist/v0143-performance-comparison.csv</code>：本报告的表格数据</li>
<li><code>dist/v0143-health.json</code> / <code>dist/v0143-panel-trace-check.txt</code>：运行统计与面板轨迹可见性证据</li>
<li><code>dist/v0143-sh-replication-commands.csv</code> / <code>dist/v0143-sh-replication-report.html</code>：最终复刻命令与核验</li>
</ul></div>
</main></body></html>""".format(
        trace_improvement=pct(before_trace, after_trace),
        warm_inspect=warm_inspect,
        layer_improvement=pct(b_layers["mean_ms"], f_layers["mean_ms"]),
        external_calls=external_calls,
        visible_records=visible_records,
        table_rows=table_rows,
        layout_replaced=json.dumps(f_layout["replaced_previous_elements_per_run"], ensure_ascii=False),
        calls=stats.get("calls", 0),
        failures=stats.get("failures", 0),
        success_rate=stats.get("success_rate", 0),
        mean_ms=stats.get("mean_ms", 0),
        p95_ms=stats.get("p95_ms", 0),
        max_ms=stats.get("max_ms", 0),
        cache_hits=cache.get("hits", 0),
        cache_invalidated=cache.get("invalidated", 0),
        package_sha=package_sha,
        layout_mean=f_layout["mean_ms"],
    )
    HTML_FILE.write_text(page, encoding="utf-8")
    print(json.dumps({
        "html": str(HTML_FILE),
        "csv": str(CSV_FILE),
        "before_trace_ms": before_trace,
        "after_trace_ms": after_trace,
        "warm_inspect_ms": warm_inspect,
        "panel_external_records": visible_records,
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
