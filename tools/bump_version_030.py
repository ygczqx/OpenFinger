from pathlib import Path
import json, shutil, os

ROOT = Path(".")
def show(label, path):
    print(f"  {label}: {path}")

# 1) 固件产品版本
h = ROOT / "src/firmware/common/openfinger_version.h"
t = h.read_text(encoding="utf-8")
if 'OPENFINGER_PRODUCT_VERSION "0.2.0"' not in t:
    raise SystemExit("version header anchor missing")
h.write_text(t.replace('OPENFINGER_PRODUCT_VERSION "0.2.0"', 'OPENFINGER_PRODUCT_VERSION "0.3.0"', 1), encoding="utf-8")
print("patched: openfinger_version.h -> 0.3.0")

# 2) csproj
c = ROOT / "src/OpenFinger.Control/OpenFinger.Control.csproj"
t = c.read_text(encoding="utf-8")
for old, new in (("<Version>0.1.0</Version>", "<Version>0.3.0</Version>"),
                 ("<AssemblyVersion>0.1.0.0</AssemblyVersion>", "<AssemblyVersion>0.3.0.0</AssemblyVersion>"),
                 ("<FileVersion>0.1.0.0</FileVersion>", "<FileVersion>0.3.0.0</FileVersion>"),
                 ("<InformationalVersion>0.1.0</InformationalVersion>", "<InformationalVersion>0.3.0</InformationalVersion>")):
    if old in t:
        t = t.replace(old, new, 1)
c.write_text(t, encoding="utf-8")
print("patched: csproj -> 0.3.0")

# 3) 固件包改名 + manifest 版本
old_pkg = ROOT / "src/OpenFinger.Control/FirmwarePackages/esp32s3-supermini-0.2.0"
new_pkg = ROOT / "src/OpenFinger.Control/FirmwarePackages/esp32s3-supermini-0.3.0"
if old_pkg.exists() and not new_pkg.exists():
    old_pkg.rename(new_pkg)
    print("renamed package folder -> esp32s3-supermini-0.3.0")
mf = new_pkg / "manifest.json"
d = json.loads(mf.read_text(encoding="utf-8"))
d["id"] = "ofc-esp32s3-0.3.0"
d["version"] = "0.3.0"
if "display_name" in d:
    d["display_name"] = d["display_name"].replace("0.2.0", "0.3.0")
mf.write_text(json.dumps(d, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print("patched: manifest -> id ofc-esp32s3-0.3.0 / version 0.3.0 /", d.get("display_name"))

# 4) GUI 配置指向新包
cfg = Path(os.path.expandvars(r"%LOCALAPPDATA%\OpenFinger\openfinger_control.json"))
if cfg.exists():
    cj = json.loads(cfg.read_text(encoding="utf-8"))
    fw = cj.setdefault("firmware", {})
    fw["external_package_path"] = str((ROOT / new_pkg / "manifest.json").resolve())
    fw["last_package_id"] = "ofc-esp32s3-0.3.0"
    cfg.write_text(json.dumps(cj, ensure_ascii=False, indent=2), encoding="utf-8")
    print("patched: openfinger_control.json -> new package path/id")

# 5) 清掉 bin 里的旧包目录
for base in ("src/OpenFinger.Control/bin/Debug/net10.0-windows10.0.26100.0/FirmwarePackages",
             "src/OpenFinger.Control/bin/Release/net10.0-windows10.0.26100.0/FirmwarePackages"):
    old_dir = ROOT / base / "esp32s3-supermini-0.2.0"
    if old_dir.exists():
        shutil.rmtree(old_dir)
        print("removed stale:", old_dir)
