from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

start_marker = "// ================= 纯 IMU 模式：6 颗 BMI160（各自一对 I2C 引脚） ================="
end_marker = "#endif  // OPENFINGER_IMU_ONLY"
i = t.find(start_marker)
j = t.find(end_marker)
if i < 0 or j < 0 or j <= i:
    raise SystemExit("找不到 IMU-only 代码块")

block = r'''// ================= 纯 IMU 模式：6 颗 BMI160（软件 I2C，各自引脚） =================
#if OPENFINGER_IMU_ONLY

// slot: 0=手背, 1=拇指, 2=食指, 3=中指, 4=无名指, 5=小指
struct ImuAxisState {
  bool present = false;
  uint8_t addr = 0x68;
  int sda = -1;
  int scl = -1;
  float roll = 0.0f, pitch = 0.0f, yaw = 0.0f;
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;
  float gbias[3] = {0.0f, 0.0f, 0.0f};
  uint32_t lastMs = 0;
  uint32_t failCount = 0;
};

static ImuAxisState g_imu[OPENFINGER_IMU_CHANNELS];
int g_imuCount = 0;
bool g_tcaPresent = false;
int g_imuSda[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};
int g_imuScl[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};
static uint32_t g_qSeq = 0;
static uint32_t g_qNextMs = 0;

// ---------------- 软件 I2C（任意 GPIO，约 120kHz） ----------------
static inline void si2cDelay() { delayMicroseconds(4); }

static inline void sdaHigh(int pin) { pinMode(pin, INPUT_PULLUP); }
static inline void sdaLow(int pin) { digitalWrite(pin, LOW); pinMode(pin, OUTPUT); }
static inline void sclHigh(int pin) { digitalWrite(pin, HIGH); pinMode(pin, OUTPUT); }
static inline void sclLow(int pin) { digitalWrite(pin, LOW); pinMode(pin, OUTPUT); }

static void si2cStart(int sda, int scl) {
  sdaHigh(sda);
  sclHigh(scl);
  si2cDelay();
  sdaLow(sda);
  si2cDelay();
  sclLow(scl);
  si2cDelay();
}

static void si2cStop(int sda, int scl) {
  sdaLow(sda);
  si2cDelay();
  sclHigh(scl);
  si2cDelay();
  sdaHigh(sda);
  si2cDelay();
}

// 返回 true 表示从机 ACK
static bool si2cWriteByte(int sda, int scl, uint8_t value) {
  for (int bit = 7; bit >= 0; bit--) {
    if ((value >> bit) & 1) {
      sdaHigh(sda);
    } else {
      sdaLow(sda);
    }
    si2cDelay();
    sclHigh(scl);
    si2cDelay();
    sclLow(scl);
  }

  sdaHigh(sda);      // 释放 SDA，让从机拉低表示 ACK
  si2cDelay();
  sclHigh(scl);
  si2cDelay();
  const bool ack = (digitalRead(sda) == 0);
  sclLow(scl);
  si2cDelay();
  return ack;
}

static uint8_t si2cReadByte(int sda, int scl, bool sendAck) {
  uint8_t value = 0;
  sdaHigh(sda);

  for (int bit = 7; bit >= 0; bit--) {
    si2cDelay();
    sclHigh(scl);
    si2cDelay();
    if (digitalRead(sda)) {
      value |= (uint8_t)(1u << bit);
    }
    sclLow(scl);
  }

  // 主机 ACK / NACK
  if (sendAck) {
    sdaLow(sda);
  } else {
    sdaHigh(sda);
  }
  si2cDelay();
  sclHigh(scl);
  si2cDelay();
  sclLow(scl);
  si2cDelay();
  sdaHigh(sda);
  return value;
}

static void si2cUnlockBus(int sda, int scl) {
  sdaHigh(sda);
  for (int i = 0; i < 9; i++) {
    sclLow(scl);
    si2cDelay();
    sclHigh(scl);
    si2cDelay();
  }
  si2cStop(sda, scl);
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

// ---------------- 初始化 / 采样 ----------------
static bool imuInitSlot(uint8_t slot) {
  ImuAxisState* s = &g_imu[slot];
  s->present = false;
  s->sda = g_imuSda[slot];
  s->scl = g_imuScl[slot];

  if (s->sda < 0 || s->scl < 0 || s->sda == s->scl) {
    return false;
  }

  pinMode(s->sda, INPUT_PULLUP);
  pinMode(s->scl, INPUT_PULLUP);
  delayMicroseconds(300);
  si2cUnlockBus(s->sda, s->scl);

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
    delay(15);
  }

  if (chip != 0xD1) {
    Serial.printf("IMU: slot%d no answer (sda=%d scl=%d)\n", slot, s->sda, s->scl);
    return false;
  }

  s->addr = addr;
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0xB6);   // soft reset
  delay(50);

  si2cWriteReg(s->sda, s->scl, addr, 0x41, 0x00);   // ±2g
  si2cWriteReg(s->sda, s->scl, addr, 0x43, 0x00);   // ±2000 dps
  si2cWriteReg(s->sda, s->scl, addr, 0x40, 0x28);   // 100Hz normal
  si2cWriteReg(s->sda, s->scl, addr, 0x42, 0x28);
  delay(5);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x11);   // accel normal
  delay(35);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x15);   // gyro normal
  delay(45);

  s->present = true;
  s->roll = s->pitch = s->yaw = 0.0f;
  s->qw = 1.0f; s->qx = 0.0f; s->qy = 0.0f; s->qz = 0.0f;
  s->lastMs = millis();
  s->failCount = 0;
  Serial.printf("IMU: slot%d ready (sda=%d scl=%d addr=0x%02X)\n", slot, s->sda, s->scl, s->addr);
  return true;
}

static void imuOnlyInit() {
  g_imuCount = 0;

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (g_imuSda[slot] < 0 || g_imuScl[slot] < 0) {
      g_imu[slot].present = false;
      continue;
    }
    if (imuInitSlot(slot)) {
      g_imuCount++;
    }
  }

  Serial.printf("IMU: %d sensor(s) ready\n", g_imuCount);
}

static void imuUpdateSlot(uint8_t slot) {
  ImuAxisState* s = &g_imu[slot];
  if (!s->present) {
    return;
  }

  // 0x0C~0x17 一次读完：前 6 字节陀螺，后 6 字节加速度
  uint8_t raw[12];
  if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, raw, 12)) {
    s->failCount++;
    return;
  }

  const int16_t gx = (int16_t)((raw[1] << 8) | raw[0]);
  const int16_t gy = (int16_t)((raw[3] << 8) | raw[2]);
  const int16_t gz = (int16_t)((raw[5] << 8) | raw[4]);
  const int16_t ax = (int16_t)((raw[7] << 8) | raw[6]);
  const int16_t ay = (int16_t)((raw[9] << 8) | raw[8]);
  const int16_t az = (int16_t)((raw[11] << 8) | raw[10]);

  const uint32_t now = millis();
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
    imuUpdateSlot(slot);
  }

  char packet[256];
  int len = snprintf(packet, sizeof(packet), "OFQ,%lu,%lu,%d",
                     (unsigned long)g_qSeq++, (unsigned long)now, g_imuCount);

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS && len > 0 && len < (int)sizeof(packet) - 48; slot++) {
    if (!g_imu[slot].present) {
      continue;
    }
    len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f",
                    (unsigned)slot, g_imu[slot].qw, g_imu[slot].qx, g_imu[slot].qy, g_imu[slot].qz);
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
  const int samples = 60;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    ImuAxisState* s = &g_imu[slot];
    if (!s->present) {
      continue;
    }

    double sum[3] = {0, 0, 0};
    int ok = 0;
    for (int i = 0; i < samples; i++) {
      uint8_t raw[6];
      if (si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, raw, 6)) {
        sum[0] += (int16_t)((raw[1] << 8) | raw[0]);
        sum[1] += (int16_t)((raw[3] << 8) | raw[2]);
        sum[2] += (int16_t)((raw[5] << 8) | raw[4]);
        ok++;
      }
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

// 给 OFIMUSCAN 用的：在指定引脚上用软 I2C 探 0x68/0x69
static void imuSoftScan(int sda, int scl, String* out) {
  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, INPUT_PULLUP);
  delayMicroseconds(300);
  const int idleSda = digitalRead(sda);
  const int idleScl = digitalRead(scl);
  if (idleSda == 0) {
    si2cUnlockBus(sda, scl);
  }

  *out += " idle(sda=" + String(idleSda) + ",scl=" + String(idleScl) + ") ack=[";
  bool first = true;
  const uint8_t addrs[2] = {0x68, 0x69};
  for (int k = 0; k < 2; k++) {
    uint8_t id = 0;
    const bool ok = si2cReadRegs(sda, scl, addrs[k], 0x00, &id, 1);
    if (!first) {
      *out += ",";
    }
    first = false;
    *out += "0x" + String(addrs[k], HEX) + (ok ? ("(id=0x" + String(id, HEX) + ")") : String("(no)"));
  }
  *out += "]";
}

'''

t = t[:i] + block + t[j:]

# OFIMUSCAN 改为调用软 I2C 扫描
old_scan_start = '    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1])'
idx = t.find(old_scan_start)
if idx < 0:
    print("warn: 找不到 OFIMUSCAN 的实现，跳过改写")
else:
    end_idx = t.find("    return;\n  }", idx)
    new_scan = '''    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]);
#if OPENFINGER_IMU_ONLY
    imuSoftScan(pins[0], pins[1], &out);
#else
    out += " (non-imu build)";
#endif
    Serial.println(out);
'''
    t = t[:idx] + new_scan + t[end_idx:]

p.write_text(t, encoding="utf-8")
print("rewritten: 软件 I2C 版 6 颗固件")
