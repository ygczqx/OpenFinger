import json
from pathlib import Path
for f in ("src/drivers/openfinger/driver.vrdrivermanifest",
          "src/OpenFinger.ControllerBridge/resources/openfinger_bridge.vrmanifest"):
    p = Path(f)
    if not p.exists():
        continue
    d = json.loads(p.read_text(encoding="utf-8"))
    changed = False
    if "version" in d and d["version"] != "0.3.0":
        d["version"] = "0.3.0"; changed = True
    for entry in d.get("applications", []) or []:
        if isinstance(entry, dict) and "version" in entry and entry["version"] != "0.3.0":
            entry["version"] = "0.3.0"; changed = True
    if changed:
        p.write_text(json.dumps(d, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print("  patched:", f)
    else:
        print("  already 0.3.0:", f)
