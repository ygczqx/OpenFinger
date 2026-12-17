from pathlib import Path
import json

Path("VERSION").write_text("0.4.5\n", encoding="utf-8", newline="")

pkgs = Path("src/OpenFinger.Control/FirmwarePackages")
renames = {
    "esp32s3-supermini-pot-0.3.5": "esp32s3-supermini-pot-0.3.6",
    "esp32c3-supermini-pot-0.3.5": "esp32c3-supermini-pot-0.3.6",
    "esp32s3-supermini-imu-0.2.2": "esp32s3-supermini-imu-0.2.3",
    "esp32c3-supermini-imu-0.2.2": "esp32c3-supermini-imu-0.2.3",
}

for old, new in renames.items():
    src, dst = pkgs / old, pkgs / new
    if src.exists() and not dst.exists():
        src.rename(dst)
        print(f"renamed {old} -> {new}")

for old, new in renames.items():
    mf = pkgs / new / "manifest.json"
    if not mf.exists():
        print(f"MISSING {mf}")
        continue
    d = json.loads(mf.read_text(encoding="utf-8"))
    is_imu = "-imu-" in new
    ver = "0.2.3-imu" if is_imu else "0.3.6"
    target = "esp32s3" if "esp32s3" in new else "esp32c3"
    kind = "IMU" if is_imu else "POT"
    label = "ESP32-S3" if target == "esp32s3" else "ESP32-C3"
    d["id"] = f"ofc-{target}-{'imu' if is_imu else 'pot'}-{ver}"
    d["display_name"] = f"{label} SuperMini {kind} 固件 {ver}"
    d["version"] = ver
    mf.write_text(json.dumps(d, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"updated {new}: {d['id']} / {d['version']}")

p = Path("x.py")
t = p.read_text(encoding="utf-8")
for old, new in renames.items():
    t = t.replace(f'"{old}"', f'"{new}"')
p.write_text(t, encoding="utf-8", newline="")
print("x.py updated")
