from __future__ import annotations

import argparse
import hashlib
import os
import pathlib
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent
PROJECT = ROOT / "src" / "ArcMapAI" / "ArcMapAI.csproj"
CONFIG = ROOT / "src" / "ArcMapAI" / "Config.esriaddinx"
INFO = ROOT / "src" / "ArcMapAI" / "ArcMapAIInfo.cs"
DIST = ROOT / "dist"
ADDIN_ID = "{8E71146D-22AF-4A2E-98D8-8916F5D35F9A}"

NS = {"m": "http://schemas.microsoft.com/developer/msbuild/2003"}


def _windows_registry_value(key: str, value: str) -> str | None:
    if os.name != "nt":
        return None
    try:
        import winreg

        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, key) as handle:
            raw, _ = winreg.QueryValueEx(handle, value)
            return str(raw)
    except Exception:
        return None


def find_msbuild(explicit: str | None = None) -> pathlib.Path:
    candidates = [
        explicit,
        os.environ.get("MSBUILD_EXE"),
        str(pathlib.Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET" / "Framework" / "v4.0.30319" / "MSBuild.exe"),
        str(pathlib.Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "MSBuild.exe"),
    ]
    for candidate in candidates:
        if candidate and pathlib.Path(candidate).is_file():
            return pathlib.Path(candidate)
    raise RuntimeError(
        "未找到 .NET Framework 4.x MSBuild。请设置环境变量 MSBUILD_EXE，或传入 --msbuild。"
    )


def find_arcgis_desktop(explicit: str | None = None) -> pathlib.Path:
    candidates = [
        explicit,
        os.environ.get("ARCGIS_DESKTOP_DIR"),
        _windows_registry_value(r"SOFTWARE\WOW6432Node\ESRI\Desktop10.8", "InstallDir"),
        _windows_registry_value(r"SOFTWARE\ESRI\Desktop10.8", "InstallDir"),
    ]
    for candidate in candidates:
        if not candidate:
            continue
        path = pathlib.Path(candidate).expanduser()
        if (path / "bin" / "ESRI.ArcGIS.Desktop.AddIns.dll").is_file():
            return path

    # Last-resort defaults used by previous versions. This keeps old machines working,
    # while registry/environment discovery handles new machines.
    for candidate in (
        r"C:\Program Files (x86)\ArcGIS\Desktop10.8",
        r"C:\Program Files\ArcGIS\Desktop10.8",
        r"D:\ArcGIS\Desktop10.8",
        r"E:\ArcGIS\Desktop10.8",
    ):
        path = pathlib.Path(candidate)
        if (path / "bin" / "ESRI.ArcGIS.Desktop.AddIns.dll").is_file():
            return path
    raise RuntimeError(
        "未找到 ArcGIS Desktop 10.8。请设置 ARCGIS_DESKTOP_DIR 或传入 --arcgis-dir。"
    )


def _version_key(value: str) -> tuple[int, ...]:
    return tuple(int(part) if part.isdigit() else 0 for part in value.split("."))


def find_arcobjects(explicit_gac: str | None = None) -> tuple[pathlib.Path, str, str]:
    gac_root = pathlib.Path(
        explicit_gac
        or os.environ.get("ARCOBJECTS_GAC_ROOT")
        or r"C:\Windows\Microsoft.NET\assembly\GAC_MSIL"
    )
    carto_root = gac_root / "ESRI.ArcGIS.Carto"
    if not carto_root.is_dir():
        raise RuntimeError(f"未找到 ArcObjects PIA GAC 目录: {carto_root}")
    pattern = re.compile(r"^v4\.0_(?P<version>[^_]+)__(?P<token>[0-9a-fA-F]{16})$")
    entries = []
    for folder in carto_root.iterdir():
        if not folder.is_dir():
            continue
        match = pattern.match(folder.name)
        if match:
            entries.append((match.group("version"), match.group("token").lower()))
    if not entries:
        raise RuntimeError(f"在 {carto_root} 下没有可用的 ArcObjects PIA 版本目录。")

    requested_version = os.environ.get("ARCOBJECTS_VERSION")
    requested_token = os.environ.get("ARCOBJECTS_TOKEN")
    filtered = [
        item
        for item in entries
        if (not requested_version or item[0] == requested_version)
        and (not requested_token or item[1] == requested_token.lower())
    ]
    if not filtered:
        raise RuntimeError("指定或探测到的 ArcObjects PIA 版本与 GAC 不匹配。")
    version, token = max(filtered, key=lambda item: _version_key(item[0]))
    return gac_root, version, token


def source_version() -> str:
    text = INFO.read_text(encoding="utf-8")
    match = re.search(r'\bVersion\s*=\s*"([^"]+)"', text)
    if not match:
        raise RuntimeError(f"无法从 {INFO} 读取版本常量。")
    return match.group(1)


def config_version() -> str:
    root = ET.parse(CONFIG).getroot()
    node = root.find("{http://schemas.esri.com/Desktop/AddIns}Version")
    if node is None or not (node.text or "").strip():
        raise RuntimeError("Config.esriaddinx 缺少 Version。")
    return node.text.strip()


def resolve_hint_paths(project: ET.Element, properties: dict[str, str]) -> list[str]:
    missing = []
    for item in project.findall(".//m:HintPath", NS):
        path = item.text or ""
        for key, value in properties.items():
            path = path.replace(f"$({key})", value)
        if "$(" in path or not pathlib.Path(path).is_file():
            missing.append(path)
    return missing


def main() -> None:
    parser = argparse.ArgumentParser(description="构建 ArcMap AI Add-in")
    parser.add_argument("--msbuild", help="MSBuild.exe 路径")
    parser.add_argument("--arcgis-dir", help="ArcGIS Desktop 10.8 安装目录")
    parser.add_argument("--gac-root", help="ArcObjects PIA GAC 根目录")
    parser.add_argument("--skip-rebuild", action="store_true", help="仅打包已有输出")
    args = parser.parse_args()

    package_version = source_version()
    configured_version = config_version()
    if package_version != configured_version:
        raise SystemExit(
            "版本不一致：ArcMapAIInfo.cs 为 "
            f"{package_version}，Config.esriaddinx 为 {configured_version}。"
        )

    msbuild = find_msbuild(args.msbuild)
    desktop = find_arcgis_desktop(args.arcgis_dir).resolve()
    gac_root, arcobjects_version, arcobjects_token = find_arcobjects(args.gac_root)
    desktop_with_slash = str(desktop).rstrip("\\/") + "\\"
    properties = {
        "ArcGisDesktopDir": desktop_with_slash,
        "ArcObjectsGacRoot": str(gac_root),
        "ArcObjectsVersion": arcobjects_version,
        "ArcObjectsToken": arcobjects_token,
    }
    print(f"Version      : {package_version}")
    print(f"ArcGIS       : {desktop_with_slash}")
    print(f"ArcObjects   : {arcobjects_version} / {arcobjects_token}")
    print(f"MSBuild      : {msbuild}")

    project = ET.parse(PROJECT)
    missing = resolve_hint_paths(project, properties)
    if missing:
        raise SystemExit("以下 ArcObjects 引用不存在，请检查安装路径和项目配置：\n" + "\n".join(missing))

    if not args.skip_rebuild:
        command = [
            str(msbuild),
            str(PROJECT),
            "/t:Rebuild",
            "/p:Configuration=Release",
            "/p:Platform=x86",
            "/v:minimal",
        ]
        for key, value in properties.items():
            command.append(f"/p:{key}={value}")
        subprocess.run(command, check=True)

    output = PROJECT.parent / "bin" / "Release"
    assembly = output / "ArcMapAI.dll"
    output_config = output / "Config.esriaddinx"
    if not assembly.is_file() or not output_config.is_file():
        raise SystemExit("编译结束但缺少 ArcMapAI.dll 或 Config.esriaddinx。")

    built_root = ET.parse(output_config).getroot()
    built_version_node = built_root.find("{http://schemas.esri.com/Desktop/AddIns}Version")
    built_version = (built_version_node.text or "").strip() if built_version_node is not None else ""
    built_id_node = built_root.find("{http://schemas.esri.com/Desktop/AddIns}AddInID")
    built_id = (built_id_node.text or "").strip() if built_id_node is not None else ""
    if built_version != package_version:
        raise SystemExit(f"输出 Config.xml 版本 {built_version} 与源码版本 {package_version} 不一致。")
    if built_id != ADDIN_ID:
        raise SystemExit(f"输出 AddInID 与预期不一致: {built_id}")

    DIST.mkdir(exist_ok=True)
    package = DIST / "ArcMapAI.esriAddIn"
    temporary = DIST / "ArcMapAI.esriAddIn.tmp"
    with zipfile.ZipFile(temporary, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.write(output_config, "Config.xml")
        archive.write(assembly, "Install/ArcMapAI.dll")
    with zipfile.ZipFile(temporary) as archive:
        bad = archive.testzip()
        if bad:
            raise SystemExit(f"插件包校验失败: {bad}")
        if set(archive.namelist()) != {"Config.xml", "Install/ArcMapAI.dll"}:
            raise SystemExit("插件包目录结构不符合 ArcGIS Add-in 规范。")
        packaged_config = ET.fromstring(archive.read("Config.xml"))
        packaged_version = packaged_config.find("{http://schemas.esri.com/Desktop/AddIns}Version")
        if packaged_version is None or (packaged_version.text or "").strip() != package_version:
            raise SystemExit("插件包内的 Config.xml 版本不正确。")
    temporary.replace(package)
    digest = hashlib.sha256(package.read_bytes()).hexdigest()
    print(f"插件已生成  : {package}")
    print(f"SHA256      : {digest}")
    print("关闭 ArcMap 后运行 python install.py install，再重新启动 ArcMap。")


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"构建失败: {exc}", file=sys.stderr)
        raise SystemExit(1)
