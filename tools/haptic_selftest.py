from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 测试开关 + 测试引脚（放在占空比常量后）
anchor = "static const int OPENFINGER_HAPTIC_DUTY = 200;"
if t.count(anchor) != 1:
    raise SystemExit("duty anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + '''
// ===== 震动马达硬件自测模式 =====
// 置 1 时：上电后马达持续以固定占空比振动（忽略按键触发），
// 用来单独验证"马达 / 接线 / PWM"是否正常。验证完请改回 0。
#define OPENFINGER_HAPTIC_TEST_ALWAYS 1
// 自测模式下如果 haptic_pin 没配置，就用这个引脚
#define OPENFINGER_HAPTIC_TEST_PIN 6''', 1)
print("patched: 测试模式常量")

# 2) driveHapticIfNeeded 里支持测试模式
old = '''  // PWM 驱动：按下输出固定占空比，松开归零
  analogWrite(hapticPin, pressed ? OPENFINGER_HAPTIC_DUTY : 0);'''
new = '''#if OPENFINGER_HAPTIC_TEST_ALWAYS
  pressed = true;   // 自测模式：一直振动
#endif

  // PWM 驱动：按下输出固定占空比，松开归零
  analogWrite(hapticPin, pressed ? OPENFINGER_HAPTIC_DUTY : 0);'''
if t.count(old) != 1:
    raise SystemExit("drive anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 3) hapticPin 未配置时用测试引脚
old2 = '''  if (hapticPin >= 0) {
    // 马达走 PWM：先归零占空比，实际输出的占空比在 driveHapticIfNeeded 里给
    pinMode(hapticPin, OUTPUT);
    analogWrite(hapticPin, 0);
  }'''
new2 = '''#if OPENFINGER_HAPTIC_TEST_ALWAYS
  if (hapticPin < 0) {
    hapticPin = OPENFINGER_HAPTIC_TEST_PIN;   // 自测模式：没配置就用测试引脚
  }
#endif
  if (hapticPin >= 0) {
    // 马达走 PWM：先归零占空比，实际输出的占空比在 driveHapticIfNeeded 里给
    pinMode(hapticPin, OUTPUT);
    analogWrite(hapticPin, 0);
    Serial.printf("HAPTIC pin=%d duty=%d test=%d\\n", hapticPin, OPENFINGER_HAPTIC_DUTY, OPENFINGER_HAPTIC_TEST_ALWAYS);
  }'''
if t.count(old2) != 1:
    raise SystemExit("init anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: 自测模式实现")
