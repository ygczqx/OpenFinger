from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

start_marker = "// ================= 纯 IMU 模式：每颗 BMI160 独占一对 I2C 引脚 ================="
end_marker = "#endif  // OPENFINGER_IMU_ONLY"

i = t.find(start_marker)
j = t.find(end_marker)
if i < 0 or j < 0 or j <= i:
    raise SystemExit("找不到 IMU-only 代码块")
print("替换范围:", i, "->", j)

block = r'''// ================= 纯 IMU 模式：单颗 BMI160 + 互补滤波 =================
#if OPENFINGER_IMU_ONLY

struct ImuAxisState {
  bool present = false;
  uint8_t addr = 0x68;
  int sda = -1;
  int scl = -1;
  float roll = 0.0f, pitch = 0.0f, yaw = 0.0f;   // rad
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;
  float gbias[3] = {0.0f, 0.0f, 0.0f};
  uint32_t lastMs = 0;
  uint32_t failCount = 0;
};

static ImuAxisState g_imu;
int g_imuCount = 0;
bool g_tcaPresent = false;          // 保留字段（不再用 mux）
int g_imuSda[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};
int g_imuScl[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};
static uint32_t g_qSeq = 0;
static uint32_t g_qNextMs = 0;

// ---------- 硬件 I2C ----------
// 从机在传输中途复位会一直把 SDA 拉低（bus lockup），打 9 个 SCL 脉冲 + STOP 解锁
static void i2cBusUnlock(int sda, int scl) {
  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, OUTPUT);
  digitalWrite(scl, LOW);
  delayMicroseconds(10);

  for (int i = 0; i < 9; i++) {
    digitalWrite(scl, HIGH);
    delayMicroseconds(10);
    digitalWrite(scl, LOW);
    delayMicroseconds(10);
  }

  pinMode(sda, OUTPUT);
  digitalWrite(sda, LOW);
  delayMicroseconds(10);
  digitalWrite(scl, HIGH);
  delayMicroseconds(10);
  pinMode(sda, INPUT_PULLUP);
  delayMicroseconds(10);
}

static void hwBusBegin(int sda, int scl) {
  Wire.end();
  delayMicroseconds(300);

  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, INPUT_PULLUP);
  delayMicroseconds(200);

  if (digitalRead(sda) == 0) {
    i2cBusUnlock(sda, scl);
  }

  Wire.begin(sda, scl, 50000);
  Wire.setTimeOut(40);
  delayMicroseconds(400);
}

static bool hwReadRegs(uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {
  imuAddress = addr;
  return imuReadRegsBytewise(reg, buffer, length);
}

// ---------- 互补滤波 ----------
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

// ---------- 初始化 ----------
static void imuOnlyInit() {
  ImuAxisState* s = &g_imu;
  s->present = false;
  s->sda = g_imuSda[0];
  s->scl = g_imuScl[0];
  g_imuCount = 0;

  if (s->sda < 0 || s->scl < 0 || s->sda == s->scl) {
    Serial.println("IMU: 未启用（引脚为“不使用”）");
    return;
  }

  hwBusBegin(s->sda, s->scl);

  uint8_t chip = 0;
  uint8_t addr = 0x68;
  for (int attempt = 0; attempt < 3 && chip != 0xD1; attempt++) {
    uint8_t id = 0;
    if (hwReadRegs(0x68, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x68;
      break;
    }
    if (hwReadRegs(0x69, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x69;
      break;
    }
    delay(20);
  }

  if (chip != 0xD1) {
    Serial.printf("IMU: no answer (sda=%d scl=%d)\n", s->sda, s->scl);
    return;
  }

  s->addr = addr;
  imuAddress = addr;
  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(60);

  hwBusBegin(s->sda, s->scl);
  imuAddress = addr;
  imuWriteReg(0x41, 0x00);   // ±2g
  imuWriteReg(0x43, 0x00);   // ±2000dps
  imuWriteReg(0x40, 0x28);   // 100Hz
  imuWriteReg(0x42, 0x28);
  delay(5);
  imuWriteReg(0x7E, 0x11);
  delay(40);
  imuWriteReg(0x7E, 0x15);
  delay(60);

  hwBusBegin(s->sda, s->scl);
  imuAddress = addr;

  s->present = true;
  s->roll = s->pitch = s->yaw = 0.0f;
  s->qw = 1.0f; s->qx = 0.0f; s->qy = 0.0f; s->qz = 0.0f;
  s->lastMs = millis();
  s->failCount = 0;
  g_imuCount = 1;
  Serial.printf("IMU: ready (sda=%d scl=%d addr=0x%02X)\n", s->sda, s->scl, s->addr);
}

// ---------- 采样 ----------
static void pollImuOnly() {
  const uint32_t now = millis();
  if ((int32_t)(now - g_qNextMs) < 0) {
    return;
  }
  g_qNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 50));

  ImuAxisState* s = &g_imu;
  if (s->present) {
    // 每帧重建总线：这条总线上长连接会超时（已实测）
    hwBusBegin(s->sda, s->scl);
    imuAddress = s->addr;

    uint8_t acc[6];
    uint8_t gyr[6];
    const bool ok = hwReadRegs(s->addr, 0x12, acc, 6) &&
                    hwReadRegs(s->addr, 0x0C, gyr, 6);

    if (!ok) {
      s->failCount++;
    } else {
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
  }

  // OFQ,seq,ms,n, ch,qw,qx,qy,qz
  char packet[128];
  int len;
  if (s->present) {
    len = snprintf(packet, sizeof(packet), "OFQ,%lu,%lu,1,0,%.4f,%.4f,%.4f,%.4f\n",
                   (unsigned long)g_qSeq++, (unsigned long)now,
                   s->qw, s->qx, s->qy, s->qz);
  } else {
    len = snprintf(packet, sizeof(packet), "OFQ,%lu,%lu,0\n",
                   (unsigned long)g_qSeq++, (unsigned long)now);
  }

  if (len > 0 && WiFi.status() == WL_CONNECTED && udpTargetValid) {
    udp.beginPacket(hostIp, hostUdpPort);
    udp.write((const uint8_t*)packet, (size_t)len);
    udp.endPacket();
  }

  if (imuSerialDebug) {
    Serial.print(packet);
  }
}

// ---------- 陀螺零偏标定 ----------
static void imuCalibrateBias() {
  ImuAxisState* s = &g_imu;
  if (!s->present) {
    Serial.println("IMU: 未就绪，无法标定");
    return;
  }

  const int samples = 100;
  double sum[3] = {0, 0, 0};
  int ok = 0;
  for (int i = 0; i < samples; i++) {
    uint8_t gyr[6];
    if (hwReadRegs(s->addr, 0x0C, gyr, 6)) {
      sum[0] += (int16_t)((gyr[1] << 8) | gyr[0]);
      sum[1] += (int16_t)((gyr[3] << 8) | gyr[2]);
      sum[2] += (int16_t)((gyr[5] << 8) | gyr[4]);
      ok++;
    }
    delay(5);
  }

  if (ok > 10) {
    const float scale = (1.0f / 16.4f) * 0.017453292519943295f;
    s->gbias[0] = (float)(sum[0] / ok) * scale;
    s->gbias[1] = (float)(sum[1] / ok) * scale;
    s->gbias[2] = (float)(sum[2] / ok) * scale;
    Serial.printf("IMU: bias %.4f %.4f %.4f rad/s\n", s->gbias[0], s->gbias[1], s->gbias[2]);
  } else {
    Serial.println("IMU: 标定失败（读不到陀螺）");
  }
}

'''

t = t[:i] + block + t[j:]
p.write_text(t, encoding="utf-8")
print("rewritten: 单 IMU 可用版固件")
