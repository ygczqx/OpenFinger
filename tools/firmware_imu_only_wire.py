from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# setup：IMU-only 时跳过电位器/摇杆/按键/电池初始化
rep('''  ledInit();
  batteryInit();
  trackingSwitchInit();
  joystickSwitchInit();
  buttonInit();
  trackingEnabledCached = readTrackingEnabled();

  analogReadResolution(12);
  analogSetAttenuation(ADC_11db);

  loadRuntimeConfig();
  batteryInit();
  trackingSwitchInit();
  joystickSwitchInit();
  buttonInit();
  trackingEnabledCached = readTrackingEnabled();

  imuApplyConfig();''',
'''  ledInit();

  loadRuntimeConfig();

#if !OPENFINGER_IMU_ONLY
  batteryInit();
  trackingSwitchInit();
  joystickSwitchInit();
  buttonInit();
  trackingEnabledCached = readTrackingEnabled();

  analogReadResolution(12);
  analogSetAttenuation(ADC_11db);

  batteryInit();
  trackingSwitchInit();
  joystickSwitchInit();
  buttonInit();
  trackingEnabledCached = readTrackingEnabled();

  imuApplyConfig();
#else
  imuOnlyInit();
#endif''',
    "setup 分流")

# loop：IMU-only 时不跑 ADC/摇杆/按键/马达
rep('''  // readTrackingEnabled() 内部就会更新 trackingEnabledCached，
  // 旧写法 "拿返回值和缓存比较" 永远相等，整段是死代码。改成前后对比。
  const bool trackingBefore = trackingEnabledCached;
  readTrackingEnabled();
  if (trackingEnabledCached != trackingBefore) {
    printSerialStatus();
  }

  handleWifiLink();

  pollImu();

  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
    sendAdcFrame();
  } else if (!identifyActive) {
    ledSet(false);
  }''',
'''  handleWifiLink();

#if OPENFINGER_IMU_ONLY
  pollImuOnly();
  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
  } else if (!identifyActive) {
    ledSet(false);
  }
#else
  // readTrackingEnabled() 内部就会更新 trackingEnabledCached，
  // 旧写法 "拿返回值和缓存比较" 永远相等，整段是死代码。改成前后对比。
  const bool trackingBefore = trackingEnabledCached;
  readTrackingEnabled();
  if (trackingEnabledCached != trackingBefore) {
    printSerialStatus();
  }

  pollImu();

  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
    sendAdcFrame();
  } else if (!identifyActive) {
    ledSet(false);
  }
#endif''',
    "loop 分流")

# 命令：OFIMUCAL
rep('  if (line.startsWith("OFIMUHEX")) {',
'''  if (line.startsWith("OFIMUCAL")) {
#if OPENFINGER_IMU_ONLY
    imuCalibrateBias();
    Serial.println("OFIMUCAL done");
#else
    Serial.println("OFIMUCAL: 仅 IMU 固件支持");
#endif
    return;
  }

  if (line.startsWith("OFIMUHEX")) {''',
    "OFIMUCAL 命令")

# OFSTATUS：IMU-only 时上报传感器数量
rep('  json += ",\\"imu_hz\\":" + String(imuHz);',
'''  json += ",\\"imu_hz\\":" + String(imuHz);
#if OPENFINGER_IMU_ONLY
  json += ",\\"imu_only\\":true";
  json += ",\\"imu_sensors\\":" + String(g_imuCount);
  json += ",\\"imu_mux\\":";
  json += String(g_tcaPresent ? "true" : "false");
#else
  json += ",\\"imu_only\\":false";
#endif''',
    "OFSTATUS IMU 数量")

p.write_text(t, encoding="utf-8")
print("done")
