from pathlib import Path
p = Path("src/firmware/esp32s3/platformio.ini")
t = p.read_text(encoding="utf-8")
old = "    -DOPENFINGER_IMU_DEFAULT_SCL=11"
new = "    -DOPENFINGER_IMU_DEFAULT_SCL=11\n    -DOPENFINGER_IMU_ONLY=1\n    -DOPENFINGER_IMU_MUX=0"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: IMU 环境启用 IMU_ONLY（暂不带 mux）")
