from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 五指：正反两遍交错采样，取平均，抵消"前一个通道污染后一个通道"的一阶串扰
rep('''  for (int i = 0; i < 5; i++) {
    const int value = readAveragedAdc(adcPins[i], ADC_SAMPLES);
    raw[i] = value < 0 ? 0 : value;
  }''',
'''  // 串扰是一阶的：某通道的读数会被"紧挨着读的上一通道"拉偏。
  // 正序读一遍、再倒序读一遍取平均，两边受污染的方向相反，可以互相抵消。
  for (int i = 0; i < 5; i++) {
    const int value = readAveragedAdc(adcPins[i], ADC_SAMPLES);
    raw[i] = value < 0 ? 0 : value;
  }

  int backward[5] = {0, 0, 0, 0, 0};
  for (int i = 4; i >= 0; i--) {
    const int value = readAveragedAdc(adcPins[i], ADC_SAMPLES);
    backward[i] = value < 0 ? 0 : value;
  }

  for (int i = 0; i < 5; i++) {
    raw[i] = (raw[i] + backward[i]) / 2;
  }''',
    "正反两遍采样")

p.write_text(t, encoding="utf-8")
print("done")
