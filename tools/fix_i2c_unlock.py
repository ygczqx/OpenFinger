from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''static void hwBusBegin(int sda, int scl) {
  Wire.end();
  delayMicroseconds(300);
  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, INPUT_PULLUP);
  Wire.begin(sda, scl, 50000);
  Wire.setTimeOut(30);
  delayMicroseconds(400);
}'''
new = '''// I2C 总线解锁：从机在传输中途复位会一直把 SDA 拉低（bus lockup），
// 打 9 个 SCL 脉冲 + 一个 STOP 就能把它顶出来。
static void i2cBusUnlock(int sda, int scl) {
  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, OUTPUT);
  digitalWrite(scl, LOW);
  delayMicroseconds(10);

  for (int i = 0; i < 9; i++) {
    digitalWrite(scl, HIGH);
    delayMicroseconds(10);
    digitalWrite(scl, LOW);
    delayMicroseconds(10);
  }

  // 手动 STOP：SDA 低 -> SCL 高 -> SDA 高
  pinMode(sda, OUTPUT);
  digitalWrite(sda, LOW);
  delayMicroseconds(10);
  digitalWrite(scl, HIGH);
  delayMicroseconds(10);
  pinMode(sda, INPUT_PULLUP);
  delayMicroseconds(10);
}

static void hwBusBegin(int sda, int scl) {
  Wire.end();
  delayMicroseconds(300);

  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, INPUT_PULLUP);
  delayMicroseconds(200);

  // 每次打开总线前先尝试解锁（SDA 被拉低时非常有效）
  if (digitalRead(sda) == 0) {
    i2cBusUnlock(sda, scl);
  }

  Wire.begin(sda, scl, 50000);
  Wire.setTimeOut(30);
  delayMicroseconds(400);
}'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 总线解锁（9 时钟 + STOP）")
