from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''  const float beta = 0.08f;
  const float half = 0.5f * dt;

  q0 += (-_2q1 * s0 - _2q2 * s1 - _2q3 * s2) * beta * dt + half * (-q1 * gx - q2 * gy - q3 * gz);
  q1 += ( _2q0 * s0 + _2q2 * s2 - _2q3 * s1) * beta * dt + half * ( q0 * gx + q2 * gz - q3 * gy);
  q2 += ( _2q0 * s1 - _2q1 * s2 + _2q3 * s0) * beta * dt + half * ( q0 * gy - q1 * gz + q3 * gx);
  q3 += ( _2q0 * s2 + _2q1 * s1 - _2q2 * s0) * beta * dt + half * ( q0 * gz + q1 * gy - q2 * gx);'''
new = '''  // 标准 Madgwick 更新：陀螺积分 + 梯度修正（beta * s 直接作用在 q 上）
  const float beta = 0.08f;

  q0 += (0.5f * (-q1 * gx - q2 * gy - q3 * gz) - beta * s0) * dt;
  q1 += (0.5f * ( q0 * gx + q2 * gz - q3 * gy) - beta * s1) * dt;
  q2 += (0.5f * ( q0 * gy - q1 * gz + q3 * gx) - beta * s2) * dt;
  q3 += (0.5f * ( q0 * gz + q1 * gy - q2 * gx) - beta * s3) * dt;'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 修正 Madgwick 更新式")
