from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''static void driveHapticIfNeeded() {
  if (hapticPin < 0) {
    return;
  }
'''
new = '''static void driveHapticIfNeeded() {
#if OPENFINGER_HAPTIC_TEST_ALWAYS
  // 自测模式：不等配置，直接占用测试引脚并持续振动
  if (hapticPin < 0) {
    hapticPin = OPENFINGER_HAPTIC_TEST_PIN;
    Serial.printf("HAPTIC self-test pin=%d duty=%d\\n", hapticPin, OPENFINGER_HAPTIC_DUTY);
  }
#endif

  if (hapticPin < 0) {
    return;
  }
'''
if t.count(old) != 1:
    raise SystemExit("drive anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 自测逻辑移到 driveHapticIfNeeded 开头")
