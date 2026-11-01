from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "#define OPENFINGER_HAPTIC_TEST_ALWAYS 1"
if t.count(old) != 1:
    raise SystemExit("flag count=" + str(t.count(old)))
t = t.replace(old, "#define OPENFINGER_HAPTIC_TEST_ALWAYS 0", 1)
p.write_text(t, encoding="utf-8")
print("patched: 关闭自测模式（恢复为按键触发）")
