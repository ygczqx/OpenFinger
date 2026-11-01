from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 移除待机/功耗模式相关常量与函数
rep('''// GUI 心跳：超过这个时间没收到 GUI 任何 UDP 包 → 进入待机（省电降温）
const unsigned long HOST_IDLE_TIMEOUT_MS = 15000;
const unsigned long STANDBY_HEARTBEAT_MS = 5000;
uint32_t lastHostUdpMs = 0;
static void applyPowerMode(bool active) {
  if (active) {
    setCpuFrequencyMhz(240);
  } else {
    setCpuFrequencyMhz(80);   // 待机跑 80MHz：功耗和发热都明显下降
  }
}
bool hostActive = true;   // 开机先按“在线”跑，15 秒没收到 GUI 包再转待机''',
'''// 待机功能已取消：设备连上 Wi-Fi 后始终按正常功率运行
const unsigned long STANDBY_HEARTBEAT_MS = 1500;
uint32_t lastHostUdpMs = 0;
bool hostActive = true;''',
    "移除功耗模式")

# 2) 收到 UDP 不再切换功耗
rep('''  // 收到 GUI 的任何 UDP 包都算"主机在线"，用于退出待机
  lastHostUdpMs = millis();
  if (!hostActive) {
    hostActive = true;
    applyPowerMode(true);
    Serial.println("HOST: GUI online, normal power");
  }''',
'''  lastHostUdpMs = millis();''',
    "移除上线切换")

# 3) loop 里去掉待机判断，只保留过热保护
rep('''  // 超过 15 秒没收到 GUI 的包 → 待机：停止采样、开 Wi-Fi 省电
  if (hostActive && (millis() - lastHostUdpMs) > HOST_IDLE_TIMEOUT_MS) {
    hostActive = false;
    applyPowerMode(false);
    Serial.println("HOST: GUI offline, standby (low power)");
  }

''', "", "移除待机判断")

rep('''  if (hostActive && !overheated) {
    pollImuOnly();
  }''',
'''  if (!overheated) {
    pollImuOnly();
  }''',
    "恢复常态采样")

# 4) 心跳恒定 1.5 秒
rep('''  const unsigned long interval = hostActive ? HEARTBEAT_INTERVAL_MS : STANDBY_HEARTBEAT_MS;
  if (!force && (now - lastHeartbeatMs) < interval) return;''',
'''  if (!force && (now - lastHeartbeatMs) < HEARTBEAT_INTERVAL_MS) return;''',
    "心跳固定间隔")

# 5) 开机不再设计时起点说明
rep('''  lastHostUdpMs = millis();                 // 开机即开始计时，15 秒无 GUI 包则待机''',
'''  lastHostUdpMs = millis();''',
    "清理注释")

p.write_text(t, encoding="utf-8")
print("done")
