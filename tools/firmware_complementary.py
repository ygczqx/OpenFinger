from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 状态里加欧拉角
rep('''struct ImuAxisState {
  bool present = false;
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;''',
'''struct ImuAxisState {
  bool present = false;
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;
  float roll = 0.0f, pitch = 0.0f, yaw = 0.0f;   // rad''',
    "状态加欧拉角")

# 2) 用互补滤波替换 Madgwick 调用
rep('''  madgwickUpdate(s, axg, ayg, azg, gxr, gyr, gzr, dt > 0.5f ? 0.01f : dt);''',
'''  complementaryUpdate(s, axg, ayg, azg, gxr, gyr, gzr, dt > 0.5f ? 0.01f : dt);''',
    "改用互补滤波")

# 3) 加入互补滤波实现（放在 madgwickUpdate 之后）
rep('''// 探测并初始化一个通道上的 BMI160（返回 true 表示存在）''',
'''// 互补滤波：倾角靠重力绝对校正（不漂），偏航靠陀螺积分（无磁力计会漂）
static void complementaryUpdate(ImuAxisState* s, float ax, float ay, float az,
                               float gx, float gy, float gz, float dt) {
  if (dt <= 0.0f) {
    return;
  }

  const float accNorm = sqrtf(ax * ax + ay * ay + az * az);
  if (accNorm < 0.3f) {
    return;   // 自由落体/异常数据时不修正倾角
  }

  // 由重力算出的倾角
  const float rollAcc = atan2f(ay, az);
  const float pitchAcc = atan2f(-ax, sqrtf(ay * ay + az * az));

  // 陀螺积分 + 重力慢速校正
  const float alpha = 0.02f;   // 每次校正比例（约 1 秒收敛）
  s->roll = (1.0f - alpha) * (s->roll + gx * dt) + alpha * rollAcc;
  s->pitch = (1.0f - alpha) * (s->pitch + gy * dt) + alpha * pitchAcc;
  s->yaw += gz * dt;

  // 归一化到 ±π
  if (s->roll > PI) s->roll -= 2 * PI; else if (s->roll < -PI) s->roll += 2 * PI;
  if (s->pitch > PI) s->pitch -= 2 * PI; else if (s->pitch < -PI) s->pitch += 2 * PI;
  if (s->yaw > PI) s->yaw -= 2 * PI; else if (s->yaw < -PI) s->yaw += 2 * PI;

  // 欧拉角 -> 四元数（ZYX 顺序）
  const float cr = cosf(s->roll * 0.5f), sr = sinf(s->roll * 0.5f);
  const float cp = cosf(s->pitch * 0.5f), sp = sinf(s->pitch * 0.5f);
  const float cy = cosf(s->yaw * 0.5f), sy = sinf(s->yaw * 0.5f);

  s->qw = cr * cp * cy + sr * sp * sy;
  s->qx = sr * cp * cy - cr * sp * sy;
  s->qy = cr * sp * cy + sr * cp * sy;
  s->qz = cr * cp * sy - sr * sp * cy;
}

// 探测并初始化一个通道上的 BMI160（返回 true 表示存在）''',
    "互补滤波实现")

p.write_text(t, encoding="utf-8")
print("done")
