from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '    setStatus(lastState, "Scan done: " + String(found) + " networks");\n'
if old in t:
    t = t.replace(old, "", 1)
    print("patched: 去掉 lastState 调用")
p.write_text(t, encoding="utf-8")
