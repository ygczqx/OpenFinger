from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(100);

  imuWriteReg(0x41, 0x00);   // ACC_RANGE  = ±2g
  imuWriteReg(0x43, 0x00);   // GYR_RANGE  = ±2000 dps
  imuWriteReg(0x40, 0x28);   // ACC_CONF   = 100Hz, normal
  imuWriteReg(0x42, 0x28);   // GYR_CONF   = 100Hz, normal

  imuWriteReg(0x7E, 0x11);   // 加速度计进入 normal
  delay(10);
  imuWriteReg(0x7E, 0x15);   // 陀螺仪进入 normal
  delay(60);'''
new = '''  // 注意：BMI160 的配置写入在部分模块上会让总线卡死（扫描能读、写入后读不动）。
  // 先走"最小初始化"：软复位后直接开始读数据，读通再逐步加配置。
  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(120);

  // 重新打开总线：软复位后 ESP32 的 I2C 外设偶尔需要重建
  Wire.end();
  delay(5);
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(150);
  delay(30);'''
if t.count(old) != 1:
    raise SystemExit("config block count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 最小初始化（先不做配置写入）")
