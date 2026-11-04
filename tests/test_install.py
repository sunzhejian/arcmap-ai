from __future__ import annotations

import pathlib
import sys
import tempfile
import unittest
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

import build  # noqa: E402
import install  # noqa: E402

ADDIN_ID = "{8E71146D-22AF-4A2E-98D8-8916F5D35F9A}"


def make_package(path: pathlib.Path, version: str = "9.9.9", addin_id: str = ADDIN_ID) -> None:
    config = f"""<?xml version="1.0" encoding="utf-8"?>
<ESRI.Configuration xmlns="http://schemas.esri.com/Desktop/AddIns">
  <AddInID>{addin_id}</AddInID>
  <Version>{version}</Version>
</ESRI.Configuration>
"""
    with zipfile.ZipFile(path, "w") as archive:
        archive.writestr("Config.xml", config)
        archive.writestr("Install/ArcMapAI.dll", b"fake-dll")


class InstallerTests(unittest.TestCase):
    def test_process_output_case_insensitive(self) -> None:
        self.assertTrue(install.contains_process(b"\r\nArcMap.exe  55548 Console\r\n"))
        self.assertTrue(install.contains_process(b"\r\narcmap.exe  1 Console\r\n"))
        self.assertFalse(install.contains_process(b"INFO: No tasks are running\r\n"))

    def test_parse_addin_package(self) -> None:
        with tempfile.TemporaryDirectory(prefix="arcmap-ai-installer-") as temp:
            package = pathlib.Path(temp) / "ArcMapAI.esriAddIn"
            make_package(package, "0.10.1")
            info = install.addin_info(package)
            self.assertEqual(info["version"], "0.10.1")
            self.assertEqual(len(info["sha256"]), 64)

    def test_rejects_wrong_addin_id(self) -> None:
        with tempfile.TemporaryDirectory(prefix="arcmap-ai-installer-") as temp:
            package = pathlib.Path(temp) / "bad.esriAddIn"
            make_package(package, "0.10.1", "{00000000-0000-0000-0000-000000000000}")
            with self.assertRaises(RuntimeError):
                install.addin_info(package)

    def test_rejects_unexpected_zip_layout(self) -> None:
        with tempfile.TemporaryDirectory(prefix="arcmap-ai-installer-") as temp:
            package = pathlib.Path(temp) / "bad.esriAddIn"
            with zipfile.ZipFile(package, "w") as archive:
                archive.writestr("Config.xml", "<ESRI.Configuration/>")
                archive.writestr("extra.txt", "not allowed")
            with self.assertRaises(RuntimeError):
                install.addin_info(package)

    def test_source_and_config_versions_match(self) -> None:
        self.assertEqual(build.source_version(), build.config_version())

    def test_install_target_uses_expected_guid(self) -> None:
        self.assertIn(ADDIN_ID, str(install.install_target()))


if __name__ == "__main__":
    unittest.main()
