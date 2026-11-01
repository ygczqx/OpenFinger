from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 每次采样前重建总线（扫描路径证明这样能读通）
rep('''  uint8_t raw[12];
  bool readOk = false;
  for (int attempt = 0; attempt < 3 && !readOk; attempt++) {
    readOk = imuReadRegs(0x12, raw, 12);
    if (!readOk) {
      delay(2);
    }
  }

  // burst 读失败就退回逐字节读
  if (!readOk) {
    readOk = imuReadRegsBytewise(0x12, raw, 12);
    static bool loggedBytewise = false;
    if (readOk && !loggedBytewise) {
      loggedBytewise = true;
      Serial.println("IMU: using byte-wise read (burst read unsupported on this wiring)");
    }
  }''',
'''  // 这个模块在跑起 ADC/UDP 之后，长连接 I2C 会超时；每帧重建总线最稳（扫描路径验证过）
  Wire.end();
  delayMicroseconds(200);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(80);

  uint8_t raw[12];
  bool readOk = imuReadRegsBytewise(0x12, raw, 12);
  if (!readOk) {
    readOk = imuReadRegs(0x12, raw, 12);
  }''',
    "每帧重建总线 + 逐字节读")

p.write_text(t, encoding="utf-8")
print("done")
