from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = '''  // 重新打开总线：软复位后 ESP32 的 I2C 外设偶尔需要重建
  Wire.end();
  delay(5);
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(150);
  delay(30);'''
new = '''  // 重新打开总线：软复位后 ESP32 的 I2C 外设偶尔需要重建
  Wire.end();
  delay(5);
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(150);
  delay(30);

  // 量程 / 输出速率（BMI160 要求在 suspend 下写这些）
  imuWriteReg(0x41, 0x00);   // ACC_RANGE = ±2g
  imuWriteReg(0x43, 0x00);   // GYR_RANGE = ±2000 dps
  imuWriteReg(0x40, 0x28);   // ACC_CONF  = 100Hz, normal
  imuWriteReg(0x42, 0x28);   // GYR_CONF  = 100Hz, normal
  delay(5);

  // 进入 normal 模式（命令寄存器 0x7E）
  imuWriteReg(0x7E, 0x11);   // 加速度计 normal
  delay(50);
  imuWriteReg(0x7E, 0x15);   // 陀螺仪 normal
  delay(80);

  // 写配置后再次重建总线，避免总线被写操作卡住
  Wire.end();
  delay(5);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(80);
  delay(10);'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 恢复量程/ODR/normal 配置")
