from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

bad = '      Serial.println("OFI2C {"error":"imu_sda/imu_scl 未配置"}");'
good = '      Serial.println("OFI2C error: imu_sda/imu_scl not configured");'
if t.count(bad) != 1:
    raise SystemExit("bad line count=" + str(t.count(bad)))
t = t.replace(bad, good, 1)

# 修其余转义（去掉多余反斜杠）
t = t.replace('String out = "OFI2C {\\\\\\"sda\\\\\\":"', 'String out = "OFI2C {\\"sda\\":"')
t = t.replace('",\\\\\\"scl\\\\\\":"', '",\\"scl\\":"')
t = t.replace(',\\\\\\"found\\\\\\":[', ',\\"found\\":[')
t = t.replace('out += "{\\\\\\"addr\\\\\\":"', 'out += "{\\"addr\\":"')
t = t.replace('",\\\\\\"reg00\\\\\\":"', '",\\"reg00\\":"')
t = t.replace('",\\\\\\"reg12\\\\\\":"', '",\\"reg12\\":"')
t = t.replace('+ "}";', '+ "}";')
p.write_text(t, encoding="utf-8")

for i, line in enumerate(t.splitlines(), 1):
    if "OFI2C" in line or ("String out" in line and "sda" in line) or "out +=" in line or "out +=" in line:
        print(f"  {i}: {line.strip()[:130]}")
