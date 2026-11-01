from pathlib import Path
p = Path("src/OpenFinger.Control/Core/FirmwareRuntimeTools.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 内层签名加参数
rep("        int buttonBPin)\n    {\n        return \"OFADC_CFG \" + BuildQuery(new Dictionary<string, string>",
    "        int buttonBPin,\n        int hapticPin)\n    {\n        return \"OFADC_CFG \" + BuildQuery(new Dictionary<string, string>",
    "内层签名")

# 2) 字典里加键
rep('            ["button_b_pin"] = buttonBPin.ToString()\n',
    '            ["button_b_pin"] = buttonBPin.ToString(),\n            ["haptic_pin"] = hapticPin.ToString()\n',
    "命令字典")

# 3) 外层调用传值
rep("            firmwareConfig.ButtonBPin);",
    "            firmwareConfig.ButtonBPin,\n            firmwareConfig.HapticPin);",
    "外层调用")

# 4) DTO 加字段
rep("    public int ButtonBPin { get; set; } = -1;",
    "    public int ButtonBPin { get; set; } = -1;\n    public int HapticPin { get; set; } = -1;",
    "DTO 字段")

# 5) DTO 解析
rep('            BatteryChargePin = GetInt(root, "battery_charge_pin", -1),',
    '            BatteryChargePin = GetInt(root, "battery_charge_pin", -1),\n            HapticPin = GetInt(root, "haptic_pin", -1),',
    "DTO 解析")

p.write_text(t, encoding="utf-8")
print("done")
