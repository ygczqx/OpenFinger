from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "static int g_imuChannelMap[OPENFINGER_IMU_CHANNELS] = {0, 1, 2, 3, 4, 5};"
new = "int g_imuChannelMap[OPENFINGER_IMU_CHANNELS] = {0, 1, 2, 3, 4, 5};"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: g_imuChannelMap 去掉 static（与 extern 一致）")
