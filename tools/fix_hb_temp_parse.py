from pathlib import Path
p = Path("src/OpenFinger.Control/Core/DiscoveryRuntime.cs")
t = p.read_text(encoding="utf-8")

# 心跳解析里补上温度（之前只有串口解析函数里有）
old = """            BatteryMillivolts = GetInt(root, "battery_mv", -1),
            BatteryPercent = GetInt(root, "battery_percent", -1),
            BatteryChargingKnown = GetBool(root, "battery_charging_known") ?? false,"""
new = """            BatteryMillivolts = GetInt(root, "battery_mv", -1),
            ChipTempC = GetInt(root, "chip_temp_c", int.MinValue),
            BatteryPercent = GetInt(root, "battery_percent", -1),
            BatteryChargingKnown = GetBool(root, "battery_charging_known") ?? false,"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 心跳解析补上 ChipTempC")
