from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


rep(
    "int hapticPulseMs = 320;     // 震动时长（毫秒），可由 OFADC_CFG 配置",
    "int hapticPulseMs = 320;     // 震动时长（毫秒），可由 OFADC_CFG 配置\n"
    "bool hapticTestRequested = false;   // GUI 调完强度时触发一次试震",
    "标志",
)

rep(
    '  String hapticPulseText = getParam(query, "haptic_pulse_ms");',
    '  String hapticPulseText = getParam(query, "haptic_pulse_ms");\n'
    '  String hapticTestText = getParam(query, "haptic_test");',
    "解析",
)

rep(
    "  if (hapticPulseText.length() > 0) hapticPulseMs = hapticPulseText.toInt();",
    "  if (hapticPulseText.length() > 0) hapticPulseMs = hapticPulseText.toInt();\n"
    "  if (hapticTestText.length() > 0 && hapticTestText.toInt() != 0) hapticTestRequested = true;",
    "应用",
)

rep(
    '''  // 只在"按下的那一瞬间"触发一次短震，按住不放不会一直振
  if (pressed && !lastPressed) {
    stopAtMs = now + (uint32_t)hapticPulseMs;
  }''',
    '''  // 只在"按下的那一瞬间"触发一次短震，按住不放不会一直振
  if (pressed && !lastPressed) {
    stopAtMs = now + (uint32_t)hapticPulseMs;
  }

  // GUI 调完强度时的试震：立刻按当前时长震一次
  if (hapticTestRequested) {
    hapticTestRequested = false;
    stopAtMs = now + (uint32_t)hapticPulseMs;
  }''',
    "试震逻辑",
)

p.write_text(t, encoding="utf-8")
print("done")
