from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# ---------- 1) IMU_ONLY 开关 ----------
rep('#ifndef OPENFINGER_FIRMWARE_VERSION',
'''#ifndef OPENFINGER_IMU_ONLY
#define OPENFINGER_IMU_ONLY 0     // 1 = 纯 IMU 固件（无电位器/摇杆/按键/马达）
#endif

#ifndef OPENFINGER_FIRMWARE_VERSION''',
    "IMU_ONLY 开关")

# ---------- 2) 多 IMU + Madgwick 模块（插在 setup 之前） ----------
rep("void setup() {",
'''// ================= 纯 IMU 模式：多 BMI160 + Madgwick =================
#if OPENFINGER_IMU_ONLY

#ifndef OPENFINGER_IMU_MUX
#define OPENFINGER_IMU_MUX 0      // 1 = 用 TCA9548A 多路复用（6 路）
#endif
#ifndef OPENFINGER_IMU_CHANNELS
#define OPENFINGER_IMU_CHANNELS 6 // 0=手背参考, 1..5=拇指..小指
#endif

static const uint8_t TCA9548A_ADDR = 0x70;

struct ImuAxisState {
  bool present = false;
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;
  float gbias[3] = {0.0f, 0.0f, 0.0f};   // 陀螺零偏 rad/s
  uint32_t lastMs = 0;
};

static ImuAxisState g_imus[OPENFINGER_IMU_CHANNELS];
static int g_imuCount = 0;
static bool g_tcaPresent = false;
static uint32_t g_qSeq = 0;
static uint32_t g_qNextMs = 0;

static void imuBusRestart() {
  Wire.end();
  delayMicroseconds(200);
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(60);
  delayMicroseconds(300);
}

static bool tcaSelectChannel(uint8_t channel) {
  Wire.beginTransmission(TCA9548A_ADDR);
  Wire.write((uint8_t)(1u << channel));
  return Wire.endTransmission(true) == 0;
}

static float invSqrtF(float x) {
  return 1.0f / sqrtf(x);
}

// Madgwick AHRS，6 轴（无磁力计）
static void madgwickUpdate(ImuAxisState* s, float ax, float ay, float az,
                           float gx, float gy, float gz, float dt) {
  if (dt <= 0.0f) {
    return;
  }

  const float norm = sqrtf(ax * ax + ay * ay + az * az);
  if (norm < 0.0001f) {
    return;
  }
  ax /= norm; ay /= norm; az /= norm;

  float q0 = s->qw, q1 = s->qx, q2 = s->qy, q3 = s->qz;

  const float _2q0 = 2.0f * q0, _2q1 = 2.0f * q1, _2q2 = 2.0f * q2, _2q3 = 2.0f * q3;
  const float _4q0 = 4.0f * q0, _4q1 = 4.0f * q1, _4q2 = 4.0f * q2;
  const float q1q1 = q1 * q1, q2q2 = q2 * q2, q3q3 = q3 * q3;

  float s0 = _4q0 * q2q2 + _2q2 * ax;
  float s1 = _4q1 * q3q3 - _2q3 * ax + 4.0f * q0 * q1 * az - _2q1 * (1.0f - 2.0f * (q1q1 + q3q3));
  float s2 = 4.0f * q0 * q0 * ay - _2q0 * az - _4q0 * q1q1 + 4.0f * q0 * q2 * az;
  float s3 = 4.0f * q0 * q0 * ax + _2q0 * ay - _4q0 * q2q2;

  const float sn = sqrtf(s0 * s0 + s1 * s1 + s2 * s2 + s3 * s3);
  if (sn > 0.0001f) {
    s0 /= sn; s1 /= sn; s2 /= sn; s3 /= sn;
  }

  const float beta = 0.08f;
  const float half = 0.5f * dt;

  q0 += (-_2q1 * s0 - _2q2 * s1 - _2q3 * s2) * beta * dt + half * (-q1 * gx - q2 * gy - q3 * gz);
  q1 += ( _2q0 * s0 + _2q2 * s2 - _2q3 * s1) * beta * dt + half * ( q0 * gx + q2 * gz - q3 * gy);
  q2 += ( _2q0 * s1 - _2q1 * s2 + _2q3 * s0) * beta * dt + half * ( q0 * gy - q1 * gz + q3 * gx);
  q3 += ( _2q0 * s2 + _2q1 * s1 - _2q2 * s0) * beta * dt + half * ( q0 * gz + q1 * gy - q2 * gx);

  const float qn = sqrtf(q0 * q0 + q1 * q1 + q2 * q2 + q3 * q3);
  s->qw = q0 / qn;
  s->qx = q1 / qn;
  s->qy = q2 / qn;
  s->qz = q3 / qn;
}

// 探测并初始化一个通道上的 BMI160（返回 true 表示存在）
static bool imuInitChannel(uint8_t channel) {
  if (g_tcaPresent && !tcaSelectChannel(channel)) {
    return false;
  }

  uint8_t chip = imuReadChipId(0x68);
  imuAddress = 0x68;
  if (chip != 0xD1) {
    chip = imuReadChipId(0x69);
    imuAddress = 0x69;
  }
  if (chip != 0xD1) {
    return false;
  }

  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(60);

  imuWriteReg(0x41, 0x00);   // ±2g
  imuWriteReg(0x43, 0x00);   // ±2000dps
  imuWriteReg(0x40, 0x28);   // 100Hz
  imuWriteReg(0x42, 0x28);   // 100Hz
  delay(5);
  imuWriteReg(0x7E, 0x11);
  delay(40);
  imuWriteReg(0x7E, 0x15);
  delay(60);

  ImuAxisState* s = &g_imus[channel];
  s->present = true;
  s->qw = 1.0f; s->qx = 0.0f; s->qy = 0.0f; s->qz = 0.0f;
  s->lastMs = millis();
  return true;
}

static void imuOnlyInit() {
  g_imuCount = 0;
  g_tcaPresent = false;

  if (imuSdaPin < 0 || imuSclPin < 0) {
    Serial.println("IMU: sda/scl 未配置");
    return;
  }

  imuBusRestart();

  if (OPENFINGER_IMU_MUX) {
    Wire.beginTransmission(TCA9548A_ADDR);
    g_tcaPresent = (Wire.endTransmission(true) == 0);
    Serial.printf("IMU: TCA9548A %s\\n", g_tcaPresent ? "found" : "NOT found");
  }

  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    if (imuInitChannel(ch)) {
      g_imuCount++;
      Serial.printf("IMU: ch%d ok\\n", ch);
    }
  }

  Serial.printf("IMU: %d sensor(s) ready\\n", g_imuCount);
}

// 读一个通道并更新融合
static void imuUpdateChannel(uint8_t channel, uint32_t now) {
  ImuAxisState* s = &g_imus[channel];
  if (!s->present) {
    return;
  }

  if (g_tcaPresent && !tcaSelectChannel(channel)) {
    return;
  }

  uint8_t raw[12];
  if (!imuReadRegsBytewise(0x12, raw, 6)) {
    return;
  }
  delayMicroseconds(300);
  if (!imuReadRegsBytewise(0x0C, raw + 6, 6)) {
    return;
  }

  const int16_t ax = (int16_t)((raw[1] << 8) | raw[0]);
  const int16_t ay = (int16_t)((raw[3] << 8) | raw[2]);
  const int16_t az = (int16_t)((raw[5] << 8) | raw[4]);
  const int16_t gx = (int16_t)((raw[7] << 8) | raw[6]);
  const int16_t gy = (int16_t)((raw[9] << 8) | raw[8]);
  const int16_t gz = (int16_t)((raw[11] << 8) | raw[10]);

  const float dt = s->lastMs == 0 ? (1.0f / 100.0f) : (float)(now - s->lastMs) / 1000.0f;
  s->lastMs = now;

  const float accScale = 1.0f / 16384.0f;                       // LSB/g
  const float gyroScale = (1.0f / 16.4f) * 0.017453292519943295f;  // LSB/(°/s) -> rad/s

  const float axg = ax * accScale, ayg = ay * accScale, azg = az * accScale;
  const float gxr = gx * gyroScale - s->gbias[0];
  const float gyr = gy * gyroScale - s->gbias[1];
  const float gzr = gz * gyroScale - s->gbias[2];

  madgwickUpdate(s, axg, ayg, azg, gxr, gyr, gzr, dt > 0.5f ? 0.01f : dt);
}

static void pollImuOnly() {
  const uint32_t now = millis();
  if ((int32_t)(now - g_qNextMs) < 0) {
    return;
  }
  g_qNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 100));

  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    imuUpdateChannel(ch, now);
  }

  // 上报：OFQ,seq,ms,n,ch,qw,qx,qy,qz,...
  char packet[256];
  int len = snprintf(packet, sizeof(packet), "OFQ,%lu,%lu,%d",
                     (unsigned long)g_qSeq++, (unsigned long)now, g_imuCount);
  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS && len > 0 && len < (int)sizeof(packet) - 48; ch++) {
    if (!g_imus[ch].present) {
      continue;
    }
    len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f",
                    (unsigned)ch, g_imus[ch].qw, g_imus[ch].qx, g_imus[ch].qy, g_imus[ch].qz);
  }
  len += snprintf(packet + len, sizeof(packet) - len, "\\n");

  if (len > 0 && WiFi.status() == WL_CONNECTED && udpTargetValid) {
    udp.beginPacket(hostIp, hostUdpPort);
    udp.write((const uint8_t*)packet, (size_t)len);
    udp.endPacket();
  }

  if (imuSerialDebug) {
    Serial.print(packet);
  }
}

// 陀螺零偏标定：静止采样取平均
static void imuCalibrateBias() {
  const int samples = 100;
  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    ImuAxisState* s = &g_imus[ch];
    if (!s->present) {
      continue;
    }

    double sum[3] = {0, 0, 0};
    int ok = 0;
    for (int i = 0; i < samples; i++) {
      if (g_tcaPresent && !tcaSelectChannel(ch)) {
        break;
      }
      uint8_t raw[6];
      if (!imuReadRegsBytewise(0x0C, raw, 6)) {
        continue;
      }
      sum[0] += (int16_t)((raw[1] << 8) | raw[0]);
      sum[1] += (int16_t)((raw[3] << 8) | raw[2]);
      sum[2] += (int16_t)((raw[5] << 8) | raw[4]);
      ok++;
      delay(5);
    }

    if (ok > 10) {
      const float scale = (1.0f / 16.4f) * 0.017453292519943295f;
      s->gbias[0] = (float)(sum[0] / ok) * scale;
      s->gbias[1] = (float)(sum[1] / ok) * scale;
      s->gbias[2] = (float)(sum[2] / ok) * scale;
      Serial.printf("IMU: ch%d bias %.4f %.4f %.4f rad/s\\n", ch,
                    s->gbias[0], s->gbias[1], s->gbias[2]);
    }
  }
}

#endif  // OPENFINGER_IMU_ONLY

void setup() {''',
    "IMU-only 模块")

p.write_text(t, encoding="utf-8")
print("done")
