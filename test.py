from __future__ import annotations

import pathlib
import subprocess
import sys

from build import find_msbuild

ROOT = pathlib.Path(__file__).resolve().parent
PROJECT = ROOT / "tests" / "CoreTests" / "CoreTests.csproj"
EXE = ROOT / "tests" / "CoreTests" / "bin" / "Release" / "CoreTests.exe"


def main() -> int:
    msbuild = find_msbuild()
    command = [
        str(msbuild),
        str(PROJECT),
        "/t:Rebuild",
        "/p:Configuration=Release",
        "/v:minimal",
    ]
    print(f"MSBuild: {msbuild}")
    subprocess.run(command, check=True)
    if not EXE.is_file():
        print(f"测试可执行文件不存在: {EXE}", file=sys.stderr)
        return 1
    return subprocess.run([str(EXE)], check=False).returncode


if __name__ == "__main__":
    raise SystemExit(main())
