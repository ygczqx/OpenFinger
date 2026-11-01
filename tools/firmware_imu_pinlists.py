from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 顶部声明
rep('''extern int g_imuCount;
extern bool g_tcaPresent;
extern int g_imuChannelMap[OPENFINGER_IMU_CHANNELS];
static void imuCalibrateBias();''',
'''extern int g_imuCount;
extern bool g_tcaPresent;
extern int g_imuSda[OPENFINGER_IMU_CHANNELS];
extern int g_imuScl[OPENFINGER_IMU_CHANNELS];
static void imuCalibrateBias();

// 解析 "1,3,5,7" 形式的引脚列表
static void parsePinList(const String& text, int* target, int count) {
  int index = 0;
  int i = 0;
  while (i < (int)text.length() && index < count) {
    while (i < (int)text.length() && (text[i] == ' ' || text[i] == ',')) i++;
    int sign = 1;
    if (i < (int)text.length() && (text[i] == '-' || text[i] == '+')) {
      if (text[i] == '-') sign = -1;
      i++;
    }
    int value = 0;
    bool hasDigit = false;
    while (i < (int)text.length() && isdigit(text[i])) {
      value = value * 10 + (text[i] - '0');
      hasDigit = true;
      i++;
    }
    if (hasDigit) {
      target[index++] = (value <= 48) ? sign * value : -1;
    }
  }
}''', "顶部声明")

# 2) 配置解析：imu_ch -> imu_sda / imu_scl 列表
rep('  String imuChText = getParam(query, "imu_ch");\n', "", "移除 imu_ch 参数")

rep('''  if (imuChText.length() > 0) {
    int slotIndex = 0;
    int i = 0;
    while (i < (int)imuChText.length() && slotIndex < OPENFINGER_IMU_CHANNELS) {
      while (i < (int)imuChText.length() && (imuChText[i] == ' ' || imuChText[i] == ',')) i++;
      int sign = 1;
      if (i < (int)imuChText.length() && (imuChText[i] == '-' || imuChText[i] == '+')) {
        if (imuChText[i] == '-') sign = -1;
        i++;
      }
      int value = 0;
      bool hasDigit = false;
      while (i < (int)imuChText.length() && isdigit(imuChText[i])) {
        value = value * 10 + (imuChText[i] - '0');
        hasDigit = true;
        i++;
      }
      if (hasDigit) {
        g_imuChannelMap[slotIndex] = (value <= 7) ? sign * value : -1;
        slotIndex++;
      }
    }
    imuConfigChanged = true;
  }''',
'''#if OPENFINGER_IMU_ONLY
  // imu_sda / imu_scl 支持逗号列表：每颗 IMU 各自一对引脚
  if (imuSdaText.length() > 0) {
    parsePinList(imuSdaText, g_imuSda, OPENFINGER_IMU_CHANNELS);
    imuConfigChanged = true;
  }
  if (imuSclText.length() > 0) {
    parsePinList(imuSclText, g_imuScl, OPENFINGER_IMU_CHANNELS);
    imuConfigChanged = true;
  }
#endif''', "配置解析改列表")

# 3) OFSTATUS：用引脚列表替代 imu_ch
rep('''  json += ",\\"imu_ch\\":\\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuChannelMap[slot]);
  }
  json += "\\"";''',
'''  json += ",\\"imu_sda\\":\\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuSda[slot]);
  }
  json += "\\"";
  json += ",\\"imu_scl\\":\\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuScl[slot]);
  }
  json += "\\"";''', "状态改引脚列表")

# 4) 去掉旧的单组 imu_sda/imu_scl 回显（会重复）
rep('''  json += ",\\"imu_sda\\":" + String(imuSdaPin);
  json += ",\\"imu_scl\\":" + String(imuSclPin);''',
'''#if !OPENFINGER_IMU_ONLY
  json += ",\\"imu_sda\\":" + String(imuSdaPin);
  json += ",\\"imu_scl\\":" + String(imuSclPin);
#endif''', "旧字段仅非 IMU 固件保留")

p.write_text(t, encoding="utf-8")
print("done")
