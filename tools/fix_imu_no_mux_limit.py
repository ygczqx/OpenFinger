from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    if (imuInitChannel(ch)) {
      g_imuCount++;
      Serial.printf("IMU: ch%d ok\\n", ch);
    }
  }'''
new = '''  // 没有多路复用时，总线上只有一个 BMI160，只初始化通道 0
  const uint8_t limit = OPENFINGER_IMU_MUX ? OPENFINGER_IMU_CHANNELS : 1;
  for (uint8_t ch = 0; ch < limit; ch++) {
    if (imuInitChannel(ch)) {
      g_imuCount++;
      Serial.printf("IMU: ch%d ok\\n", ch);
    }
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 无 mux 时只初始化 1 个通道")
