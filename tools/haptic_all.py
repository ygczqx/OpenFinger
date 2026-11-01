from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

rep("int buttonBPin = OPENFINGER_BUTTON_B_PIN;",
    "int buttonBPin = OPENFINGER_BUTTON_B_PIN;\n// 震动反馈引脚：按键（A/B/系统键）或摇杆按下时输出高电平\nint hapticPin = -1;",
    "变量")

rep('  prefs.putInt("button_b", buttonBPin);',
    '  prefs.putInt("button_b", buttonBPin);\n  prefs.putInt("haptic_pin", hapticPin);',
    "NVS 保存")

rep('  buttonBPin = prefs.getInt("button_b", DEFAULT_BUTTON_B_PIN);',
    '  buttonBPin = prefs.getInt("button_b", DEFAULT_BUTTON_B_PIN);\n  hapticPin = prefs.getInt("haptic_pin", -1);',
    "NVS 读取")

rep('  String buttonBText = getParam(query, "button_b_pin");',
    '  String buttonBText = getParam(query, "button_b_pin");\n  String hapticText = getParam(query, "haptic_pin");',
    "命令解析")

rep("  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();",
    '  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();\n  if (hapticText.length() > 0) hapticPin = hapticText.toInt();\n  if (hapticPin >= 0) { pinMode(hapticPin, OUTPUT); digitalWrite(hapticPin, LOW); }',
    "应用配置")

p.write_text(t, encoding="utf-8")
print("总 hapticPin 出现次数:", t.count("hapticPin"))
