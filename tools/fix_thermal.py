from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 待机不再动 Wi-Fi 省电（那条路反而更热），改成降 CPU 频率
rep('''  lastHostUdpMs = millis();
  if (!hostActive) {
    hostActive = true;
    WiFi.setSleep(false);
    Serial.println("HOST: GUI 上线，恢复正常功率");
  }''',
'''  lastHostUdpMs = millis();
  if (!hostActive) {
    hostActive = true;
    applyPowerMode(true);
    Serial.println("HOST: GUI online, normal power");
  }''',
    "上线切正常功耗")

rep('''  if (hostActive && (millis() - lastHostUdpMs) > HOST_IDLE_TIMEOUT_MS) {
    hostActive = false;
    WiFi.setSleep(true);
    Serial.println("HOST: GUI 离线，进入待机（低功耗）");
  }''',
'''  if (hostActive && (millis() - lastHostUdpMs) > HOST_IDLE_TIMEOUT_MS) {
    hostActive = false;
    applyPowerMode(false);
    Serial.println("HOST: GUI offline, standby (low power)");
  }''',
    "离线切低功耗")

# 2) 功耗模式：降 CPU 频率省电降温（Wi-Fi 保持原样，避免反而更热）
rep("uint32_t lastHostUdpMs = 0;",
'''uint32_t lastHostUdpMs = 0;
static void applyPowerMode(bool active) {
  if (active) {
    setCpuFrequencyMhz(240);
  } else {
    setCpuFrequencyMhz(80);   // 待机跑 80MHz：功耗和发热都明显下降
  }
}''',
    "applyPowerMode")

# 3) 过热保护：超过 90°C 强制停 IMU 采样
rep('''  if (hostActive) {
    pollImuOnly();
  }''',
'''  // 过热保护：结温过高时停止 IMU 采样，先保命
  static uint32_t lastTempCheckMs = 0;
  static bool overheated = false;
  if (millis() - lastTempCheckMs > 2000) {
    lastTempCheckMs = millis();
    const int chipTemp = (int)temperatureRead();
    if (!overheated && chipTemp >= 90) {
      overheated = true;
      Serial.printf("THERMAL: %d C, IMU polling paused\\n", chipTemp);
    } else if (overheated && chipTemp <= 75) {
      overheated = false;
      Serial.printf("THERMAL: %d C, IMU polling resumed\\n", chipTemp);
    }
  }

  if (hostActive && !overheated) {
    pollImuOnly();
  }''',
    "过热保护")

p.write_text(t, encoding="utf-8")
print("done")
