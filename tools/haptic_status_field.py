from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '  json += ",\\"pinky_pin\\":" + String(adcPins[4]);'
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, old + '\n  json += ",\\"haptic_pin\\":" + String(hapticPin);', 1)
p.write_text(t, encoding="utf-8")
print("patched: statusJson 增加 haptic_pin")
