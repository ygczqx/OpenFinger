"""Rewrite the button reading to follow the tracking-switch pattern:
explicit buttonInit() at setup and after config, plus a stateless per-frame read."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

old_start = t.index("// 三个独立按键共用 INPUT_PULLUP")
old_end = t.index("uint32_t adcFps = OPENFINGER_REPORT_HZ;")
old_block = t[old_start:old_end]

new_block = """// 三个独立按键：参考 trackingSwitchInit 的写法（显式初始化 + 每帧直接读）。
// 引脚为 -1 表示"不使用按键"，不初始化、不读、上报为 0。
static void buttonInit() {
  const int pins[3] = { buttonSystemPin, buttonAPin, buttonBPin };
  for (int i = 0; i < 3; i++) {
    if (pins[i] >= 0) {
      pinMode(pins[i], INPUT_PULLUP);
    }
  }
}

// bit0 = 系统键, bit1 = A(左手 X), bit2 = B(左手 Y)
// 这里每次都重新 pinMode：配置热更新后无需依赖任何缓存状态，重复设置代价可忽略。
static int readButtonFlags() {
  int flags = 0;
  const int pins[3] = { buttonSystemPin, buttonAPin, buttonBPin };
  for (int i = 0; i < 3; i++) {
    if (pins[i] >= 0) {
      pinMode(pins[i], INPUT_PULLUP);
      if (digitalRead(pins[i]) == LOW) {
        flags |= (1 << i);
      }
    }
  }
  return flags;
}

"""

t = t[:old_start] + new_block + t[old_end:]

# 在 setup() 里加 buttonInit()
anchor = "  joystickSwitchInit();\n  trackingEnabledCached = readTrackingEnabled();\n"
if t.count(anchor) != 1:
    raise SystemExit(f"setup anchor count={t.count(anchor)}")
t = t.replace(anchor, "  joystickSwitchInit();\n  buttonInit();\n  trackingEnabledCached = readTrackingEnabled();\n", 1)

# 配置应用后也重新初始化
anchor2 = "  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();\n  buttonInitIfNeeded();\n"
if t.count(anchor2) == 1:
    t = t.replace(anchor2, "  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();\n  buttonInit();\n", 1)
    print("config re-init updated")

p.write_text(t, encoding="utf-8")
print("button reading rewritten (tracking-switch style)")
