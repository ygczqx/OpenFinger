from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "#define OPENFINGER_HAPTIC_TEST_PIN 6"
if t.count(old) != 1:
    raise SystemExit("pin count=" + str(t.count(old)))
t = t.replace(old, "#define OPENFINGER_HAPTIC_TEST_PIN 7", 1)
p.write_text(t, encoding="utf-8")
print("patched: 自测引脚改为 GPIO7（三极管 IN 接的就是 IO7）")
