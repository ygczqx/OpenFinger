from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "static inline void si2cDelay() { delayMicroseconds(6); }   // ≈ 80~100 kHz（弱上拉也稳）"
new = "static inline void si2cDelay() { delayMicroseconds(20); }  // ≈ 25 kHz：没有外部上拉时最稳"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 软 I2C 降到 25kHz")
