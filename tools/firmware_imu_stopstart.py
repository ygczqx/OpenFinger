from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 改成 STOP + 重新 START（有些总线配置下 repeated-start 会超时）
rep('''static bool imuReadRegs(uint8_t reg, uint8_t* buffer, size_t length) {
  Wire.beginTransmission(imuAddress);
  Wire.write(reg);
  if (Wire.endTransmission(false) != 0) {
    return false;
  }
  const size_t received = Wire.requestFrom((int)imuAddress, (int)length);''',
'''static bool imuReadRegs(uint8_t reg, uint8_t* buffer, size_t length) {
  Wire.beginTransmission(imuAddress);
  Wire.write(reg);
  if (Wire.endTransmission(true) != 0) {   // 用 STOP + 重新 START，兼容性更好
    return false;
  }
  delayMicroseconds(300);
  const size_t received = Wire.requestFrom((int)imuAddress, (int)length);''',
    "burst 读改 STOP-START")

rep('''    Wire.beginTransmission(imuAddress);
    Wire.write((uint8_t)(startReg + i));
    if (Wire.endTransmission(false) != 0) {
      return false;
    }
    if (Wire.requestFrom((int)imuAddress, 1) != 1) {
      return false;
    }''',
'''    Wire.beginTransmission(imuAddress);
    Wire.write((uint8_t)(startReg + i));
    if (Wire.endTransmission(true) != 0) {
      return false;
    }
    delayMicroseconds(300);
    if (Wire.requestFrom((int)imuAddress, 1) != 1) {
      return false;
    }''',
    "逐字节读改 STOP-START")

# 芯片 ID 读取也统一
rep('''  Wire.beginTransmission(address);
  Wire.write((uint8_t)0x00);
  if (Wire.endTransmission(false) != 0) {
    return 0;
  }''',
'''  Wire.beginTransmission(address);
  Wire.write((uint8_t)0x00);
  if (Wire.endTransmission(true) != 0) {
    return 0;
  }
  delayMicroseconds(300);''',
    "芯片ID读改 STOP-START")

p.write_text(t, encoding="utf-8")
print("done")
