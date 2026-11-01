from pathlib import Path
p = Path("src/OpenFinger.Control/Core/FirmwareRuntimeTools.cs")
t = p.read_text(encoding="utf-8")

# DTO 字段（锚点是 BatteryChargePin 的字段声明）
old = "    public int BatteryChargePin { get; set; } = -1;"
if t.count(old) == 0:
    print("DTO 字段锚点未找到，尝试其它")
    old = "public int BatteryChargePin { get; set; } = -1;"
if t.count(old) != 1:
    raise SystemExit("dto field count=" + str(t.count(old)))
if "public int HapticPin" not in t:
    t = t.replace(old, old + "\n    public int HapticPin { get; set; } = -1;", 1)
    print("patched: DTO HapticPin 字段")

# 解析
old2 = 'BatteryChargePin = GetInt(root, "battery_charge_pin", -1),'
if t.count(old2) == 1 and 'HapticPin = GetInt(root, "haptic_pin", -1),' not in t:
    t = t.replace(old2, old2 + '\n            HapticPin = GetInt(root, "haptic_pin", -1),', 1)
    print("patched: DTO 解析 haptic_pin")

p.write_text(t, encoding="utf-8")
