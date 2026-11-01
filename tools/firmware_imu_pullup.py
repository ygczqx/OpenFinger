from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 打开内部上拉 + 降到 50kHz（模块没上拉电阻时这是关键）
rep('''  Wire.end();
  delay(5);
  Wire.begin(imuSdaPin, imuSclPin, 100000);
  Wire.setTimeOut(100);
  delay(30);''',
'''  Wire.end();
  delay(5);

  // 很多 BMI160 小板没焊上拉，靠芯片内部上拉先顶一下；速率降到 50kHz 提高容错
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);

  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(150);
  delay(30);''',
    "内部上拉 + 50kHz")

# 2) 数据读取加 3 次重试
rep('''  uint8_t raw[12];
  if (!imuReadRegs(0x12, raw, 12)) {''',
'''  uint8_t raw[12];
  bool readOk = false;
  for (int attempt = 0; attempt < 3 && !readOk; attempt++) {
    readOk = imuReadRegs(0x12, raw, 12);
    if (!readOk) {
      delay(2);
    }
  }

  if (!readOk) {''',
    "读取重试")

p.write_text(t, encoding="utf-8")
print("done")
