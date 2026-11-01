from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

anchor = '  if (line.startsWith("OFI2C")) {'
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))

code = '''  if (line.startsWith("OFIMUHEX")) {
    // 连续 dump 五次 0x12~0x1D 原始字节 + PMU 状态，用于判断寄存器是否在变
    for (int round = 0; round < 5; round++) {
      Wire.end();
      delayMicroseconds(200);
      Wire.begin(imuSdaPin, imuSclPin, 50000);
      Wire.setTimeOut(80);

      uint8_t d[12];
      bool ok = imuReadRegsBytewise(0x12, d, 12);
      uint8_t pmu = 0;
      imuReadRegsBytewise(0x03, &pmu, 1);

      String hex = "";
      for (int i = 0; i < 12; i++) {
        if (d[i] < 0x10) hex += "0";
        hex += String(d[i], HEX);
        if (i != 11) hex += " ";
      }
      Serial.printf("OFIMUHEX r=%d ok=%d pmu=0x%02X %s\\n", round, ok ? 1 : 0, pmu, hex.c_str());
      delay(120);
    }
    return;
  }

'''
t = t.replace(anchor, code + anchor, 1)
p.write_text(t, encoding="utf-8")
print("patched: OFIMUHEX 命令")
