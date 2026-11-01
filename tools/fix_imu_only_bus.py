from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''  g_qNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 100));

  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    imuUpdateChannel(ch, now);
  }'''
new = '''  g_qNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 100));

  // 这条总线上长连接会超时（ESP_ERR_TIMEOUT），每帧重建一次总线才稳定
  imuBusRestart();

  for (uint8_t ch = 0; ch < OPENFINGER_IMU_CHANNELS; ch++) {
    imuUpdateChannel(ch, now);
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 每帧重建总线")
