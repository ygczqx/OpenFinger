from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 主机在线状态与待机参数
rep("const unsigned long HEARTBEAT_INTERVAL_MS = 1500;",
'''const unsigned long HEARTBEAT_INTERVAL_MS = 1500;
// GUI 心跳：超过这个时间没收到 GUI 任何 UDP 包 → 进入待机（省电降温）
const unsigned long HOST_IDLE_TIMEOUT_MS = 15000;
const unsigned long STANDBY_HEARTBEAT_MS = 5000;
uint32_t lastHostUdpMs = 0;
bool hostActive = false;''',
    "待机参数")

# 2) 收到任何 UDP 就认为 GUI 在线
rep('''  int packetSize = udp.parsePacket();
  if (packetSize <= 0) {
    return;
  }''',
'''  int packetSize = udp.parsePacket();
  if (packetSize <= 0) {
    return;
  }

  // 收到 GUI 的任何 UDP 包都算"主机在线"，用于退出待机
  lastHostUdpMs = millis();
  if (!hostActive) {
    hostActive = true;
    WiFi.setSleep(false);
    Serial.println("HOST: GUI 上线，恢复正常功率");
  }''',
    "记录主机在线")

# 3) 支持 OFPING（GUI 心跳）
rep('  if (line.startsWith("OFIMUSCAN")) {',
'''  if (line.startsWith("OFPING")) {
    Serial.println("OFPONG");
    return;
  }

  if (line.startsWith("OFIMUSCAN")) {''',
    "OFPING 命令")

# 4) 状态里回显
rep('  json += ",\\"chip_temp_c\\":" + String((int)temperatureRead());',
'''  json += ",\\"chip_temp_c\\":" + String((int)temperatureRead());
  json += ",\\"host_active\\":" + String(hostActive ? "true" : "false");''',
    "状态回显")

# 5) loop 里待机判断
rep('''#if OPENFINGER_IMU_ONLY
  pollImuOnly();''',
'''#if OPENFINGER_IMU_ONLY
  // 超过 15 秒没收到 GUI 的包 → 待机：停止采样、开 Wi-Fi 省电
  if (hostActive && (millis() - lastHostUdpMs) > HOST_IDLE_TIMEOUT_MS) {
    hostActive = false;
    WiFi.setSleep(true);
    Serial.println("HOST: GUI 离线，进入待机（低功耗）");
  }

  if (hostActive) {
    pollImuOnly();
  }''',
    "待机判断")

# 6) 待机时心跳放慢
rep('''  if (!force && (now - lastHeartbeatMs) < HEARTBEAT_INTERVAL_MS) return;''',
'''  const unsigned long interval = hostActive ? HEARTBEAT_INTERVAL_MS : STANDBY_HEARTBEAT_MS;
  if (!force && (now - lastHeartbeatMs) < interval) return;''',
    "待机心跳放慢")

p.write_text(t, encoding="utf-8")
print("done")
