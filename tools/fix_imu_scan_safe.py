from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]) + " ack=[";
    bool firstAck = true;
    for (uint8_t addr = 0x08; addr < 0x78; addr++) {
      Wire.beginTransmission(addr);
      if (Wire.endTransmission(true) == 0) {
        uint8_t id = 0;
        imuAddress = addr;
        imuReadRegsBytewise(0x00, &id, 1);
        if (!firstAck) {
          out += ",";
        }
        firstAck = false;
        out += "0x" + String(addr, HEX) + "(id=0x" + String(id, HEX) + ")";
      }
      delay(2);
    }
    out += "]";
    Serial.println(out);
    return;'''
new = '''    // 只探测 BMI160 可能的两个地址，避免长时间总线操作把设备卡住
    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]) + " ack=[";
    bool firstAck = true;
    const uint8_t addrs[2] = {0x68, 0x69};
    for (int k = 0; k < 2; k++) {
      const uint8_t addr = addrs[k];
      Wire.beginTransmission(addr);
      const uint8_t err = Wire.endTransmission(true);
      uint8_t id = 0;
      if (err == 0) {
        imuAddress = addr;
        imuReadRegsBytewise(0x00, &id, 1);
      }
      if (!firstAck) {
        out += ",";
      }
      firstAck = false;
      out += "0x" + String(addr, HEX) + "(err=" + String(err) + ",id=0x" + String(id, HEX) + ")";
      delay(5);
    }
    out += "]";
    Serial.println(out);
    return;'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 扫描只探 0x68/0x69")
