from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
n1 = t.count("static const int OPENFINGER_HAPTIC_DUTY = 200;")
if n1 != 1:
    raise SystemExit("duty count=" + str(n1))
t = t.replace("static const int OPENFINGER_HAPTIC_DUTY = 200;", "static const int OPENFINGER_HAPTIC_DUTY = 255;", 1)
n2 = t.count("static const uint32_t OPENFINGER_HAPTIC_PULSE_MS = 180;")
if n2 != 1:
    raise SystemExit("pulse count=" + str(n2))
t = t.replace("static const uint32_t OPENFINGER_HAPTIC_PULSE_MS = 180;", "static const uint32_t OPENFINGER_HAPTIC_PULSE_MS = 320;", 1)
p.write_text(t, encoding="utf-8")
print("patched: duty 200 -> 255（满功率）；脉冲 180ms -> 320ms")
