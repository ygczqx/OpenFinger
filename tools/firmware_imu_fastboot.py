from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 默认全部不启用（避免开机盲探 6 组引脚导致启动很慢/复位）
rep("int g_imuSda[OPENFINGER_IMU_CHANNELS] = {1, 3, 5, 7, 9, 11};\nint g_imuScl[OPENFINGER_IMU_CHANNELS] = {2, 4, 6, 8, 10, 12};",
    "int g_imuSda[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};\nint g_imuScl[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};",
    "默认不启用")

# 2) 探测更快失败
rep("  Wire.setTimeOut(60);\n  delayMicroseconds(500);",
    "  Wire.setTimeOut(30);\n  delayMicroseconds(400);",
    "探测超时缩短")

rep("  for (int attempt = 0; attempt < 3 && chip != 0xD1; attempt++) {",
    "  for (int attempt = 0; attempt < 2 && chip != 0xD1; attempt++) {",
    "重试次数")

# 3) 引脚列表持久化：配置后存 NVS，开机读回
rep('''  if (imuSdaText.length() > 0) {
    parsePinList(imuSdaText, g_imuSda, OPENFINGER_IMU_CHANNELS);
    imuConfigChanged = true;
  }
  if (imuSclText.length() > 0) {
    parsePinList(imuSclText, g_imuScl, OPENFINGER_IMU_CHANNELS);
    imuConfigChanged = true;
  }''',
'''  if (imuSdaText.length() > 0) {
    parsePinList(imuSdaText, g_imuSda, OPENFINGER_IMU_CHANNELS);
    prefs.putString("imu_sda_list", imuSdaText);
    imuConfigChanged = true;
  }
  if (imuSclText.length() > 0) {
    parsePinList(imuSclText, g_imuScl, OPENFINGER_IMU_CHANNELS);
    prefs.putString("imu_scl_list", imuSclText);
    imuConfigChanged = true;
  }''', "持久化引脚列表")

# 4) 开机加载引脚列表
rep('''  {
    String savedMap = prefs.getString("imu_map", "");
    if (savedMap.length() > 0) {
      imuApplyMapText(savedMap);
    }
  }''',
'''  {
    String savedMap = prefs.getString("imu_map", "");
    if (savedMap.length() > 0) {
      imuApplyMapText(savedMap);
    }
  }

#if OPENFINGER_IMU_ONLY
  {
    String savedSda = prefs.getString("imu_sda_list", "");
    String savedScl = prefs.getString("imu_scl_list", "");
    if (savedSda.length() > 0) {
      parsePinList(savedSda, g_imuSda, OPENFINGER_IMU_CHANNELS);
    }
    if (savedScl.length() > 0) {
      parsePinList(savedScl, g_imuScl, OPENFINGER_IMU_CHANNELS);
    }
  }
#endif''', "开机加载引脚列表")

p.write_text(t, encoding="utf-8")
print("done")
