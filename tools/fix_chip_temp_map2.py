from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

pairs = [
    ("BatteryMillivolts = cachedStatus?.BatteryMillivolts ?? -1,",
     "BatteryMillivolts = cachedStatus?.BatteryMillivolts ?? -1,\n                        ChipTempC = cachedStatus?.ChipTempC ?? int.MinValue,"),
    ("BatteryMillivolts = heartbeat.Status.BatteryMillivolts,",
     "BatteryMillivolts = heartbeat.Status.BatteryMillivolts,\n                        ChipTempC = heartbeat.Status.ChipTempC,"),
    ("BatteryMillivolts = device.BatteryMillivolts,",
     "BatteryMillivolts = device.BatteryMillivolts,\n            ChipTempC = device.ChipTempC,"),
    ("target.BatteryMillivolts = snapshot.BatteryMillivolts;",
     "target.BatteryMillivolts = snapshot.BatteryMillivolts;\n        target.ChipTempC = snapshot.ChipTempC;"),
]

for old, new in pairs:
    n = t.count(old)
    if n != 1:
        raise SystemExit(f"count={n} for {old[:40]}")
    t = t.replace(old, new, 1)
    print("patched:", old[:44])

p.write_text(t, encoding="utf-8")
print("done")
