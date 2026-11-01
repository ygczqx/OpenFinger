#!/usr/bin/env python3
"""Check bundled OpenFinger firmware packages.

Verifies, for every package under src/OpenFinger.Control/FirmwarePackages:

  * manifest fields and referenced files exist
  * ESP-IDF image layout: header, segments, XOR checksum, appended SHA-256
  * chip target matches the manifest
  * partition table is parseable and matches the manifest flash offsets
  * the app image fits its partition
  * the firmware version string matches the manifest version
  * POT vs IMU build fingerprint (OFADC vs OFQ reporting)

Usage:
    python tools/check_firmware_packages.py                # all bundled packages
    python tools/check_firmware_packages.py path/to/pkg ...  # specific packages

Exit code 0 when everything passes, 1 when any check fails.
"""

from __future__ import annotations

import hashlib
import json
import re
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PACKAGE_ROOT = ROOT / "src" / "OpenFinger.Control" / "FirmwarePackages"

CHIP_IDS = {0: "esp32", 2: "esp32s2", 5: "esp32c3", 9: "esp32s3", 12: "esp32c2", 13: "esp32c6", 16: "esp32h2"}
SPI_MODES = {0: "QIO", 1: "QOUT", 2: "DIO", 3: "DOUT"}
SPI_SIZES = {0: "1MB", 1: "2MB", 2: "4MB", 3: "8MB", 4: "16MB", 5: "32MB", 6: "64MB", 7: "128MB", 8: "256MB"}
SPI_SPEEDS = {0xF: "80MHz", 0x0: "40MHz", 0x1: "26MHz", 0x2: "20MHz"}
APP_SUBTYPES = {0: "factory", 0x10: "ota_0", 0x11: "ota_1", 0x12: "ota_2", 0x20: "test"}
DATA_SUBTYPES = {0x00: "ota", 0x01: "phy", 0x02: "nvs", 0x03: "coredump", 0x04: "nvs_keys",
                 0x80: "esphttpd", 0x81: "fat", 0x82: "spiffs", 0x83: "littlefs"}

# Feature markers used to tell the variants apart.
MARKERS = {
    "OFADC,(手指上报)": b"OFADC,",
    "OFQ,(IMU 四元数)": b"OFQ,",
    "OFPROV(配网)": b"OFPROV",
    "imu_sda_list": b"imu_sda_list",
    "joystick": b"joystick",
    "haptic": b"haptic",
    "chip_temp_c": b"chip_temp_c",
    "host_active": b"host_active",
}


class Report:
    def __init__(self) -> None:
        self.problems: list[str] = []

    def problem(self, message: str) -> None:
        self.problems.append(message)


def parse_image(data: bytes, name: str, report: Report) -> dict:
    """Parse an ESP-IDF app/bootloader image: header, segments, checksum, appended SHA-256."""
    info: dict = {"name": name, "size": len(data)}
    if len(data) < 24 or data[0] != 0xE9:
        report.problem(f"{name}: 不是 ESP 镜像（首字节 0x{data[0]:02x}）")
        return info

    info["segment_count"] = data[1]
    info["spi_mode"] = SPI_MODES.get(data[2], f"0x{data[2]:02x}")
    info["spi_speed"] = SPI_SPEEDS.get(data[3] & 0x0F, f"0x{data[3] & 0x0F:x}")
    info["spi_size"] = SPI_SIZES.get(data[3] >> 4, f"0x{data[3] >> 4:x}")
    info["entry_addr"] = struct.unpack_from("<I", data, 4)[0]
    info["chip"] = CHIP_IDS.get(struct.unpack_from("<H", data, 12)[0], "unknown")
    info["hash_appended"] = bool(data[23])

    pos = 24
    checksum = 0xEF
    segments = 0
    payload_bytes = 0
    for index in range(data[1]):
        if pos + 8 > len(data):
            report.problem(f"{name}: 段 {index} 头越界")
            return info
        _load_addr, length = struct.unpack_from("<II", data, pos)
        payload = data[pos + 8: pos + 8 + length]
        if len(payload) != length:
            report.problem(f"{name}: 段 {index} 数据越界")
            return info
        for byte in payload:
            checksum ^= byte
        segments += 1
        payload_bytes += length
        pos += 8 + length
    info["segments"] = segments
    info["payload_bytes"] = payload_bytes

    if not info["hash_appended"]:
        report.problem(f"{name}: 镜像未附加 SHA-256")
        return info

    # ESP-IDF pads after the last segment so that [checksum][32-byte SHA-256] ends 16-byte aligned.
    pad = (15 - (pos % 16)) % 16
    checksum_pos = pos + pad
    if checksum_pos + 33 > len(data):
        report.problem(f"{name}: 校验字节位置越界")
        return info
    info["checksum_ok"] = data[checksum_pos] == checksum
    if not info["checksum_ok"]:
        report.problem(f"{name}: 校验和错误（计算 0x{checksum:02x}，文件内 0x{data[checksum_pos]:02x}）")

    info["sha256_ok"] = data[checksum_pos + 1: checksum_pos + 33] == hashlib.sha256(data[:checksum_pos + 1]).digest()
    if not info["sha256_ok"]:
        report.problem(f"{name}: 追加的 SHA-256 与镜像内容不匹配")

    expected_size = checksum_pos + 33
    if len(data) != expected_size:
        report.problem(f"{name}: 文件长度 {len(data)} != 镜像应有长度 {expected_size}")
    return info


def app_desc(data: bytes) -> dict:
    if len(data) < 0x20 + 144 or struct.unpack_from("<I", data, 0x20)[0] != 0xABCD5432:
        return {}

    def read(offset: int, length: int) -> str:
        return data[offset:offset + length].split(b"\x00")[0].decode("utf-8", "replace")

    return {
        "version": read(0x20 + 16, 32),
        "project": read(0x20 + 48, 32),
        "build_time": read(0x20 + 80, 16),
        "build_date": read(0x20 + 96, 16),
        "idf_ver": read(0x20 + 112, 32),
    }


def parse_partitions(data: bytes) -> list[dict]:
    entries, pos = [], 0
    while pos + 32 <= len(data):
        magic, ptype, subtype, offset, size = struct.unpack_from("<HBBII", data, pos)
        if magic != 0x50AA:
            break
        label = data[pos + 12:pos + 28].split(b"\x00")[0].decode("utf-8", "replace")
        entries.append({"type": ptype, "subtype": subtype, "offset": offset, "size": size, "label": label})
        pos += 32
    return entries


def version_variants(data: bytes, version: str) -> list[str]:
    """All printable strings that contain the manifest version (e.g. 0.1.2 -> 0.1.2-imu)."""
    found, start = set(), 0
    needle = version.encode()
    while True:
        index = data.find(needle, start)
        if index < 0:
            return sorted(found)
        tail = data[index:index + len(needle) + 8]
        text = "".join(chr(c) if 0x20 <= c <= 0x7E else "\x00" for c in tail).split("\x00")[0]
        found.add(text)
        start = index + 1


def check_package(pkg: Path, report: Report) -> None:
    print("=" * 76)
    print(f"包: {pkg.name}")

    manifest_path = pkg / "manifest.json"
    if not manifest_path.exists():
        report.problem(f"{pkg.name}: 缺少 manifest.json")
        return
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    print(f"  manifest: id={manifest.get('id')} target={manifest.get('target')} "
          f"version={manifest.get('version')} report={manifest.get('report_rate_hz')}Hz")

    images: dict[str, dict] = {}
    for key in ("bootloader", "partitions", "firmware"):
        entry = manifest.get(key) or {}
        path = pkg / str(entry.get("file"))
        if not path.exists():
            report.problem(f"{pkg.name}: 缺少 {key} 文件 {entry.get('file')}")
            continue
        data = path.read_bytes()
        images[key] = {"data": data, "offset": int(entry.get("offset", "0"), 0)}
        print(f"  {key:<10} {entry.get('file'):<16} {len(data):>7} B  offset={images[key]['offset']:#07x}  "
              f"sha256={hashlib.sha256(data).hexdigest()[:16]}…")

    if "firmware" not in images:
        return

    fw = parse_image(images["firmware"]["data"], "firmware.bin", report)
    print(f"    image: chip={fw.get('chip')} entry={fw.get('entry_addr', 0):#010x} segs={fw.get('segments')} "
          f"payload={fw.get('payload_bytes')} B spi={fw.get('spi_mode')}/{fw.get('spi_speed')}/{fw.get('spi_size')}")
    print(f"    integrity: checksum={fw.get('checksum_ok')} sha256={fw.get('sha256_ok')}")
    if fw.get("chip") != manifest.get("target"):
        report.problem(f"{pkg.name}: firmware 芯片 {fw.get('chip')} != manifest target {manifest.get('target')}")

    desc = app_desc(images["firmware"]["data"])
    if desc:
        print(f"    app_desc: project={desc['project']} idf={desc['idf_ver']} "
              f"built={desc['build_date'].strip()} {desc['build_time'].strip()}")
    else:
        report.problem(f"{pkg.name}: 0x20 处没有 esp_app_desc 魔数")

    if "bootloader" in images:
        bl = parse_image(images["bootloader"]["data"], "bootloader.bin", report)
        print(f"    bootloader: chip={bl.get('chip')} segs={bl.get('segments')} "
              f"checksum={bl.get('checksum_ok')} sha256={bl.get('sha256_ok')}")
        if bl.get("chip") != fw.get("chip"):
            report.problem(f"{pkg.name}: bootloader 芯片 {bl.get('chip')} 与 firmware {fw.get('chip')} 不一致")

    if "partitions" in images:
        parts = parse_partitions(images["partitions"]["data"])
        print(f"    partitions: {len(parts)} 项")
        for part in parts:
            kind = (APP_SUBTYPES if part["type"] == 0 else DATA_SUBTYPES).get(part["subtype"], f"0x{part['subtype']:02x}")
            print(f"      {part['label']:<10} {'app ' if part['type'] == 0 else 'data'}({kind:<8}) "
                  f"offset={part['offset']:#07x} size={part['size'] / 1024:7.0f} KB")
        apps = [part for part in parts if part["type"] == 0]
        if not apps:
            report.problem(f"{pkg.name}: 分区表没有 app 分区")
        else:
            app = apps[0]
            if app["offset"] != images["firmware"]["offset"]:
                report.problem(f"{pkg.name}: firmware offset {images['firmware']['offset']:#x} "
                               f"!= app 分区 {app['offset']:#x}")
            size = len(images["firmware"]["data"])
            if size > app["size"]:
                report.problem(f"{pkg.name}: 固件 {size} B 超出 app 分区 {app['size']} B")
            else:
                print(f"    app 分区占用: {size}/{app['size']} B ({size / app['size'] * 100:.1f}%)，"
                      f"剩余 {app['size'] - size} B")
        if not any(part["label"] == "nvs" for part in parts):
            report.problem(f"{pkg.name}: 分区表缺 nvs（配置无法持久化）")

    data = images["firmware"]["data"]
    expected = str(manifest.get("version", "")).strip()
    variants = version_variants(data, expected) if expected else []
    print(f"    版本字符串: manifest={expected} 镜像内={variants or '无'}")
    if not variants:
        report.problem(f"{pkg.name}: 镜像里找不到版本字符串 {expected}")
    elif expected not in variants:
        report.problem(f"{pkg.name}: 镜像版本字符串 {variants} 与 manifest {expected} 不完全一致")

    present = [label for label, needle in MARKERS.items() if needle in data]
    is_imu_only = b"OFQ," in data and b"OFADC," not in data
    print(f"    构建类型: {'IMU-only（OFQ 四元数上报）' if is_imu_only else '手指/POT（OFADC 上报）'}")
    print(f"    载荷标记: {', '.join(present) if present else '(无)'}")
    if b"OFADC," not in data and not is_imu_only:
        report.problem(f"{pkg.name}: 既没有 OFADC 也没有 OFQ 上报标记")


def resolve_packages(arguments: list[str]) -> list[Path]:
    if arguments:
        return [Path(item).resolve() for item in arguments]
    return sorted(path for path in PACKAGE_ROOT.iterdir() if path.is_dir() and (path / "manifest.json").exists())


def main(argv: list[str]) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")

    packages = resolve_packages(argv[1:])
    if not packages:
        print(f"没有找到固件包：{PACKAGE_ROOT}")
        return 1

    report = Report()
    for pkg in packages:
        check_package(pkg, report)

    print("=" * 76)
    if report.problems:
        print(f"发现 {len(report.problems)} 个问题:")
        for item in report.problems:
            print(f"  ! {item}")
        return 1
    print(f"检查通过：{len(packages)} 个固件包。")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
