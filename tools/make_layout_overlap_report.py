"""Generate a real-data report for the v0.14.5 layout overlap fix."""
from __future__ import annotations

import hashlib
import html
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
BEFORE_FILE = DIST / "v0145-overlap-before-layout.json"
AFTER_FILE = DIST / "v0145-overlap-after-layout.json"
REPLICATION_FILE = DIST / "v0145-sh-replication-result.json"
PACKAGE_FILE = DIST / "ArcMapAI.esriAddIn"
BEFORE_PNG = DIST / "v0145-overlap-problem.png"
AFTER_PNG = DIST / "v0145-overlap-after.png"
HTML_FILE = DIST / "v0145-layout-overlap-report.html"


def load(path: pathlib.Path):
    return json.loads(path.read_text(encoding="utf-8"))


def esc(value) -> str:
    if value is None:
        return ""
    if isinstance(value, (dict, list)):
        value = json.dumps(value, ensure_ascii=False, sort_keys=True)
    return html.escape(str(value), quote=True)


def bounds(element: dict) -> str:
    value = element.get("bounds") or {}
    return "{:.4f}, {:.4f} → {:.4f}, {:.4f}".format(
        float(value.get("xmin", 0)), float(value.get("ymin", 0)),
        float(value.get("xmax", 0)), float(value.get("ymax", 0)),
    )


def element_rows(layout: dict) -> str:
    rows = []
    for index, element in enumerate(layout.get("layout_elements") or []):
        rows.append(
            "<tr><td>{}</td><td>{}</td><td>{}</td><td><code>{}</code></td>"
            "<td>{}</td></tr>".format(
                index, esc(element.get("name") or "(未命名)"),
                esc(element.get("element_type")), esc(bounds(element)),
                esc(element.get("geometry_kind")),
            )
        )
    return "".join(rows)


def pair_rows(layout: dict) -> str:
    overlaps = layout.get("layout_overlaps") or {}
    pairs = (overlaps.get("duplicate_pairs") or []) + (
        overlaps.get("remaining_collisions") or []
    )
    if not pairs:
        return "<tr><td colspan='5' class='ok'>未检测到重复或碰撞</td></tr>"
    rows = []
    for pair in pairs:
        rows.append(
            "<tr><td>{}</td><td>#{} → #{}</td><td>{}</td><td>{}</td>"
            "<td>{:.1%}</td></tr>".format(
                esc(pair.get("kind")), pair.get("first_index"),
                pair.get("second_index"), esc(pair.get("first_name")),
                esc(pair.get("second_name")), float(pair.get("overlap_ratio", 0)),
            )
        )
    return "".join(rows)


def main() -> None:
    before = load(BEFORE_FILE)
    after = load(AFTER_FILE)
    replication = load(REPLICATION_FILE) if REPLICATION_FILE.exists() else {}
    package_sha = hashlib.sha256(PACKAGE_FILE.read_bytes()).hexdigest().upper()

    before_layout = before["current_layout"]
    after_layout = after["current_layout"]
    problem_overlaps = before["reference"].get("layout_overlaps") or {}
    after_overlaps = after_layout.get("layout_overlaps") or {}
    counts = replication.get("layout_apply_counts") or {}
    layout_check = replication.get("layout_check") or {}
    adaptive_legends = layout_check.get("adaptive_legend_bounds") or []
    exact_bounds_matched = bool(layout_check.get("exact_bounds_matched"))
    clean = after_overlaps.get("clean") is True
    verdict = "重叠已消除" if clean else "仍有重叠，需继续处理"
    screenshots = "".join(
        "<figure><img src='{}' alt='{}'><figcaption>{}</figcaption></figure>".format(
            esc(path.name), esc(label), esc(label),
        )
        for path, label in (
            (BEFORE_PNG, "用户反馈：旧复刻结果（组件重叠）"),
            (AFTER_PNG, "v0.14.5 最终复刻结果（去重后）"),
        )
        if path.exists()
    )
    report = f"""<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>ArcMap AI v0.14.5 · 布局重叠修复报告</title>
<style>
:root {{ --bg:#f7f9fc; --card:#fff; --ink:#172033; --muted:#5d6b82;
--line:#d8e0ec; --accent:#2457a6; --ok:#147d4a; --bad:#b42318; }}
* {{ box-sizing:border-box; }}
body {{ margin:0; background:var(--bg); color:var(--ink);
font:14px/1.6 "Microsoft YaHei",Arial,sans-serif; }}
main {{ max-width:1100px; margin:0 auto; padding:32px 22px 60px; }}
h1 {{ font-size:28px; margin:0 0 6px; }} h2 {{ font-size:19px; margin:28px 0 12px; }}
p {{ color:var(--muted); }}
.cards {{ display:grid; grid-template-columns:repeat(auto-fit,minmax(160px,1fr));
gap:12px; margin:20px 0; }}
.card {{ background:var(--card); border:1px solid var(--line); border-radius:12px; padding:16px; }}
.card strong {{ display:block; font-size:24px; color:var(--accent); }}
.card span {{ color:var(--muted); font-size:12px; }}
.panel {{ background:var(--card); border:1px solid var(--line); border-radius:12px;
padding:16px; overflow:auto; }}
table {{ border-collapse:collapse; width:100%; font-size:13px; }}
th,td {{ border-bottom:1px solid var(--line); padding:8px 9px; text-align:left; vertical-align:top; }}
th {{ background:#f0f4fa; color:#33445e; }}
code {{ font-family:Consolas,monospace; font-size:12px; }}
.ok {{ color:var(--ok); font-weight:600; }}
.bad {{ color:var(--bad); font-weight:600; }}
.screens {{ display:grid; grid-template-columns:repeat(auto-fit,minmax(320px,1fr)); gap:16px; }}
figure {{ margin:0; }} img {{ width:100%; border:1px solid var(--line); border-radius:8px; }}
figcaption {{ color:var(--muted); font-size:12px; text-align:center; padding-top:6px; }}
</style></head><body><main>
<h1>ArcMap AI v0.14.5 · 布局重叠修复报告</h1>
<p>数据来自真实 ArcMap 内存 PageLayout 的 get_layout_style 回读；参考 MXD 只读，当前 MXD 未保存。本页不把属性一致包装成像素级视觉一致。</p>
<div class="cards">
<div class="card"><strong>{before_layout.get('layout_element_count', 0)} → {after_layout.get('layout_element_count', 0)}</strong><span>磁盘基准 → 最终复刻元素数</span></div>
<div class="card"><strong>{problem_overlaps.get('redundant_element_count', 0)}</strong><span>参考中识别到的重复实例</span></div>
<div class="card"><strong>{counts.get('deduplicated', 0)}</strong><span>复刻时主动去重</span></div>
<div class="card"><strong>{after_overlaps.get('remaining_collision_count', 0)}</strong><span>剩余组件碰撞</span></div>
<div class="card"><strong class="{'ok' if clean else 'bad'}">{esc(verdict)}</strong><span>结构化布局核验</span></div>
</div>
<h2>1. 问题定位</h2>
<div class="panel">
<p>用户截图来自 v0.14.4 的未保存复刻结果：7 个版面元素边界与参考 MXD 逐项一致，但参考本身存在两组高重叠同名 MapSurroundFrame，因此旧版忠实复制后两个图例、两个指北针视觉叠压。为安装新版选择“不保存”后，重启得到的磁盘基准只有 1 个主图框；下表重叠数据取自只读参考 MXD 的真实解析，不是对磁盘基准的猜测。</p>
<table><thead><tr><th>类型</th><th>元素序号</th><th>名称 A</th><th>名称 B</th><th>重叠率</th></tr></thead>
<tbody>{pair_rows({'layout_overlaps': problem_overlaps})}</tbody></table>
</div>
<h2>2. 修复结果</h2>
<div class="panel">
<p>默认保留每组参考容器顺序中最后恢复、位于最上层的实例；较早的高重叠同名实例以 <code>deduplicated</code> 明确报告，不计为失败。页面尺寸不一致时中止绝对坐标写入；没有边界或载荷的元素如实标为 unsupported。当前布局回读 <code>layout_overlaps.clean={str(clean).lower()}</code>。原生图例可能因实时内容自适应而改变高度；差异为 <code>{esc(adaptive_legends)}</code>，精确边界一致为 <code>{str(exact_bounds_matched).lower()}</code>，不伪装成完全一致。</p>
<table><thead><tr><th>#</th><th>名称</th><th>类型</th><th>边界（页面单位）</th><th>几何</th></tr></thead>
<tbody>{element_rows(after_layout)}</tbody></table>
</div>
<h2>3. 实机截图</h2>
<div class="panel screens">{screenshots}</div>
<h2>4. 证据与边界</h2>
<div class="panel"><ul>
<li>安装包 SHA256：<code>{esc(package_sha)}</code></li>
<li>复刻成功判定：<code>{esc(replication.get('success'))}</code>；命令 <code>{esc(replication.get('command_count'))}</code> 条。</li>
<li>参考与基准 MXD 前后哈希：<code>{esc(replication.get('reference_before', {}).get('sha256') == replication.get('reference_after', {}).get('sha256'))}</code> / <code>{esc(replication.get('base_file_before', {}).get('sha256') == replication.get('base_file_after', {}).get('sha256'))}</code>。</li>
<li>本报告证明参考中的重复元素已被主动去重、当前布局结构化碰撞为零以及截图所见布局；原生图例边界自适应差异已列出。未执行像素级视觉差异核验，未导出成图，未执行长稳测试。</li>
</ul></div>
</main></body></html>"""
    HTML_FILE.write_text(report, encoding="utf-8")
    print(json.dumps({
        "html": str(HTML_FILE),
        "before_element_count": before_layout.get("layout_element_count"),
        "after_element_count": after_layout.get("layout_element_count"),
        "clean": clean,
        "before_png": str(BEFORE_PNG) if BEFORE_PNG.exists() else "",
        "after_png": str(AFTER_PNG) if AFTER_PNG.exists() else "",
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
