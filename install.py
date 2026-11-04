from __future__ import annotations

import argparse
import datetime as dt
import hashlib
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent
DEFAULT_PACKAGE = ROOT / "dist" / "ArcMapAI.esriAddIn"
ADDIN_ID = "{8E71146D-22AF-4A2E-98D8-8916F5D35F9A}"
CONFIG_NS = "{http://schemas.esri.com/Desktop/AddIns}"


def local_app_data() -> pathlib.Path:
    return pathlib.Path(os.environ.get("LOCALAPPDATA", pathlib.Path.home() / "AppData" / "Local"))


def personal_folder() -> pathlib.Path:
    if os.name == "nt":
        try:
            import winreg

            key = r"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, key) as handle:
                value, _ = winreg.QueryValueEx(handle, "Personal")
                return pathlib.Path(os.path.expandvars(value))
        except Exception:
            pass
    for candidate in (pathlib.Path.home() / "Documents", pathlib.Path.home() / "OneDrive" / "文档"):
        if candidate.exists():
            return candidate
    return pathlib.Path.home() / "Documents"


def install_target() -> pathlib.Path:
    return personal_folder() / "ArcGIS" / "AddIns" / "Desktop10.8" / ADDIN_ID / "ArcMapAI.esriAddIn"


def backup_root() -> pathlib.Path:
    return local_app_data() / "ArcMapAI" / "backups"


def contains_process(output: bytes, image_name: str = "ArcMap.exe") -> bool:
    """Return True when tasklist output contains the executable name."""
    return image_name.lower().encode("ascii") in (output or b"").lower()


def arcmap_running() -> bool:
    if os.name != "nt":
        return False
    try:
        result = subprocess.run(
            ["tasklist", "/FI", "IMAGENAME eq ArcMap.exe", "/NH"],
            capture_output=True,
            check=False,
        )
        return contains_process(result.stdout)
    except Exception:
        return False


def addin_info(package: pathlib.Path) -> dict[str, str]:
    if not package.is_file():
        raise RuntimeError(f"插件包不存在: {package}")
    try:
        with zipfile.ZipFile(package) as archive:
            names = set(archive.namelist())
            if names != {"Config.xml", "Install/ArcMapAI.dll"}:
                raise RuntimeError(f"插件包结构不正确: {sorted(names)}")
            root = ET.fromstring(archive.read("Config.xml"))
            version = root.find(CONFIG_NS + "Version")
            addin_id = root.find(CONFIG_NS + "AddInID")
            if version is None or addin_id is None:
                raise RuntimeError("插件包 Config.xml 缺少版本或 AddInID。")
            if (addin_id.text or "").strip() != ADDIN_ID:
                raise RuntimeError(f"插件包 AddInID 不匹配: {(addin_id.text or '').strip()}")
            digest = hashlib.sha256(package.read_bytes()).hexdigest()
            return {"version": (version.text or "").strip(), "sha256": digest}
    except zipfile.BadZipFile as exc:
        raise RuntimeError(f"不是有效的插件包: {package}") from exc


def backup_current(reason: str) -> pathlib.Path | None:
    target = install_target()
    if not target.is_file():
        return None
    try:
        info = addin_info(target)
        version = info["version"]
    except Exception:
        version = "unknown"
    stamp = dt.datetime.now().strftime("%Y%m%d-%H%M%S")
    destination = backup_root() / f"ArcMapAI-{version}-{stamp}-{reason}.esriAddIn"
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(target, destination)
    if hashlib.sha256(target.read_bytes()).hexdigest() != hashlib.sha256(destination.read_bytes()).hexdigest():
        raise RuntimeError("备份校验失败，未覆盖现有插件。")
    return destination


def copy_atomic(source: pathlib.Path, target: pathlib.Path) -> None:
    target.parent.mkdir(parents=True, exist_ok=True)
    fd, temporary = tempfile.mkstemp(prefix="ArcMapAI-", suffix=".tmp", dir=str(target.parent))
    os.close(fd)
    temp_path = pathlib.Path(temporary)
    try:
        shutil.copy2(source, temp_path)
        if hashlib.sha256(source.read_bytes()).hexdigest() != hashlib.sha256(temp_path.read_bytes()).hexdigest():
            raise RuntimeError("复制后的插件包校验失败。")
        os.replace(temp_path, target)
    finally:
        if temp_path.exists():
            temp_path.unlink()


def command_status(args: argparse.Namespace) -> int:
    target = install_target()
    package = pathlib.Path(args.package).resolve()
    print(f"ArcGIS 插件目录 : {target.parent}")
    print(f"当前安装        : {'存在' if target.is_file() else '未安装'} ({target})")
    if target.is_file():
        try:
            print(f"已安装版本      : v{addin_info(target)['version']}")
        except Exception as exc:
            print(f"已安装版本      : 无法读取 ({exc})")
    try:
        info = addin_info(package)
        print(f"待安装包版本    : v{info['version']}  [{info['sha256'][:16]}]")
    except Exception as exc:
        print(f"待安装包        : {exc}")
    print(f"ArcMap 进程     : {'运行中' if arcmap_running() else '未运行'}")
    backups = sorted(backup_root().glob("*.esriAddIn"), key=lambda p: p.stat().st_mtime, reverse=True)
    print(f"可用备份        : {len(backups)}")
    for backup in backups[:5]:
        print(f"  - {backup.name}")
    return 0


def command_install(args: argparse.Namespace) -> int:
    package = pathlib.Path(args.package).resolve()
    info = addin_info(package)
    target = install_target()
    print(f"准备安装 v{info['version']} -> {target}")
    print(f"包 SHA256: {info['sha256']}")
    if args.dry_run:
        print("DRY-RUN：已校验插件包和目录，不写入文件。")
        return 0
    if arcmap_running():
        print("ArcMap 正在运行。请先保存文档并关闭 ArcMap，再执行安装。", file=sys.stderr)
        return 2
    backup = backup_current("before-install")
    if backup:
        print(f"已备份旧版本: {backup}")
    copy_atomic(package, target)
    installed = addin_info(target)
    if installed["sha256"] != info["sha256"]:
        raise RuntimeError("安装后的校验值不一致。")
    print(f"安装完成: v{installed['version']}")
    print("请重新启动 ArcMap，并在 ArcMap AI 面板标题旁确认版本号。")
    return 0


def command_rollback(args: argparse.Namespace) -> int:
    if arcmap_running() and not args.dry_run:
        print("ArcMap 正在运行。请先保存文档并关闭 ArcMap，再执行回滚。", file=sys.stderr)
        return 2
    if args.backup:
        candidate = pathlib.Path(args.backup).resolve()
    else:
        backups = sorted(backup_root().glob("*.esriAddIn"), key=lambda p: p.stat().st_mtime, reverse=True)
        if not backups:
            print(f"没有可用备份: {backup_root()}", file=sys.stderr)
            return 1
        candidate = backups[0]
    info = addin_info(candidate)
    print(f"准备回滚 v{info['version']} <- {candidate}")
    if args.dry_run:
        print("DRY-RUN：已校验备份，不写入文件。")
        return 0
    backup = backup_current("before-rollback")
    if backup:
        print(f"已保存当前版本: {backup}")
    copy_atomic(candidate, install_target())
    print(f"回滚完成: v{info['version']}")
    print("请重新启动 ArcMap 确认版本。")
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="ArcMap AI 安装、备份与回滚")
    sub = parser.add_subparsers(dest="command", required=True)

    def common(name: str, help_text: str) -> argparse.ArgumentParser:
        command = sub.add_parser(name, help=help_text)
        command.add_argument("--package", default=str(DEFAULT_PACKAGE), help="插件包路径")
        command.add_argument("--dry-run", action="store_true", help="只校验，不写入")
        return command

    common("status", "检查已安装版本、包和 ArcMap 状态")
    common("install", "备份现有插件并安装新包")
    rollback = common("rollback", "恢复最近一次或指定的备份")
    rollback.add_argument("--backup", help="指定备份文件；省略则使用最新备份")
    return parser


def main() -> int:
    parser = build_parser()
    args = parser.parse_args()
    try:
        if args.command == "status":
            return command_status(args)
        if args.command == "install":
            return command_install(args)
        if args.command == "rollback":
            return command_rollback(args)
        parser.error("未知命令")
        return 1
    except Exception as exc:
        print(f"操作失败: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
