from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 初始化从 pinMode 改成 PWM（analogWrite 走 LEDC）
old = "  if (hapticPin >= 0) { pinMode(hapticPin, OUTPUT); digitalWrite(hapticPin, LOW); }"
new = '''  if (hapticPin >= 0) {
    // 马达走 PWM：先归零占空比，实际输出的占空比在 driveHapticIfNeeded 里给
    pinMode(hapticPin, OUTPUT);
    analogWrite(hapticPin, 0);
  }'''
if t.count(old) != 1:
    raise SystemExit("init count=" + str(t.count(old)))
t = t.replace(old, new, 1)
print("patched: 初始化改为 PWM 输出")

# 2) 驱动函数改成 PWM 占空比
old2 = '''  digitalWrite(hapticPin, pressed ? HIGH : LOW);
}'''
new2 = '''  // PWM 驱动：按下输出固定占空比，松开归零
  analogWrite(hapticPin, pressed ? OPENFINGER_HAPTIC_DUTY : 0);
}'''
if t.count(old2) != 1:
    raise SystemExit("drive count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
print("patched: driveHapticIfNeeded 改为 PWM 输出")

# 3) 占空比常量
anchor = "static const uint16_t OPENFINGER_UDP_CONTROL_PORT = 39002;"
if t.count(anchor) != 1:
    raise SystemExit("const anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + "\n// 震动马达 PWM 占空比（0~255）：默认 200 ≈ 78%，震动强但不过热\nstatic const int OPENFINGER_HAPTIC_DUTY = 200;", 1)
print("patched: 新增 OPENFINGER_HAPTIC_DUTY")

p.write_text(t, encoding="utf-8")
