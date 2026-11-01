from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 探测加重试 + 重开总线
rep('''  // 400kHz 在弱上拉 / 长杜邦线上会出现 ESP_ERR_TIMEOUT(263)，降到 100kHz 更稳
  Wire.begin(imuSdaPin, imuSclPin, 100000);
  Wire.setTimeOut(100);
  delay(20);

  // BMI160 的 I2C 地址由 SDO 决定：0x68 / 0x69
  imuAddress = 0x68;
  uint8_t chip = imuReadChipId(imuAddress);
  if (chip != 0xD1) {
    imuAddress = 0x69;
    chip = imuReadChipId(imuAddress);
  }

  if (chip != 0xD1) {
    imuChipId = chip;
    Serial.printf("BMI160 not found (chip id 0x%02X)\\n", chip);
    return false;
  }''',
'''  // 400kHz 在弱上拉 / 长杜邦线上会出现 ESP_ERR_TIMEOUT(263)，降到 100kHz 更稳
  Wire.end();
  delay(5);
  Wire.begin(imuSdaPin, imuSclPin, 100000);
  Wire.setTimeOut(100);
  delay(30);

  // BMI160 的 I2C 地址由 SDO 决定：0x68 / 0x69
  // 上电/软复位期间读回 0x00 属正常，重试几次再判定
  uint8_t chip = 0;
  for (int attempt = 0; attempt < 5 && chip != 0xD1; attempt++) {
    imuAddress = 0x68;
    chip = imuReadChipId(imuAddress);
    if (chip != 0xD1) {
      imuAddress = 0x69;
      chip = imuReadChipId(imuAddress);
    }

    if (chip != 0xD1) {
      delay(60);
    }
  }

  if (chip != 0xD1) {
    imuChipId = chip;
    Serial.printf("BMI160 not found (chip id 0x%02X)\\n", chip);
    return false;
  }''',
    "探测重试")

# 2) 已初始化且引脚未变时不要重复初始化
rep('''static void imuApplyConfig() {
  if (imuSdaPin < 0 || imuSclPin < 0) {
    imuPresent = false;
    return;
  }
  bmi160Begin();
}''',
'''static void imuApplyConfig() {
  static int lastSda = -2;
  static int lastScl = -2;

  if (imuSdaPin < 0 || imuSclPin < 0) {
    imuPresent = false;
    lastSda = -2;
    lastScl = -2;
    return;
  }

  // 引脚没变且已经识别到，就不重新初始化（避免把已就绪的传感器又软复位掉）
  if (imuPresent && imuSdaPin == lastSda && imuSclPin == lastScl) {
    return;
  }

  lastSda = imuSdaPin;
  lastScl = imuSclPin;
  bmi160Begin();
}''',
    "避免重复初始化")

p.write_text(t, encoding="utf-8")
print("done")
