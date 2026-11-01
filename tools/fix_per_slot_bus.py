from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''  bool busReady = false;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (!g_imus[slot].present) {
      continue;
    }
    if (!busReady) {
      hwBusBegin(g_imus[slot].sda, g_imus[slot].scl);
      busReady = true;
    }
    imuUpdateSlot(slot, now);
  }'''
new = '''  static int lastSda = -99, lastScl = -99;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (!g_imus[slot].present) {
      continue;
    }
    // 只有引脚变化时才重建总线（每颗 IMU 可能有自己的一对引脚）
    if (g_imus[slot].sda != lastSda || g_imus[slot].scl != lastScl) {
      hwBusBegin(g_imus[slot].sda, g_imus[slot].scl);
      lastSda = g_imus[slot].sda;
      lastScl = g_imus[slot].scl;
    }
    imuUpdateSlot(slot, now);
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 按引脚切换总线")
