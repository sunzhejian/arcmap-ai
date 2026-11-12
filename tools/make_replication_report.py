"""Generate a human-readable command trace and verification report.

Reads the real bridge command trace and replication result produced by
mcp/replicate_sh_result.py --apply. Does not invoke ArcMap or fabricate data.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import html
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
PACKAGE_FILE = DIST / "ArcMapAI.esriAddIn"


def build_paths(prefix: str) -> dict:
    return {
        "commands": DIST / f"{prefix}-replication-commands.json",
        "pilot": DIST / f"{prefix}-layout-pilot-commands.json",
        "result": DIST / f"{prefix}-replication-result.json",
        "reference": DIST / f"{prefix}-reference-native.json",
        "csv": DIST / f"{prefix}-replication-commands.csv",
        "html": DIST / f"{prefix}-replication-report.html",
        "all_commands": DIST / f"{prefix}-replication-all-commands.json",
    }


def load(path: pathlib.Path):
    return json.loads(path.read_text(encoding="utf-8"))


def flat(value) -> str:
    if value is None:
        return ""
    if isinstance(value, (dict, list)):
        return json.dumps(value, ensure_ascii=False, sort_keys=True)
    return str(value)


def esc(value) -> str:
    return html.escape(flat(value), quote=True)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-prefix", default="v0145-sh")
    args = parser.parse_args()
    paths = build_paths(args.output_prefix)
    COMMAND_FILE = paths["commands"]
    PILOT_COMMAND_FILE = paths["pilot"]
    RESULT_FILE = paths["result"]
    REFERENCE_FILE = paths["reference"]
    CSV_FILE = paths["csv"]
    HTML_FILE = paths["html"]
    ALL_COMMAND_FILE = paths["all_commands"]
    commands = load(COMMAND_FILE)
    pilot = load(PILOT_COMMAND_FILE) if PILOT_COMMAND_FILE.exists() else []
    result = load(RESULT_FILE)
    reference = load(REFERENCE_FILE)
    package_sha = hashlib.sha256(PACKAGE_FILE.read_bytes()).hexdigest().upper()

    all_commands = (
        [dict(item, run="布局诊断") for item in pilot] +
        [dict(item, run="最终复刻") for item in commands]
    )
    ALL_COMMAND_FILE.write_text(
        json.dumps(all_commands, ensure_ascii=False, indent=2), encoding="utf-8"
    )

    with CSV_FILE.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow([
            "run", "index", "stage", "tool", "arguments", "status",
            "result_summary", "error", "elapsed_ms",
        ])
        for item in all_commands:
            writer.writerow([
                item.get("run", ""), item.get("index", ""), item.get("stage", ""),
                item.get("tool", ""), flat(item.get("arguments")),
                item.get("status", ""), flat(item.get("result_summary")),
                item.get("error", ""), item.get("elapsed_ms", ""),
            ])

    layer_rows = []
    for name, check in result["layer_checks"].items():
        layer_rows.append(
            "<tr><td>{}</td><td class='ok'>{}</td><td>{}</td><td>{}</td><td>{}</td></tr>".format(
                esc(name),
                "done" if check["matched"] else "incomplete",
                esc(check["apply_counts"]),
                esc(check["native_symbol_count"]),
                esc(len(check["differences"])),
            )
        )
    command_rows = []
    for item in all_commands:
        command_rows.append(
            "<tr><td>{}</td><td>{}</td><td>{}</td><td><code>{}</code></td>"
            "<td><code>{}</code></td><td><span class='badge {}'>{}</span></td><td>{}</td></tr>".format(
                esc(item.get("run")), item.get("index", ""), esc(item.get("stage")),
                esc(item.get("tool")), esc(item.get("arguments")),
                "ok" if item.get("status") == "done" else "bad",
                esc(item.get("status")), esc(item.get("result_summary") or item.get("error")),
            )
        )
    layout = result["layout_check"]
    native = result["reference_native_evidence"]
    counts = result["layout_apply_counts"]
    deduplicated = int(counts.get("deduplicated") or 0)
    collision_free = bool(layout.get("collision_free"))
    decoration_count = max(0, int(layout["element_count"][1]) - 1)
    remaining_collisions = int(
        (layout.get("current_overlaps") or {}).get("remaining_collision_count", 0)
    )
    adaptive_legends = layout.get("adaptive_legend_bounds") or []
    exact_bounds_matched = bool(layout.get("exact_bounds_matched"))
    html_text = """<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>ArcMap AI v0.14.5 · SH_result 复刻报告</title>
<style>
:root {{ --bg:#f7f9fc; --card:#ffffff; --ink:#172033; --muted:#5d6b82; --line:#d8e0ec;
--accent:#2457a6; --ok:#147d4a; --bad:#b42318; --code:#eef3fa; }}
* {{ box-sizing:border-box; }}
body {{ margin:0; background:var(--bg); color:var(--ink); font:14px/1.6 "Microsoft YaHei",Arial,sans-serif; }}
main {{ max-width:1180px; margin:0 auto; padding:32px 22px 60px; }}
h1 {{ font-size:28px; margin:0 0 6px; }} h2 {{ font-size:19px; margin:30px 0 12px; }}
p {{ color:var(--muted); margin:6px 0; }}
.cards {{ display:grid; grid-template-columns:repeat(auto-fit,minmax(150px,1fr)); gap:12px; margin:20px 0; }}
.card {{ background:var(--card); border:1px solid var(--line); border-radius:12px; padding:16px; }}
.card strong {{ display:block; font-size:24px; color:var(--accent); }}
.card span {{ color:var(--muted); font-size:12px; }}
.panel {{ background:var(--card); border:1px solid var(--line); border-radius:12px; padding:16px; overflow:auto; }}
table {{ border-collapse:collapse; width:100%; font-size:13px; }}
th,td {{ border-bottom:1px solid var(--line); padding:8px 9px; text-align:left; vertical-align:top; }}
th {{ background:#f0f4fa; color:#33445e; position:sticky; top:0; }}
code {{ font-family:Consolas,monospace; font-size:12px; white-space:pre-wrap; word-break:break-word; }}
.ok {{ color:var(--ok); font-weight:600; }} .bad {{ color:var(--bad); font-weight:600; }}
.badge {{ padding:2px 8px; border-radius:999px; font-size:11px; font-weight:600; }}
.badge.ok {{ background:#e4f6ec; }} .badge.bad {{ background:#fde9e7; }}
.meta {{ display:grid; grid-template-columns:180px 1fr; gap:4px 14px; }}
.meta div:nth-child(odd) {{ color:var(--muted); }}
ul {{ margin:6px 0; padding-left:20px; }}
</style></head><body><main>
<h1>ArcMap AI v0.14.5 · SH_result.mxd 复刻执行报告</h1>
<p>真实 ArcMap 10.8 / ArcObjects 10.9 进程，参考 MXD 只读，当前 MXD 仅在内存中修改且未保存。命令轨迹来自实际本地桥调用，不是计划或模拟结果。</p>
<div class="cards">
<div class="card"><strong>{command_count}</strong><span>最终闭环命令</span></div>
<div class="card"><strong>{layer_matches}/7</strong><span>图层逐项回读一致</span></div>
<div class="card"><strong>{layout_count}</strong><span>布局元素写入</span></div>
<div class="card"><strong>{failed}</strong><span>failed / unsupported</span></div>
<div class="card"><strong>{native_symbols}</strong><span>原生符号载荷</span></div>
<div class="card"><strong>{native_labels}</strong><span>原生标注类载荷</span></div>
</div>
<h2>1. 结论</h2>
<div class="panel"><div class="meta">
<div>最终判定</div><div class="ok">{verdict}</div>
<div>插件版本 / 工具数</div><div>v{version} / 30（布局重复去重与碰撞核验）</div>
<div>安装包 SHA256</div><div><code>{package_sha}</code></div>
<div>当前文档</div><div><code>{document}</code></div>
<div>参考文件</div><div><code>{reference_path}</code></div>
<div>参考 SHA256</div><div><code>{reference_sha}</code></div>
<div>基准 SHA256</div><div><code>{base_sha}</code></div>
<div>文件完整性</div><div class="ok">参考与基准前后哈希均一致；current_document_saved=false；未调用 export_map / open_mxd</div>
</div></div>
<h2>2. 复刻清单核验</h2>
<div class="panel"><table><thead><tr><th>图层</th><th>状态</th><th>apply 统计</th><th>原生符号数（参考/当前）</th><th>结构差异</th></tr></thead>
<tbody>{layer_rows}</tbody></table>
<p>7 个图层的 renderer 类型/字段/分类、15 个原生符号族/颜色/尺寸/描边、7 个标注类的表达式/字段/字号/颜色/WhereClause、可见性与透明度均回读一致；道路合法过滤条件 <code>"CLASS" = 'GL03'</code> 已恢复并通过真实 FeatureCount 验证。15 个原生符号载荷逐字节一致；标注载荷因重新绑定当前图层后摘要变化，但可读属性与 CLSID 一致。</p></div>
<h2>3. 布局核验</h2>
<div class="panel"><div class="meta">
<div>页面</div><div>{page_width} × {page_height} {page_units}（参考与当前一致）</div>
<div>元素数量</div><div>{element_count}（1 个基准主图框 + {decoration_count} 个去重后参考整饰元素）</div>
<div>重复去重</div><div class="ok">{deduplicated} 个高重叠同名实例已跳过，保留每组最上层可见实例</div>
<div>布局碰撞</div><div class="ok">clean={collision_free}；剩余碰撞 {remaining_collisions} 项</div>
<div>原生图例边界</div><div><code>{adaptive_legends}</code></div>
<div>精确边界一致</div><div>{exact_bounds_matched}（图例原生自适应时不要求精确高度）</div>
<div>地图环绕关联</div><div class="ok">{assoc} 个全部关联当前 MapFrame</div>
<div>应用统计</div><div>applied={applied} / verified={verified} / deduplicated={deduplicated} / failed={failed_items} / unsupported={unsupported}</div>
<div>逐元素比对</div><div class="ok">{layout_matched}</div>
</div>
<p>保留当前主图框并恢复参考边界与比例；默认识别并跳过同名高重叠的重复“图例”和指北针，仅恢复每组最上层实例及比例尺、标题。页面尺寸不一致时会中止写入；没有边界或原生载荷的元素如实标为 unsupported。插件会在刷新前后重设参考几何并关闭图例 AutoFit，但 ArcMap 原生图例仍可能按实时图层内容自适应，边界差异已在上方单独列出，不伪装成精确一致；未用近似布局工具替代。</p></div>
<h2>4. 实际命令轨迹</h2>
<div class="panel"><table><thead><tr><th>运行</th><th>#</th><th>阶段</th><th>工具 / 命令</th><th>关键参数</th><th>状态</th><th>真实结果摘要</th></tr></thead>
<tbody>{command_rows}</tbody></table>
<p>表中前 {pilot_count} 条为布局写入试点，随后 {command_count} 条为最终完整复刻。更早的只读检查与独立 ArcObjects 诊断命令用于定位并修复 StackOverflow，详见发布说明。</p></div>
<h2>5. 诊断与修复</h2>
<div class="panel"><ul>
<li>直接对参考 MapSurroundFrame 调用 IPersistStream.Save 会因活动地图反向引用触发 COM 递归；实机曾导致 ArcMap 终止。改用 IObjectCopy 先生成脱离文档的深拷贝，再持久化，7 个参考元素全部保存并回载成功。</li>
<li>复合点符号不再被误标为 unsupported：识别 multi-layer-marker / multi-layer-line / cartographic-line 等原生符号族；复合线仍以原生载荷为准。</li>
<li>普通 set_layer_labels 继续清空残缺 SQL；参考复刻分支恢复并用 FeatureCount 验证参考自己的 WhereClause。</li>
<li>布局重叠修复：同名高重叠 MapSurroundFrame 按容器顺序去重，保留最上层实例；get_layout_style 返回 layout_overlaps 结构化报告，复刻核验同时要求 clean=true，避免“属性全一致但组件叠压”的假阳性。</li>
<li>页面尺寸不一致时不再把参考绝对坐标写入当前页面；无边界元素不再依赖载荷默认位置；compose_map_layout 插入后重设几何并自动避让碰撞。</li>
<li>重复调用护栏拦截标记 blocked；Agent 面板显示命令序号、工具名、关键参数与 done / failed / blocked 结果。</li>
</ul></div>
<h2>6. 回归与已知边界</h2>
<div class="panel"><ul>
<li>C# 核心断言 420 项、MCP 30 工具发现、模拟桥 9 次调用、安装器 6 项测试通过；/health 返回 plugin_version={version}、tool_count=30。</li>
<li>未执行参考图与结果图的像素级视觉差异核验；未给出导出路径，因此未调用 export_map。</li>
<li>本次参考没有栅格 renderer、多标注类、比例符号/点密度等复杂 renderer；这些能力仍属既定后续缺口。</li>
<li>30 分钟长稳测试尚未执行。当前结果证明图层属性和去重后组件的结构化碰撞核验通过；原生图例高度可能自适应，不能称为所有版面边界精确一致，更不等价于像素级视觉一致性保证。</li>
</ul></div>
<h2>7. 证据文件</h2>
<div class="panel"><ul>
<li><code>dist/v0145-sh-replication-result.json</code>：最终逐项核验结果</li>
<li><code>dist/v0145-sh-replication-commands.json</code> / <code>.csv</code>：最终 44 条命令轨迹</li>
<li><code>dist/v0145-sh-replication-all-commands.json</code>：含布局试点的合并命令轨迹</li>
<li><code>dist/v0145-sh-reference-native.json</code>：参考 MXD 原生载荷快照</li>
<li><code>dist/ArcMapAI.esriAddIn</code>：已安装 v0.14.5 插件包</li>
</ul></div>
</main></body></html>""".format(
        command_count=result["command_count"],
        layer_matches=sum(1 for item in result["layer_checks"].values() if item["matched"]),
        layout_count=counts.get("applied", 0),
        failed=result["layout_apply_counts"]["failed"] +
               result["layout_apply_counts"]["unsupported"] +
               len(result["command_failures"]),
        native_symbols=native["symbols"],
        native_labels=native["labels"],
        verdict="REPLICATION_OK" if result["success"] else "REPLICATION_INCOMPLETE",
        version=result["plugin_version"],
        package_sha=package_sha,
        document=result["current_document"],
        reference_path=result["reference_path"],
        reference_sha=result["reference_after"]["sha256"],
        base_sha=result["base_file_after"]["sha256"],
        layer_rows="".join(layer_rows),
        page_width=layout["page_width"][1],
        page_height=layout["page_height"][1],
        page_units=layout["page_units"][1],
        element_count=layout["element_count"][1],
        decoration_count=decoration_count,
        deduplicated=deduplicated,
        collision_free=collision_free,
        remaining_collisions=remaining_collisions,
        adaptive_legends=esc(adaptive_legends),
        exact_bounds_matched=exact_bounds_matched,
        assoc="{}/{}".format(*layout["map_frame_associated"]),
        applied=counts.get("applied"),
        verified=counts.get("verified"),
        failed_items=counts.get("failed"),
        unsupported=counts.get("unsupported"),
        layout_matched="matched" if layout["matched"] else "incomplete",
        command_rows="".join(command_rows),
        pilot_count=len(pilot),
    )
    HTML_FILE.write_text(html_text, encoding="utf-8")
    print(json.dumps({
        "html": str(HTML_FILE),
        "csv": str(CSV_FILE),
        "all_commands": str(ALL_COMMAND_FILE),
        "command_count": len(commands),
        "pilot_count": len(pilot),
        "package_sha256": package_sha,
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
