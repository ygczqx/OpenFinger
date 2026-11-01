from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "static void imuApplyConfig();"
new = "static void imuApplyConfig();\nstatic bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length);"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 前向声明 imuReadRegsBytewise")
