from pathlib import Path

# ---------- 1) 配置模型 ----------
p = Path("src/OpenFinger.Control/Core/ConfigModels.cs")
t = p.read_text(encoding="utf-8")
old = "    public int ButtonBPin { get; set; } = -1;"
if t.count(old) != 1:
    raise SystemExit("config anchor count=" + str(t.count(old)))
t = t.replace(old, old + "\n    public int HapticPin { get; set; } = -1;", 1)
p.write_text(t, encoding="utf-8")
print("patched: ConfigModels.HapticPin")

# ---------- 2) 命令构造 ----------
p = Path("src/OpenFinger.Control/Core/FirmwareRuntimeTools.cs")
t = p.read_text(encoding="utf-8")
old = '["button_b_pin"] = buttonBPin.ToString()'
if t.count(old) != 1:
    raise SystemExit("cmd anchor count=" + str(t.count(old)))
t = t.replace(old, '["button_b_pin"] = buttonBPin.ToString(),\n            ["haptic_pin"] = hapticPin.ToString()', 1)
old2 = 'BatteryChargePin = GetInt(root, "battery_charge_pin", -1),'
if t.count(old2) == 1:
    t = t.replace(old2, old2 + '\n            HapticPin = GetInt(root, "haptic_pin", -1),', 1)
p.write_text(t, encoding="utf-8")
print("patched: 命令构造 + 解析")

# ---------- 3) VM ----------
p = Path("src/OpenFinger.Control/Core/ViewModels.cs")
t = p.read_text(encoding="utf-8")
needle = "FirmwareBatteryChargePinOptions"
idx = t.find(needle)
if idx > 0:
    # 在它后面加 haptic 选项集合
    line_end = t.find("\n", idx) + 1
    if "FirmwareHapticPinOptions" not in t:
        t = t[:line_end] + "    // 震动反馈引脚候选（\"不使用\"文案与其它卡片区分）\n    public ObservableCollection<FirmwarePinOption> FirmwareHapticPinOptions { get; } = new();\n" + t[line_end:]
        p.write_text(t, encoding="utf-8")
        print("patched: VM 增加 FirmwareHapticPinOptions")
else:
    print("warn: 未找到插入点")
