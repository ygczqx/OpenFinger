"""Rewrite button reading tracking-switch style (fixed anchors: init appears twice)."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

start_marker = "// 三个独立按键共用 INPUT_PULLUP"
end_marker = "uint32_t adcFps = OPENFINGER_REPORT_HZ;"
start = t.index(start_marker)
end = t.index(end_marker)
assert end > start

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
// 每次都重新 pinMode：配置热更新后不依赖任何缓存状态，重复设置的代价可忽略。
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
t = t[:start] + new_block + t[end:]

# init in every place that already re-inits the other switches
init_anchor = "  joystickSwitchInit();\n"
count = t.count(init_anchor)
if count == 0:
    raise SystemExit("no joystickSwitchInit() call found")
t = t.replace(init_anchor, "  joystickSwitchInit();\n  buttonInit();\n")
print(f"buttonInit() inserted after {count} joystickSwitchInit() call(s)")

# config apply: replace stale lazy call
stale = "  buttonInitIfNeeded();\n"
if stale in t:
    t = t.replace(stale, "  buttonInit();\n")
    print("stale buttonInitIfNeeded() replaced")

p.write_text(t, encoding="utf-8")
print("done")
