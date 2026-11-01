from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) I2C 降到 100kHz + 设置超时（400kHz 在弱上拉/长线下会 ESP_ERR_TIMEOUT）
rep('''  Wire.begin(imuSdaPin, imuSclPin, 400000);
  delay(20);''',
'''  // 400kHz 在弱上拉 / 长杜邦线上会出现 ESP_ERR_TIMEOUT(263)，降到 100kHz 更稳
  Wire.begin(imuSdaPin, imuSclPin, 100000);
  Wire.setTimeOut(100);
  delay(20);''',
    "I2C 100kHz")

# 2) 读失败时计数并周期性打印，方便判断
rep('''  uint8_t raw[12];
  if (!imuReadRegs(0x12, raw, 12)) {
    return;
  }''',
'''  uint8_t raw[12];
  if (!imuReadRegs(0x12, raw, 12)) {
    static uint32_t readFailCount = 0;
    if ((readFailCount++ % 50) == 0) {
      Serial.printf("IMU read failed (%lu times)\\n", (unsigned long)readFailCount);
    }
    return;
  }''',
    "读失败计数")

p.write_text(t, encoding="utf-8")
print("done")
