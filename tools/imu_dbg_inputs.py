from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''  madgwickUpdate(s, axg, ayg, azg, gxr, gyr, gzr, dt > 0.5f ? 0.01f : dt);'''
new = '''  madgwickUpdate(s, axg, ayg, azg, gxr, gyr, gzr, dt > 0.5f ? 0.01f : dt);

  if (imuSerialDebug && (g_qSeq % 10) == 0) {
    Serial.printf("IMUF ch%u dt=%.4f a=[%.3f %.3f %.3f] g=[%.3f %.3f %.3f]\\n",
                  channel, dt, axg, ayg, azg, gxr, gyr, gzr);
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 打印滤波器输入")
