from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = '''  uint8_t raw[12];
  bool readOk = imuReadRegsBytewise(0x12, raw, 12);
  if (!readOk) {
    readOk = imuReadRegs(0x12, raw, 12);
  }'''
new = '''  uint8_t raw[12];
  // 加速度和陀螺分成两次独立读取：一次读 12 字节在这条总线上后半段会错位
  bool readOk = imuReadRegsBytewise(0x12, raw, 6);
  if (readOk) {
    delayMicroseconds(400);
    readOk = imuReadRegsBytewise(0x18, raw + 6, 6);
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 加速度/陀螺分开读")
