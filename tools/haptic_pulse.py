from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 脉冲时长常量
anchor = "static const int OPENFINGER_HAPTIC_DUTY = 200;"
if t.count(anchor) != 1:
    raise SystemExit("duty anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + "\n// 震动一下的时长（毫秒）：按下瞬间触发，到点自动停，不持续振动\nstatic const uint32_t OPENFINGER_HAPTIC_PULSE_MS = 180;", 1)

# 2) 驱动函数改为"按下瞬间震一下"
old = t[t.index("static void driveHapticIfNeeded() {"):t.index("static void driveHapticIfNeeded() {") + 700]
end = t.index("\n}\n", t.index("static void driveHapticIfNeeded() {")) + len("\n}\n")
old = t[t.index("static void driveHapticIfNeeded() {"):end]
new = '''static void driveHapticIfNeeded() {
  if (hapticPin < 0) {
    return;
  }

  static bool lastPressed = false;
  static uint32_t stopAtMs = 0;

  bool pressed = readButtonFlags() != 0;
  if (!pressed && joystickSwPin >= 0) {
    pressed = readJoystickSwitchFlag() == 1;
  }

  const uint32_t now = millis();

  // 只在"按下的那一瞬间"触发一次短震，按住不放不会一直振
  if (pressed && !lastPressed) {
    stopAtMs = now + OPENFINGER_HAPTIC_PULSE_MS;
  }
  lastPressed = pressed;

  const bool buzzing = stopAtMs != 0 && static_cast<int32_t>(stopAtMs - now) > 0;
  analogWrite(hapticPin, buzzing ? OPENFINGER_HAPTIC_DUTY : 0);
}
'''
if t.count(old) != 1:
    raise SystemExit("drive block count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 按下瞬间震一下（180ms），不持续振动")
