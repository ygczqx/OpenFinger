from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = '  json += ",\\"imu_hz\\":" + String(imuHz);'
new = '''  json += ",\\"imu_hz\\":" + String(imuHz);
  // 芯片内部温度（°C），用于判断是否过热
  json += ",\\"chip_temp_c\\":" + String((int)temperatureRead());'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: OFSTATUS 增加 chip_temp_c")
