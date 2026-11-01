from pathlib import Path

p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

anchor = '  if (line.startsWith("OFIMUCAL")) {'
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))

code = '''  if (line.startsWith("OFIMUSCAN")) {
    // 用法：OFIMUSCAN 1 2   （SDA SCL）
    int pins[2] = {-1, -1};
    int found = 0;
    {
      int i = 9;
      int count = 0;
      while (i < (int)line.length() && count < 2) {
        while (i < (int)line.length() && !isdigit(line[i])) i++;
        int value = 0;
        bool has = false;
        while (i < (int)line.length() && isdigit(line[i])) {
          value = value * 10 + (line[i] - '0');
          has = true;
          i++;
        }
        if (has) {
          pins[count++] = value;
        }
      }
      found = count;
    }

    if (found < 2) {
      Serial.println("OFIMUSCAN err: need 2 pins, e.g. OFIMUSCAN 1 2");
      return;
    }

#if OPENFINGER_IMU_ONLY
    hwBusBegin(pins[0], pins[1]);
#else
    Wire.end();
    pinMode(pins[0], INPUT_PULLUP);
    pinMode(pins[1], INPUT_PULLUP);
    Wire.begin(pins[0], pins[1], 50000);
    Wire.setTimeOut(30);
    delay(20);
#endif

    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]) + " ack=[";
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
    return;
  }

'''

t = t.replace(anchor, code + anchor, 1)
p.write_text(t, encoding="utf-8")
print("patched: OFIMUSCAN")
