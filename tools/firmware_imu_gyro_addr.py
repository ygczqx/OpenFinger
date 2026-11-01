from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = '''  bool readOk = imuReadRegsBytewise(0x12, raw, 6);
  if (readOk) {
    delayMicroseconds(400);
    readOk = imuReadRegsBytewise(0x18, raw + 6, 6);
  }'''
new = '''  bool readOk = imuReadRegsBytewise(0x12, raw, 6);
  if (readOk) {
    delayMicroseconds(400);
    // BMI160 的陀螺仪数据在 0x0C~0x11（不是 0x18，0x18 附近是别的寄存器/计数器）
    readOk = imuReadRegsBytewise(0x0C, raw + 6, 6);
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 陀螺仪改读 0x0C~0x11")
