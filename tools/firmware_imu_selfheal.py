from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 连续失败就自动重初始化（Wire.end + begin + 重新配置）
rep('''  if (!readOk) {
    static uint32_t readFailCount = 0;
    if ((readFailCount++ % 50) == 0) {
      Serial.printf("IMU read failed (%lu times)\\n", (unsigned long)readFailCount);
    }
    return;
  }''',
'''  if (!readOk) {
    static uint32_t readFailCount = 0;
    static uint32_t consecutiveFail = 0;
    readFailCount++;
    consecutiveFail++;

    if ((readFailCount % 50) == 1) {
      Serial.printf("IMU read failed (%lu times)\\n", (unsigned long)readFailCount);
    }

    // 连续失败说明 I2C 总线/芯片状态卡住了：直接整条总线重来（扫描时这招有效）
    if (consecutiveFail >= 3) {
      consecutiveFail = 0;
      Serial.println("IMU: re-initialising bus");
      bmi160Begin();
    }
    return;
  }''',
    "失败自动重初始化")

p.write_text(t, encoding="utf-8")
print("done")
