from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 用硬件 Wire 的读寄存器（带总线重建），替代软 I2C
rep('''static bool si2cReadRegs(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {''',
'''// 硬件 I2C：切换到指定引脚（每条总线都重新初始化，这条总线上很稳）
static void hwBusBegin(int sda, int scl) {
  Wire.end();
  delayMicroseconds(300);
  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, INPUT_PULLUP);
  Wire.begin(sda, scl, 50000);
  Wire.setTimeOut(60);
  delayMicroseconds(500);
}

static bool hwReadRegs(uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {
  imuAddress = addr;
  return imuReadRegsBytewise(reg, buffer, length);
}

static bool si2cReadRegs(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {''',
    "硬件 I2C 辅助")

# 2) 初始化改用硬件 I2C
rep('''  pinMode(s->sda, INPUT_PULLUP);
  pinMode(s->scl, OUTPUT);
  digitalWrite(s->scl, HIGH);
  delayMicroseconds(200);
  si2cBusRecover(s->sda, s->scl);
  delayMicroseconds(200);

  uint8_t chip = 0;
  uint8_t addr = 0x68;
  for (int attempt = 0; attempt < 3 && chip != 0xD1; attempt++) {
    uint8_t id = 0;
    if (si2cReadRegs(s->sda, s->scl, 0x68, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x68;
      break;
    }
    if (si2cReadRegs(s->sda, s->scl, 0x69, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x69;
      break;
    }
    delay(20);
  }''',
'''  hwBusBegin(s->sda, s->scl);

  uint8_t chip = 0;
  uint8_t addr = 0x68;
  for (int attempt = 0; attempt < 3 && chip != 0xD1; attempt++) {
    uint8_t id = 0;
    if (hwReadRegs(0x68, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x68;
      break;
    }
    if (hwReadRegs(0x69, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x69;
      break;
    }
    delay(20);
  }''', "初始化硬件 I2C")

# 3) 初始化里的写寄存器也改成硬件 I2C
rep('''  s->addr = addr;
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0xB6);   // soft reset
  delay(60);
  si2cWriteReg(s->sda, s->scl, addr, 0x41, 0x00);   // ±2g
  si2cWriteReg(s->sda, s->scl, addr, 0x43, 0x00);   // ±2000dps
  si2cWriteReg(s->sda, s->scl, addr, 0x40, 0x28);   // 100Hz
  si2cWriteReg(s->sda, s->scl, addr, 0x42, 0x28);
  delay(5);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x11);
  delay(40);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x15);
  delay(60);''',
'''  s->addr = addr;
  imuAddress = addr;
  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(60);
  hwBusBegin(s->sda, s->scl);   // 复位后重建总线（之前验证过必须这样）
  imuAddress = addr;
  imuWriteReg(0x41, 0x00);   // ±2g
  imuWriteReg(0x43, 0x00);   // ±2000dps
  imuWriteReg(0x40, 0x28);   // 100Hz
  imuWriteReg(0x42, 0x28);
  delay(5);
  imuWriteReg(0x7E, 0x11);
  delay(40);
  imuWriteReg(0x7E, 0x15);
  delay(60);
  hwBusBegin(s->sda, s->scl);''', "初始化写寄存器")

# 4) 读取改用硬件 I2C
rep('''  uint8_t acc[6];
  if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x12, acc, 6)) {
    s->failCount++;
    return;
  }
  uint8_t gyr[6];
  if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, gyr, 6)) {
    s->failCount++;
    return;
  }''',
'''  uint8_t acc[6];
  if (!hwReadRegs(s->addr, 0x12, acc, 6)) {
    s->failCount++;
    return;
  }
  uint8_t gyr[6];
  if (!hwReadRegs(s->addr, 0x0C, gyr, 6)) {
    s->failCount++;
    return;
  }''', "读取硬件 I2C")

# 5) 每帧切换一次总线，并把各通道读一遍
rep('''  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    imuUpdateSlot(slot, now);
  }''',
'''  bool busReady = false;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (!g_imus[slot].present) {
      continue;
    }
    if (!busReady) {
      hwBusBegin(g_imus[slot].sda, g_imus[slot].scl);
      busReady = true;
    }
    imuUpdateSlot(slot, now);
  }''', "每帧总线")

# 6) 标定也用硬件 I2C
rep('''      uint8_t gyr[6];
      if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, gyr, 6)) {
        continue;
      }''',
'''      uint8_t gyr[6];
      if (!hwReadRegs(s->addr, 0x0C, gyr, 6)) {
        continue;
      }''', "标定硬件 I2C")

p.write_text(t, encoding="utf-8")
print("done")
