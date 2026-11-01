from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("reverted:", label)


# 1) 撤掉正反两遍采样，恢复单遍
rep('''  // 串扰是一阶的：某通道的读数会被"紧挨着读的上一通道"拉偏。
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
'''  for (int i = 0; i < 5; i++) {
    const int value = readAveragedAdc(adcPins[i], ADC_SAMPLES);
    raw[i] = value < 0 ? 0 : value;
  }''',
    "正反两遍采样")

# 2) 撤掉 OFRAW 变量
rep('''
bool rawAdcDebug = false;           // 串口打印五指原始 ADC（OFRAW 1 打开 / OFRAW 0 关闭）''', "", "OFRAW 变量")

# 3) 撤掉 OFRAW 命令处理
rep('''  if (line.startsWith("OFRAW")) {
    rawAdcDebug = line.indexOf(" 0") < 0 && line.indexOf("=0") < 0;
    Serial.printf("OFRAW debug=%d\\n", rawAdcDebug ? 1 : 0);
    return;
  }

''', "", "OFRAW 命令")

# 4) 撤掉 OFRAW 打印
rep('''  if (rawAdcDebug && (adcSeq % 6) == 0) {
    Serial.printf("OFRAW,%d,%d,%d,%d,%d\\n", raw[0], raw[1], raw[2], raw[3], raw[4]);
  }

''', "", "OFRAW 打印")

p.write_text(t, encoding="utf-8")

left = t.count("rawAdcDebug") + t.count("OFRAW") + t.count("backward[")
print("残留（OFRAW/双采）:", left)
