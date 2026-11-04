from __future__ import annotations

import pathlib
import subprocess
import xml.etree.ElementTree as ET
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent
PROJECT = ROOT / "src" / "ArcMapAI" / "ArcMapAI.csproj"
MSBUILD = pathlib.Path(r"C:\Windows\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe")
DIST = ROOT / "dist"


def main() -> None:
    if not MSBUILD.exists():
        raise SystemExit(f"未找到 .NET Framework 编译器: {MSBUILD}")
    namespace = {"m": "http://schemas.microsoft.com/developer/msbuild/2003"}
    project = ET.parse(PROJECT)
    properties = {
        "ArcGisDesktopDir": "E:\\ArcGIS\\Desktop10.8\\",
        "ArcObjectsGacRoot": r"C:\Windows\Microsoft.NET\assembly\GAC_MSIL",
        "ArcObjectsVersion": "10.9.0.0",
        "ArcObjectsToken": "8fc3cc631e44ad86",
    }
    missing = []
    for item in project.findall(".//m:HintPath", namespace):
        path = item.text or ""
        for key, value in properties.items():
            path = path.replace(f"$({key})", value)
        if "$(" in path or not pathlib.Path(path).exists():
            missing.append(path)
    if missing:
        raise SystemExit("以下 ArcObjects 引用不存在，请检查安装路径和项目配置：\n" + "\n".join(missing))
    subprocess.run([
        str(MSBUILD), str(PROJECT), "/t:Rebuild", "/p:Configuration=Release",
        "/p:Platform=x86", "/v:minimal",
    ], check=True)
    output = PROJECT.parent / "bin" / "Release"
    assembly = output / "ArcMapAI.dll"
    config = output / "Config.esriaddinx"
    if not assembly.exists() or not config.exists():
        raise SystemExit("编译结束但缺少 ArcMapAI.dll 或 Config.esriaddinx。")
    DIST.mkdir(exist_ok=True)
    package = DIST / "ArcMapAI.esriAddIn"
    temporary = DIST / "ArcMapAI.esriAddIn.tmp"
    with zipfile.ZipFile(temporary, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.write(config, "Config.xml")
        archive.write(assembly, "Install/ArcMapAI.dll")
    with zipfile.ZipFile(temporary) as archive:
        bad = archive.testzip()
        if bad:
            raise SystemExit(f"插件包校验失败: {bad}")
        if set(archive.namelist()) != {"Config.xml", "Install/ArcMapAI.dll"}:
            raise SystemExit("插件包目录结构不符合 ArcGIS Add-in 规范。")
    temporary.replace(package)
    print(f"插件已生成: {package}")
    print("关闭 ArcMap 后双击安装，再重新启动 ArcMap。")


if __name__ == "__main__":
    main()
