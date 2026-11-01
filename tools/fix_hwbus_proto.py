from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "static void imuOnlyInit();"
new = "static void imuOnlyInit();\nstatic void hwBusBegin(int sda, int scl);"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: hwBusBegin 前向声明")
