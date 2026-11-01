from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 新增 I2C 扫描诊断命令 OFI2C
rep('  if (line.startsWith("OFSCAN")) {',
'''  if (line.startsWith("OFI2C")) {
    // 扫描 I2C 总线，打印有响应的地址 + 该地址 0x00/0x12 的读数，用于排查 BMI160 接线
    if (imuSdaPin < 0 || imuSclPin < 0) {
      Serial.println("OFI2C {\"error\":\"imu_sda/imu_scl 未配置\"}");
      return;
    }

    Wire.end();
    delay(5);
    pinMode(imuSdaPin, INPUT_PULLUP);
    pinMode(imuSclPin, INPUT_PULLUP);
    Wire.begin(imuSdaPin, imuSclPin, 50000);
    Wire.setTimeOut(50);
    delay(30);

    String out = "OFI2C {\\\"sda\\\":" + String(imuSdaPin) + ",\\\"scl\\\":" + String(imuSclPin) + ",\\\"found\\\":[";
    bool first = true;
    for (uint8_t addr = 0x08; addr < 0x78; addr++) {
      Wire.beginTransmission(addr);
      if (Wire.endTransmission(true) == 0) {
        uint8_t id00 = 0;
        uint8_t d12 = 0;
        Wire.beginTransmission(addr);
        Wire.write((uint8_t)0x00);
        if (Wire.endTransmission(true) == 0 && Wire.requestFrom((int)addr, 1) == 1) {
          id00 = (uint8_t)Wire.read();
        }
        Wire.beginTransmission(addr);
        Wire.write((uint8_t)0x12);
        if (Wire.endTransmission(true) == 0 && Wire.requestFrom((int)addr, 1) == 1) {
          d12 = (uint8_t)Wire.read();
        }
        if (!first) {
          out += ",";
        }
        first = false;
        out += "{\\\"addr\\\":" + String(addr) + ",\\\"reg00\\\":" + String(id00) + ",\\\"reg12\\\":" + String(d12) + "}";
      }
      delay(2);
    }
    out += "]}";
    Serial.println(out);
    imuPresent = false;   // 扫描后强制下次重新初始化
    return;
  }

  if (line.startsWith("OFSCAN")) {''',
    "OFI2C 扫描命令")

p.write_text(t, encoding="utf-8")
print("done")
