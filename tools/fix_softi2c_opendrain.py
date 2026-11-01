from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# SDA 必须是"开漏"：高 = 释放（输入上拉），不能推挽拉高（会与从机冲突）
rep("static inline void si2cSdaHigh(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, HIGH); }",
    "static inline void si2cSdaHigh(int pin) { pinMode(pin, INPUT_PULLUP); }",
    "SDA 改开漏")

# 加总线恢复：SCL 打 9 个脉冲 + STOP，把卡住的从机放出来
rep('''static bool si2cReadRegs(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {''',
'''static void si2cBusRecover(int sda, int scl) {
  pinMode(sda, INPUT_PULLUP);
  for (int i = 0; i < 9; i++) {
    si2cSclLow(scl);
    si2cDelay();
    si2cSclHigh(scl);
    si2cDelay();
  }
  si2cStop(sda, scl);
}

static bool si2cReadRegs(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {''',
    "总线恢复函数")

# 初始化时先恢复总线
rep('''  pinMode(s->sda, INPUT_PULLUP);
  pinMode(s->scl, INPUT_PULLUP);
  delayMicroseconds(200);''',
'''  pinMode(s->sda, INPUT_PULLUP);
  pinMode(s->scl, OUTPUT);
  digitalWrite(s->scl, HIGH);
  delayMicroseconds(200);
  si2cBusRecover(s->sda, s->scl);
  delayMicroseconds(200);''',
    "初始化恢复总线")

p.write_text(t, encoding="utf-8")
print("done")
