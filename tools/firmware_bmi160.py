from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label, optional=False):
    global t
    if t.count(old) == 0 and optional:
        print("skip:", label)
        return
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# ---------- 1) include ----------
if "#include <Wire.h>" not in t:
    anchor = "#include <WiFi.h>"
    if anchor not in t:
        raise SystemExit("找不到 WiFi include")
    t = t.replace(anchor, anchor + "\n#include <Wire.h>", 1)
    print("patched: include Wire")

# ---------- 2) 全局变量 ----------
rep("bool hapticTestRequested = false;   // GUI 调完强度时触发一次试震",
'''bool hapticTestRequested = false;   // GUI 调完强度时触发一次试震

// ---------- BMI160 IMU ----------
int imuSdaPin = -1;          // <0 表示不启用 IMU
int imuSclPin = -1;
int imuHz = 50;              // 上报频率
bool imuSerialDebug = false; // 同时在串口打印 OFIMU
bool imuPresent = false;
uint8_t imuChipId = 0;
uint8_t imuAddress = 0x68;
uint32_t imuSeq = 0;
uint32_t imuNextMs = 0;''',
    "IMU 全局变量")

# ---------- 3) BMI160 驱动 + 初始化 + 轮询（放在 setup 之前） ----------
rep("void setup() {",
'''// ================= BMI160（I2C） =================
static bool imuWriteReg(uint8_t reg, uint8_t value) {
  Wire.beginTransmission(imuAddress);
  Wire.write(reg);
  Wire.write(value);
  return Wire.endTransmission() == 0;
}

static bool imuReadRegs(uint8_t reg, uint8_t* buffer, size_t length) {
  Wire.beginTransmission(imuAddress);
  Wire.write(reg);
  if (Wire.endTransmission(false) != 0) {
    return false;
  }
  const size_t received = Wire.requestFrom((int)imuAddress, (int)length);
  if (received != length) {
    return false;
  }
  for (size_t i = 0; i < length; i++) {
    buffer[i] = (uint8_t)Wire.read();
  }
  return true;
}

static uint8_t imuReadChipId(uint8_t address) {
  Wire.beginTransmission(address);
  Wire.write((uint8_t)0x00);
  if (Wire.endTransmission(false) != 0) {
    return 0;
  }
  if (Wire.requestFrom((int)address, 1) != 1) {
    return 0;
  }
  return (uint8_t)Wire.read();
}

// 初始化 BMI160：软复位 → 量程/带宽 → 进入 normal 模式
static bool bmi160Begin() {
  imuPresent = false;
  imuChipId = 0;

  if (imuSdaPin < 0 || imuSclPin < 0) {
    return false;
  }

  Wire.begin(imuSdaPin, imuSclPin, 400000);
  delay(20);

  // BMI160 的 I2C 地址由 SDO 决定：0x68 / 0x69
  imuAddress = 0x68;
  uint8_t chip = imuReadChipId(imuAddress);
  if (chip != 0xD1) {
    imuAddress = 0x69;
    chip = imuReadChipId(imuAddress);
  }

  if (chip != 0xD1) {
    imuChipId = chip;
    Serial.printf("BMI160 not found (chip id 0x%02X)\\n", chip);
    return false;
  }

  imuChipId = chip;

  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(100);

  imuWriteReg(0x41, 0x00);   // ACC_RANGE  = ±2g
  imuWriteReg(0x43, 0x00);   // GYR_RANGE  = ±2000 dps
  imuWriteReg(0x40, 0x28);   // ACC_CONF   = 100Hz, normal
  imuWriteReg(0x42, 0x28);   // GYR_CONF   = 100Hz, normal

  imuWriteReg(0x7E, 0x11);   // 加速度计进入 normal
  delay(10);
  imuWriteReg(0x7E, 0x15);   // 陀螺仪进入 normal
  delay(60);

  imuPresent = true;
  imuNextMs = 0;
  Serial.printf("BMI160 ready addr=0x%02X sda=%d scl=%d hz=%d\\n", imuAddress, imuSdaPin, imuSclPin, imuHz);
  return true;
}

static void imuApplyConfig() {
  if (imuSdaPin < 0 || imuSclPin < 0) {
    imuPresent = false;
    return;
  }
  bmi160Begin();
}

// 读取一帧并上报：OFIMU,序号,毫秒,ax,ay,az(mg),gx,gy,gz(0.001 dps)
static void pollImu() {
  if (!imuPresent) {
    return;
  }

  const uint32_t now = millis();
  if ((int32_t)(now - imuNextMs) < 0) {
    return;
  }
  imuNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 50));

  uint8_t raw[12];
  if (!imuReadRegs(0x12, raw, 12)) {
    return;
  }

  const int16_t ax = (int16_t)((raw[1] << 8) | raw[0]);
  const int16_t ay = (int16_t)((raw[3] << 8) | raw[2]);
  const int16_t az = (int16_t)((raw[5] << 8) | raw[4]);
  const int16_t gx = (int16_t)((raw[7] << 8) | raw[6]);
  const int16_t gy = (int16_t)((raw[9] << 8) | raw[8]);
  const int16_t gz = (int16_t)((raw[11] << 8) | raw[10]);

  // ±2g -> 16384 LSB/g；±2000dps -> 16.4 LSB/(°/s)
  const long axMg = (long)ax * 1000L / 16384L;
  const long ayMg = (long)ay * 1000L / 16384L;
  const long azMg = (long)az * 1000L / 16384L;
  const long gxMdps = (long)gx * 10000L / 164L;
  const long gyMdps = (long)gy * 10000L / 164L;
  const long gzMdps = (long)gz * 10000L / 164L;

  char packet[128];
  const int len = snprintf(
      packet, sizeof(packet), "OFIMU,%lu,%lu,%ld,%ld,%ld,%ld,%ld,%ld\\n",
      (unsigned long)imuSeq++,
      (unsigned long)now,
      axMg, ayMg, azMg,
      gxMdps, gyMdps, gzMdps);

  if (len > 0 && WiFi.status() == WL_CONNECTED && udpTargetValid) {
    udp.beginPacket(hostIp, hostUdpPort);
    udp.write((const uint8_t*)packet, (size_t)len);
    udp.endPacket();
  }

  if (imuSerialDebug) {
    Serial.print(packet);
  }
}

void setup() {''',
    "BMI160 驱动")

# ---------- 4) setup 里初始化 ----------
rep('''  trackingEnabledCached = readTrackingEnabled();

  WiFi.mode(WIFI_STA);''',
'''  trackingEnabledCached = readTrackingEnabled();

  imuApplyConfig();

  WiFi.mode(WIFI_STA);''',
    "setup 初始化")

# ---------- 5) loop 里轮询 ----------
rep('''    sendHeartbeat();
    sendAdcFrame();''',
'''    sendHeartbeat();
    sendAdcFrame();
    pollImu();''',
    "loop 轮询")

# ---------- 6) OFSTATUS 增加 IMU 字段 ----------
rep('  json += ",\\"haptic_pulse_ms\\":" + String(hapticPulseMs);',
'''  json += ",\\"haptic_pulse_ms\\":" + String(hapticPulseMs);
  json += ",\\"imu_present\\":" + String(imuPresent ? "true" : "false");
  json += ",\\"imu_chip_id\\":" + String(imuChipId);
  json += ",\\"imu_sda\\":" + String(imuSdaPin);
  json += ",\\"imu_scl\\":" + String(imuSclPin);
  json += ",\\"imu_hz\\":" + String(imuHz);''',
    "OFSTATUS IMU 字段")

# ---------- 7) 配置命令解析 ----------
rep('  String hapticTestText = getParam(query, "haptic_test");',
'''  String hapticTestText = getParam(query, "haptic_test");
  String imuSdaText = getParam(query, "imu_sda");
  String imuSclText = getParam(query, "imu_scl");
  String imuHzText = getParam(query, "imu_hz");
  String imuSerialText = getParam(query, "imu_serial");''',
    "配置解析")

rep("  if (hapticTestText.length() > 0 && hapticTestText.toInt() != 0) hapticTestRequested = true;",
'''  if (hapticTestText.length() > 0 && hapticTestText.toInt() != 0) hapticTestRequested = true;

  bool imuConfigChanged = false;
  if (imuSdaText.length() > 0) { imuSdaPin = imuSdaText.toInt(); imuConfigChanged = true; }
  if (imuSclText.length() > 0) { imuSclPin = imuSclText.toInt(); imuConfigChanged = true; }
  if (imuHzText.length() > 0) { imuHz = imuHzText.toInt(); imuConfigChanged = true; }
  if (imuSerialText.length() > 0) { imuSerialDebug = imuSerialText.toInt() != 0; }
  if (imuConfigChanged) { imuApplyConfig(); }''',
    "配置应用")

p.write_text(t, encoding="utf-8")
print("done")
