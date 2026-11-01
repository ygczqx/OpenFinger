from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 可变参数（替代常量）
rep("// 震动一下的时长（毫秒）：按下瞬间触发，到点自动停，不持续振动\nstatic const uint32_t OPENFINGER_HAPTIC_PULSE_MS = 320;\nstatic const int OPENFINGER_HAPTIC_DUTY = 255;",
    "// 震动强度（0~255）与时长（毫秒），可由 OFADC_CFG 配置\nint hapticDuty = 255;\nint hapticPulseMs = 320;",
    "变量化")

# 2) NVS 保存
rep('  prefs.putInt("haptic_pin", hapticPin);',
    '  prefs.putInt("haptic_pin", hapticPin);\n  prefs.putInt("haptic_duty", hapticDuty);\n  prefs.putInt("haptic_pulse_ms", hapticPulseMs);',
    "NVS 保存")

# 3) NVS 读取
rep('  hapticPin = prefs.getInt("haptic_pin", -1);',
    '  hapticPin = prefs.getInt("haptic_pin", -1);\n  hapticDuty = prefs.getInt("haptic_duty", 255);\n  hapticPulseMs = prefs.getInt("haptic_pulse_ms", 320);',
    "NVS 读取")

# 4) 命令解析
rep('  String hapticText = getParam(query, "haptic_pin");',
    '  String hapticText = getParam(query, "haptic_pin");\n  String hapticDutyText = getParam(query, "haptic_duty");\n  String hapticPulseText = getParam(query, "haptic_pulse_ms");',
    "命令解析")

# 5) 应用
rep("  if (hapticText.length() > 0) hapticPin = hapticText.toInt();",
    '  if (hapticText.length() > 0) hapticPin = hapticText.toInt();\n  if (hapticDutyText.length() > 0) hapticDuty = hapticDutyText.toInt();\n  if (hapticPulseText.length() > 0) hapticPulseMs = hapticPulseText.toInt();',
    "应用配置")

# 6) 脉冲逻辑使用变量
rep("    stopAtMs = now + OPENFINGER_HAPTIC_PULSE_MS;",
    "    stopAtMs = now + (uint32_t)hapticPulseMs;",
    "脉冲时长")
rep("  analogWrite(hapticPin, buzzing ? OPENFINGER_HAPTIC_DUTY : 0);",
    "  analogWrite(hapticPin, buzzing ? constrain(hapticDuty, 0, 255) : 0);",
    "占空比")

# 7) statusJson 里加上两个字段
rep('  json += ",\\"haptic_pin\\":" + String(hapticPin);',
    '  json += ",\\"haptic_pin\\":" + String(hapticPin);\n  json += ",\\"haptic_duty\\":" + String(hapticDuty);\n  json += ",\\"haptic_pulse_ms\\":" + String(hapticPulseMs);',
    "状态字段")

p.write_text(t, encoding="utf-8")
