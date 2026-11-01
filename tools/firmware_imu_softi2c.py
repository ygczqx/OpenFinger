from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

start_marker = "// ================= 纯 IMU 模式：多 BMI160 + Madgwick ================="
end_marker = "#endif  // OPENFINGER_IMU_ONLY"

i = t.find(start_marker)
j = t.find(end_marker)
if i < 0 or j < 0 or j <= i:
    raise SystemExit("找不到 IMU-only 代码块")

new_block = r'''// ================= 纯 IMU 模式：每颗 BMI160 独占一对 I2C 引脚 =================
#if OPENFINGER_IMU_ONLY

struct ImuAxisState {
  bool present = false;
  uint8_t addr = 0x68;
  int sda = -1;
  int scl = -1;
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;
  float roll = 0.0f, pitch = 0.0f, yaw = 0.0f;
  float gbias[3] = {0.0f, 0.0f, 0.0f};
  uint32_t lastMs = 0;
  uint32_t failCount = 0;
};

static ImuAxisState g_imus[OPENFINGER_IMU_CHANNELS];
int g_imuCount = 0;
bool g_tcaPresent = false;          // 已废弃（不再使用 TCA9548A），保留字段兼容
int g_imuSda[OPENFINGER_IMU_CHANNELS] = {1, 3, 5, 7, 9, 11};
int g_imuScl[OPENFINGER_IMU_CHANNELS] = {2, 4, 6, 8, 10, 12};
static uint32_t g_qSeq = 0;
static uint32_t g_qNextMs = 0;

// ---------------- 软件 I2C（bit-bang，任意 GPIO） ----------------
static inline void si2cDelay() { delayMicroseconds(2); }   // ≈250 kHz

static inline void si2cSdaHigh(int pin) { pinMode(pin, INPUT_PULLUP); }
static inline void si2cSdaLow(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, LOW); }
static inline void si2cSclHigh(int pin) { pinMode(pin, INPUT_PULLUP); }
static inline void si2cSclLow(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, LOW); }

static void si2cStart(int sda, int scl) {
  si2cSdaHigh(sda);
  si2cSclHigh(scl);
  si2cDelay();
  si2cSdaLow(sda);
  si2cDelay();
  si2cSclLow(scl);
  si2cDelay();
}

static void si2cStop(int sda, int scl) {
  si2cSdaLow(sda);
  si2cDelay();
  si2cSclHigh(scl);
  si2cDelay();
  si2cSdaHigh(sda);
  si2cDelay();
}

static bool si2cWriteByte(int sda, int scl, uint8_t value) {
  for (int bit = 7; bit >= 0; bit--) {
    if ((value >> bit) & 1) {
      si2cSdaHigh(sda);
    } else {
      si2cSdaLow(sda);
    }
    si2cDelay();
    si2cSclHigh(scl);
    si2cDelay();
    si2cSclLow(scl);
    si2cDelay();
  }

  // ACK：主机释放 SDA，从机拉低
  si2cSdaHigh(sda);
  si2cDelay();
  si2cSclHigh(scl);
  si2cDelay();
  const bool ack = digitalRead(sda) == 0;
  si2cSclLow(scl);
  si2cDelay();
  return ack;
}

static uint8_t si2cReadByte(int sda, int scl, bool ack) {
  uint8_t value = 0;
  si2cSdaHigh(sda);

  for (int bit = 7; bit >= 0; bit--) {
    si2cDelay();
    si2cSclHigh(scl);
    si2cDelay();
    if (digitalRead(sda)) {
      value |= (uint8_t)(1u << bit);
    }
    si2cSclLow(scl);
    si2cDelay();
  }

  if (ack) {
    si2cSdaLow(sda);
  } else {
    si2cSdaHigh(sda);
  }

  si2cDelay();
  si2cSclHigh(scl);
  si2cDelay();
  si2cSclLow(scl);
  si2cDelay();
  si2cSdaHigh(sda);
  return value;
}

static bool si2cReadRegs(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {
  si2cStart(sda, scl);
  if (!si2cWriteByte(sda, scl, (uint8_t)(addr << 1))) {
    si2cStop(sda, scl);
    return false;
  }
  if (!si2cWriteByte(sda, scl, reg)) {
    si2cStop(sda, scl);
    return false;
  }

  si2cStart(sda, scl);   // 重复起始
  if (!si2cWriteByte(sda, scl, (uint8_t)((addr << 1) | 1))) {
    si2cStop(sda, scl);
    return false;
  }

  for (size_t i = 0; i < length; i++) {
    buffer[i] = si2cReadByte(sda, scl, i + 1 < length);
  }

  si2cStop(sda, scl);
  return true;
}

static bool si2cWriteReg(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t value) {
  si2cStart(sda, scl);
  if (!si2cWriteByte(sda, scl, (uint8_t)(addr << 1))) {
    si2cStop(sda, scl);
    return false;
  }
  if (!si2cWriteByte(sda, scl, reg)) {
    si2cStop(sda, scl);
    return false;
  }
  const bool ok = si2cWriteByte(sda, scl, value);
  si2cStop(sda, scl);
  return ok;
}

// ---------------- 互补滤波 ----------------
static void complementaryUpdate(ImuAxisState* s, float ax, float ay, float az,
                               float gx, float gy, float gz, float dt) {
  if (dt <= 0.0f) {
    return;
  }

  const float accNorm = sqrtf(ax * ax + ay * ay + az * az);
  if (accNorm < 0.3f) {
    return;
  }

  const float rollAcc = atan2f(ay, az);
  const float pitchAcc = atan2f(-ax, sqrtf(ay * ay + az * az));

  const float alpha = 0.02f;
  s->roll = (1.0f - alpha) * (s->roll + gx * dt) + alpha * rollAcc;
  s->pitch = (1.0f - alpha) * (s->pitch + gy * dt) + alpha * pitchAcc;
  s->yaw += gz * dt;

  if (s->roll > PI) s->roll -= 2 * PI; else if (s->roll < -PI) s->roll += 2 * PI;
  if (s->pitch > PI) s->pitch -= 2 * PI; else if (s->pitch < -PI) s->pitch += 2 * PI;
  if (s->yaw > PI) s->yaw -= 2 * PI; else if (s->yaw < -PI) s->yaw += 2 * PI;

  const float cr = cosf(s->roll * 0.5f), sr = sinf(s->roll * 0.5f);
  const float cp = cosf(s->pitch * 0.5f), sp = sinf(s->pitch * 0.5f);
  const float cy = cosf(s->yaw * 0.5f), sy = sinf(s->yaw * 0.5f);

  s->qw = cr * cp * cy + sr * sp * sy;
  s->qx = sr * cp * cy - cr * sp * sy;
  s->qy = cr * sp * cy + sr * cp * sy;
  s->qz = cr * cp * sy - sr * sp * cy;
}

// ---------------- 初始化 / 读取 ----------------
static bool imuInitSlot(uint8_t slot) {
  ImuAxisState* s = &g_imus[slot];
  s->present = false;
  s->sda = g_imuSda[slot];
  s->scl = g_imuScl[slot];

  if (s->sda < 0 || s->scl < 0 || s->sda == s->scl) {
    return false;
  }

  pinMode(s->sda, INPUT_PULLUP);
  pinMode(s->scl, INPUT_PULLUP);
  delayMicroseconds(200);

  uint8_t chip = 0;
  uint8_t addr = 0x68;
  for (int attempt = 0; attempt < 3 && chip != 0xD1; attempt++) {
    uint8_t id = 0;
    if (si2cReadRegs(s->sda, s->scl, 0x68, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x68;
      break;
    }
    if (si2cReadRegs(s->sda, s->scl, 0x69, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x69;
      break;
    }
    delay(20);
  }

  if (chip != 0xD1) {
    return false;
  }

  s->addr = addr;
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0xB6);   // soft reset
  delay(60);
  si2cWriteReg(s->sda, s->scl, addr, 0x41, 0x00);   // ±2g
  si2cWriteReg(s->sda, s->scl, addr, 0x43, 0x00);   // ±2000dps
  si2cWriteReg(s->sda, s->scl, addr, 0x40, 0x28);   // 100Hz
  si2cWriteReg(s->sda, s->scl, addr, 0x42, 0x28);
  delay(5);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x11);
  delay(40);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x15);
  delay(60);

  s->present = true;
  s->qw = 1.0f; s->qx = 0.0f; s->qy = 0.0f; s->qz = 0.0f;
  s->lastMs = millis();
  s->failCount = 0;
  return true;
}

static void imuOnlyInit() {
  g_imuCount = 0;

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (imuInitSlot(slot)) {
      g_imuCount++;
      Serial.printf("IMU: slot%d ok (sda=%d scl=%d addr=0x%02X)\n",
                    slot, g_imus[slot].sda, g_imus[slot].scl, g_imus[slot].addr);
    }
  }

  Serial.printf("IMU: %d sensor(s) ready\n", g_imuCount);
}

static void imuUpdateSlot(uint8_t slot, uint32_t now) {
  ImuAxisState* s = &g_imus[slot];
  if (!s->present) {
    return;
  }

  uint8_t acc[6];
  if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x12, acc, 6)) {
    s->failCount++;
    return;
  }
  uint8_t gyr[6];
  if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, gyr, 6)) {
    s->failCount++;
    return;
  }

  const int16_t ax = (int16_t)((acc[1] << 8) | acc[0]);
  const int16_t ay = (int16_t)((acc[3] << 8) | acc[2]);
  const int16_t az = (int16_t)((acc[5] << 8) | acc[4]);
  const int16_t gx = (int16_t)((gyr[1] << 8) | gyr[0]);
  const int16_t gy = (int16_t)((gyr[3] << 8) | gyr[2]);
  const int16_t gz = (int16_t)((gyr[5] << 8) | gyr[4]);

  const float dt = s->lastMs == 0 ? (1.0f / 50.0f) : (float)(now - s->lastMs) / 1000.0f;
  s->lastMs = now;

  const float accScale = 1.0f / 16384.0f;
  const float gyroScale = (1.0f / 16.4f) * 0.017453292519943295f;

  const float axg = ax * accScale, ayg = ay * accScale, azg = az * accScale;
  const float gxr = gx * gyroScale - s->gbias[0];
  const float gyr_ = gy * gyroScale - s->gbias[1];
  const float gzr = gz * gyroScale - s->gbias[2];

  complementaryUpdate(s, axg, ayg, azg, gxr, gyr_, gzr, dt > 0.5f ? 0.02f : dt);
}

static void pollImuOnly() {
  const uint32_t now = millis();
  if ((int32_t)(now - g_qNextMs) < 0) {
    return;
  }
  g_qNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 50));

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    imuUpdateSlot(slot, now);
  }

  char packet[256];
  int len = snprintf(packet, sizeof(packet), "OFQ,%lu,%lu,%d",
                     (unsigned long)g_qSeq++, (unsigned long)now, g_imuCount);
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS && len > 0 && len < (int)sizeof(packet) - 48; slot++) {
    if (!g_imus[slot].present) {
      continue;
    }
    len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f",
                    (unsigned)slot, g_imus[slot].qw, g_imus[slot].qx, g_imus[slot].qy, g_imus[slot].qz);
  }
  len += snprintf(packet + len, sizeof(packet) - len, "\n");

  if (len > 0 && WiFi.status() == WL_CONNECTED && udpTargetValid) {
    udp.beginPacket(hostIp, hostUdpPort);
    udp.write((const uint8_t*)packet, (size_t)len);
    udp.endPacket();
  }

  if (imuSerialDebug) {
    Serial.print(packet);
  }
}

static void imuCalibrateBias() {
  const int samples = 100;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    ImuAxisState* s = &g_imus[slot];
    if (!s->present) {
      continue;
    }

    double sum[3] = {0, 0, 0};
    int ok = 0;
    for (int i = 0; i < samples; i++) {
      uint8_t gyr[6];
      if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, gyr, 6)) {
        continue;
      }
      sum[0] += (int16_t)((gyr[1] << 8) | gyr[0]);
      sum[1] += (int16_t)((gyr[3] << 8) | gyr[2]);
      sum[2] += (int16_t)((gyr[5] << 8) | gyr[4]);
      ok++;
      delay(5);
    }

    if (ok > 10) {
      const float scale = (1.0f / 16.4f) * 0.017453292519943295f;
      s->gbias[0] = (float)(sum[0] / ok) * scale;
      s->gbias[1] = (float)(sum[1] / ok) * scale;
      s->gbias[2] = (float)(sum[2] / ok) * scale;
      Serial.printf("IMU: slot%d bias %.4f %.4f %.4f rad/s\n",
                    slot, s->gbias[0], s->gbias[1], s->gbias[2]);
    }
  }
}

'''

t = t[:i] + new_block + t[j:]
p.write_text(t, encoding="utf-8")
print("rewritten: IMU-only block (soft I2C, per-slot pins)")
