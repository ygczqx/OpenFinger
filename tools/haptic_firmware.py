from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 引脚变量
rep("int buttonBPin = OPENFINGER_BUTTON_B_PIN;",
    "int buttonBPin = OPENFINGER_BUTTON_B_PIN;\n// 震动反馈引脚：按键按下（A/B/系统键）或摇杆按下时输出高电平\nint hapticPin = -1;",
    "变量")

# 2) NVS 保存
rep('  prefs.putInt("button_b", buttonBPin);',
    '  prefs.putInt("button_b", buttonBPin);\n  prefs.putInt("haptic_pin", hapticPin);',
    "NVS 保存")

# 3) NVS 读取
rep('  buttonBPin = prefs.getInt("button_b", DEFAULT_BUTTON_B_PIN);',
    '  buttonBPin = prefs.getInt("button_b", DEFAULT_BUTTON_B_PIN);\n  hapticPin = prefs.getInt("haptic_pin", -1);',
    "NVS 读取")

# 4) 配置命令解析
rep('  String buttonBText = getParam(query, "button_b_pin");',
    '  String buttonBText = getParam(query, "button_b_pin");\n  String hapticText = getParam(query, "haptic_pin");',
    "命令解析")

# 5) 应用配置
rep("  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();",
    '  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();\n  if (hapticText.length() > 0) hapticPin = hapticText.toInt();\n  if (hapticPin >= 0) { pinMode(hapticPin, OUTPUT); digitalWrite(hapticPin, LOW); }',
    "应用配置")

# 6) 上报时驱动震动
old_report = '  String packet = "OFADC,"'
if t.count(old_report) != 1:
    # 找实际的报文构造
    import re
    m = re.search(r"[^\n]*OFADC,[^\n]*", t)
    print("报文行:", m.group(0)[:120] if m else "未找到")
    raise SystemExit("report anchor not found")
rep(old_report, '  driveHapticIfNeeded();\n  String packet = "OFADC,"', "上报前驱动")

# 7) 实现驱动函数（放在 readButtonFlags 之后）
anchor = "static int readButtonFlags() {"
idx = t.index(anchor)
# 找到该函数结束
end = t.index("\n}\n", idx) + len("\n}\n")
func = '''
// 按键或摇杆按下时，把震动反馈引脚拉高；松开拉低。
static void driveHapticIfNeeded() {
  if (hapticPin < 0) {
    return;
  }

  bool pressed = readButtonFlags() != 0;
  if (!pressed && joystickSwPin >= 0) {
    pressed = readJoystickSwitchFlag() == 1;
  }

  digitalWrite(hapticPin, pressed ? HIGH : LOW);
}
'''
t = t[:end] + func + t[end:]
print("patched: driveHapticIfNeeded")

p.write_text(t, encoding="utf-8")
