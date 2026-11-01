from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 降到 ~100kHz
rep("static inline void si2cDelay() { delayMicroseconds(2); }   // ≈250 kHz",
    "static inline void si2cDelay() { delayMicroseconds(6); }   // ≈ 80~100 kHz（弱上拉也稳）",
    "降速")

# 2) SCL 用推挽输出拉高（不再依赖内部上拉）
rep('''static inline void si2cSclHigh(int pin) { pinMode(pin, INPUT_PULLUP); }''',
'''static inline void si2cSclHigh(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, HIGH); }''',
    "SCL 推挽拉高")

# 3) SDA 拉高也改成推挽后释放（先推挽拉高提高边沿，再切回输入读 ACK）
rep('''static inline void si2cSdaHigh(int pin) { pinMode(pin, INPUT_PULLUP); }''',
'''static inline void si2cSdaHigh(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, HIGH); }''',
    "SDA 推挽拉高")

# 4) ACK 读取前把 SDA 切回输入
rep('''  // ACK：主机释放 SDA，从机拉低
  si2cSdaHigh(sda);''',
'''  // ACK：主机释放 SDA（切输入），从机拉低
  pinMode(sda, INPUT_PULLUP);''',
    "ACK 读输入")

rep('''  uint8_t value = 0;
  si2cSdaHigh(sda);''',
'''  uint8_t value = 0;
  pinMode(sda, INPUT_PULLUP);   // 读数据前释放 SDA''',
    "读字节释放 SDA")

rep('''  if (ack) {
    si2cSdaLow(sda);
  } else {
    si2cSdaHigh(sda);
  }''',
'''  if (ack) {
    si2cSdaLow(sda);
  } else {
    pinMode(sda, INPUT_PULLUP);
  }''',
    "发 ACK/NACK")

# 5) 探测失败也打印，方便定位
rep('''  if (chip != 0xD1) {
    return false;
  }

  s->addr = addr;''',
'''  if (chip != 0xD1) {
    Serial.printf("IMU: slot%d no answer (sda=%d scl=%d)\\n", slot, s->sda, s->scl);
    return false;
  }

  s->addr = addr;''',
    "失败日志")

p.write_text(t, encoding="utf-8")
print("done")
