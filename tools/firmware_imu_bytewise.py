from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 增加逐字节读取（burst 读总线不干净时用）
rep('''static uint8_t imuReadChipId(uint8_t address) {''',
'''// 逐个寄存器读：burst 读在弱上拉/长线时容易超时，逐字节更稳
static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length) {
  for (size_t i = 0; i < length; i++) {
    Wire.beginTransmission(imuAddress);
    Wire.write((uint8_t)(startReg + i));
    if (Wire.endTransmission(false) != 0) {
      return false;
    }
    if (Wire.requestFrom((int)imuAddress, 1) != 1) {
      return false;
    }
    buffer[i] = (uint8_t)Wire.read();
    delayMicroseconds(200);
  }
  return true;
}

static uint8_t imuReadChipId(uint8_t address) {''',
    "逐字节读取")

# pollImu 里加兜底
rep('''  uint8_t raw[12];
  bool readOk = false;
  for (int attempt = 0; attempt < 3 && !readOk; attempt++) {
    readOk = imuReadRegs(0x12, raw, 12);
    if (!readOk) {
      delay(2);
    }
  }''',
'''  uint8_t raw[12];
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
    "逐字节兜底")

p.write_text(t, encoding="utf-8")
print("done")
