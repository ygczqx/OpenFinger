from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 通道映射表（0=手背, 1..5=拇指..小指 各自挂在哪个 TCA 通道；-1 = 不用）
rep('''static ImuAxisState g_imus[OPENFINGER_IMU_CHANNELS];''',
'''static ImuAxisState g_imus[OPENFINGER_IMU_CHANNELS];
// 每个逻辑 IMU 对应的 TCA9548A 通道；-1 表示该位置不使用
static int g_imuChannelMap[OPENFINGER_IMU_CHANNELS] = {0, 1, 2, 3, 4, 5};''',
    "通道映射表")

# 2) 初始化/读取都按映射走
rep('''  // 没有多路复用时，总线上只有一个 BMI160，只初始化通道 0
  const uint8_t limit = OPENFINGER_IMU_MUX ? OPENFINGER_IMU_CHANNELS : 1;
  for (uint8_t ch = 0; ch < limit; ch++) {
    if (imuInitChannel(ch)) {
      g_imuCount++;
      Serial.printf("IMU: ch%d ok\\n", ch);
    }
  }''',
'''  // 没有多路复用时，总线上只有一个 BMI160，只初始化第一个启用的位置
  const uint8_t limit = OPENFINGER_IMU_MUX ? OPENFINGER_IMU_CHANNELS : 1;
  for (uint8_t slot = 0; slot < limit; slot++) {
    const int tca = g_imuChannelMap[slot];
    if (tca < 0) {
      continue;
    }
    if (imuInitChannel((uint8_t)tca)) {
      g_imuCount++;
      Serial.printf("IMU: slot%d (tca ch%d) ok\\n", slot, tca);
    }
  }''',
    "按映射初始化")

rep('''  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    imuUpdateChannel(ch, now);
  }''',
'''  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    const int tca = g_imuChannelMap[slot];
    if (tca < 0) {
      continue;
    }
    imuUpdateChannel((uint8_t)slot, (uint8_t)tca, now);
  }''',
    "按映射读取")

rep('static void imuUpdateChannel(uint8_t channel, uint32_t now) {',
    'static void imuUpdateChannel(uint8_t slot, uint8_t tcaChannel, uint32_t now) {',
    "函数签名")

rep('''  ImuAxisState* s = &g_imus[channel];
  if (!s->present) {
    return;
  }

  if (g_tcaPresent && !tcaSelectChannel(channel)) {
    return;
  }''',
'''  ImuAxisState* s = &g_imus[slot];
  if (!s->present) {
    return;
  }

  if (g_tcaPresent && !tcaSelectChannel(tcaChannel)) {
    return;
  }''',
    "读取用 tca 通道")

rep('''    Serial.printf("IMUF ch%u dt=%.4f''', '''    Serial.printf("IMUF slot%u dt=%.4f''', "调试输出")
rep('''                  channel, dt, axg, ayg, azg, gxr, gyr, gzr);''',
    '''                  slot, dt, axg, ayg, azg, gxr, gyr, gzr);''', "调试输出2")

# 3) 标定也按映射
rep('''  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    ImuAxisState* s = &g_imus[ch];
    if (!s->present) {
      continue;
    }''',
'''  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    const int tca = g_imuChannelMap[slot];
    if (tca < 0) {
      continue;
    }
    ImuAxisState* s = &g_imus[slot];
    if (!s->present) {
      continue;
    }''',
    "标定按映射")

rep('''      if (g_tcaPresent && !tcaSelectChannel(ch)) {
        break;
      }''',
'''      if (g_tcaPresent && !tcaSelectChannel((uint8_t)tca)) {
        break;
      }''',
    "标定选通道")

rep('''      Serial.printf("IMU: ch%d bias''', '''      Serial.printf("IMU: slot%d bias''', "标定日志")
rep('''                    s->gbias[0], s->gbias[1], s->gbias[2]);''',
    '''                    slot, s->gbias[0], s->gbias[1], s->gbias[2]);''', "标定日志2")

# 4) OFQ 里的通道号改成逻辑位置
rep('''    len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f",
                    (unsigned)ch, g_imus[ch].qw, g_imus[ch].qx, g_imus[ch].qy, g_imus[ch].qz);''',
'''    len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f",
                    (unsigned)ch, g_imus[ch].qw, g_imus[ch].qx, g_imus[ch].qy, g_imus[ch].qz);   // slot 序号''',
    "OFQ 说明")

# 5) 配置命令 imu_ch=0,1,2,3,4,5
rep('  String imuSerialText = getParam(query, "imu_serial");',
'''  String imuSerialText = getParam(query, "imu_serial");
  String imuChText = getParam(query, "imu_ch");''', "解析 imu_ch")

rep('''  if (imuConfigChanged) { imuApplyConfig(); }''',
'''  if (imuChText.length() > 0) {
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
  }

  if (imuConfigChanged) { imuApplyConfig(); }''',
    "应用 imu_ch")

# 6) 状态回显
rep('  json += ",\\"imu_mux\\":";',
'''  json += ",\\"imu_ch\\":\\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuChannelMap[slot]);
  }
  json += "\\"";
  json += ",\\"imu_mux\\":";''', "状态回显 imu_ch")

p.write_text(t, encoding="utf-8")
print("done")
