import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
INO = ROOT / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
INI = ROOT / "src" / "firmware" / "esp32s3" / "platformio.ini"

# ---------- 1) IMU 默认引脚改成可用构建宏覆盖 ----------
t = INO.read_text(encoding="utf-8")
old = '''// ---------- BMI160 IMU ----------
int imuSdaPin = -1;          // <0 表示不启用 IMU
int imuSclPin = -1;'''
new = '''// ---------- BMI160 IMU ----------
#ifndef OPENFINGER_IMU_DEFAULT_SDA
#define OPENFINGER_IMU_DEFAULT_SDA -1
#endif
#ifndef OPENFINGER_IMU_DEFAULT_SCL
#define OPENFINGER_IMU_DEFAULT_SCL -1
#endif

int imuSdaPin = OPENFINGER_IMU_DEFAULT_SDA;   // <0 表示不启用 IMU
int imuSclPin = OPENFINGER_IMU_DEFAULT_SCL;'''
if t.count(old) != 1:
    raise SystemExit("imu defaults count=" + str(t.count(old)))
INO.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: IMU 默认引脚宏")

# ---------- 2) IMU 构建环境加默认引脚 ----------
t = INI.read_text(encoding="utf-8")
old_flag = '    -DOPENFINGER_FIRMWARE_VERSION=\\"0.1.0-imu\\"'
new_flag = ('    -DOPENFINGER_FIRMWARE_VERSION=\\"0.1.0-imu\\"\n'
            '    -DOPENFINGER_IMU_DEFAULT_SDA=6\n'
            '    -DOPENFINGER_IMU_DEFAULT_SCL=11')
if t.count(old_flag) != 1:
    raise SystemExit("imu flag count=" + str(t.count(old_flag)))
INI.write_text(t.replace(old_flag, new_flag, 1), encoding="utf-8")
print("patched: IMU 环境默认 SDA=6 / SCL=11")

# ---------- 3) 新建固件包目录 ----------
pkg_src = ROOT / "src" / "OpenFinger.Control" / "FirmwarePackages" / "esp32s3-supermini-0.3.1"
pkg_dst = ROOT / "src" / "OpenFinger.Control" / "FirmwarePackages" / "esp32s3-supermini-imu-0.1.0"
pkg_dst.mkdir(parents=True, exist_ok=True)

manifest = json.loads((pkg_src / "manifest.json").read_text(encoding="utf-8"))
manifest["id"] = "ofc-esp32s3-imu-0.1.0"
manifest["display_name"] = "ESP32-S3 SuperMini IMU固件0.1.0"
manifest["version"] = "0.1.0"
manifest["boot_hint"] = "IMU 固件：BMI160 默认接在 SDA=GPIO6 / SCL=GPIO11（可用 OFADC_CFG imu_sda=..&imu_scl=.. 修改）。第一次刷写可能需要手动进入下载模式：按住 BOOT，轻按一次 RESET，再松开 BOOT。"

profile = manifest.setdefault("default_profile", {})
profile["imu_sda"] = 6
profile["imu_scl"] = 11
profile["imu_hz"] = 50

(pkg_dst / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print("created:", pkg_dst.name / Path("manifest.json"))

for name in ("bootloader.bin", "partitions.bin"):
    src = pkg_src / name
    if src.exists():
        (pkg_dst / name).write_bytes(src.read_bytes())
        print("copied:", name)
