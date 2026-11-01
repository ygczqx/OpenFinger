from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label, optional=False):
    global t
    if t.count(old) == 0 and optional:
        print("skip:", label); return
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 两行常量 -> 变量（分别处理）
rep("static const int OPENFINGER_HAPTIC_DUTY = 255;",
    "int hapticDuty = 255;        // 震动强度 0~255，可由 OFADC_CFG 配置", "duty 变量")
rep("static const uint32_t OPENFINGER_HAPTIC_PULSE_MS = 320;",
    "int hapticPulseMs = 320;     // 震动时长（毫秒），可由 OFADC_CFG 配置", "pulse 变量")

# 2) NVS
rep('  prefs.putInt("haptic_pin", hapticPin);',
    '  prefs.putInt("haptic_pin", hapticPin);\n  prefs.putInt("haptic_duty", hapticDuty);\n  prefs.putInt("haptic_pulse_ms", hapticPulseMs);', "NVS put")
rep('  hapticPin = prefs.getInt("haptic_pin", -1);',
    '  hapticPin = prefs.getInt("haptic_pin", -1);\n  hapticDuty = prefs.getInt("haptic_duty", 255);\n  hapticPulseMs = prefs.getInt("haptic_pulse_ms", 320);', "NVS get")

# 3) 命令
rep('  String hapticText = getParam(query, "haptic_pin");',
    '  String hapticText = getParam(query, "haptic_pin");\n  String hapticDutyText = getParam(query, "haptic_duty");\n  String hapticPulseText = getParam(query, "haptic_pulse_ms");', "解析")
rep("  if (hapticText.length() > 0) hapticPin = hapticText.toInt();",
    '  if (hapticText.length() > 0) hapticPin = hapticText.toInt();\n  if (hapticDutyText.length() > 0) hapticDuty = hapticDutyText.toInt();\n  if (hapticPulseText.length() > 0) hapticPulseMs = hapticPulseText.toInt();', "应用")

# 4) 逻辑
rep("    stopAtMs = now + OPENFINGER_HAPTIC_PULSE_MS;", "    stopAtMs = now + (uint32_t)hapticPulseMs;", "时长")
rep("  analogWrite(hapticPin, buzzing ? OPENFINGER_HAPTIC_DUTY : 0);", "  analogWrite(hapticPin, buzzing ? constrain(hapticDuty, 0, 255) : 0);", "占空比")

# 5) 状态
rep('  json += ",\\"haptic_pin\\":" + String(hapticPin);',
    '  json += ",\\"haptic_pin\\":" + String(hapticPin);\n  json += ",\\"haptic_duty\\":" + String(hapticDuty);\n  json += ",\\"haptic_pulse_ms\\":" + String(hapticPulseMs);', "状态")

p.write_text(t, encoding="utf-8")
