from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 关键修复：先设电平再切输出，避免切换瞬间的 HIGH 毛刺
rep("static inline void si2cSdaLow(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, LOW); }",
    "static inline void si2cSdaLow(int pin) { digitalWrite(pin, LOW); pinMode(pin, OUTPUT); }",
    "SDA 低电平顺序")

rep("static inline void si2cSclHigh(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, HIGH); }",
    "static inline void si2cSclHigh(int pin) { digitalWrite(pin, HIGH); pinMode(pin, OUTPUT); }",
    "SCL 高电平顺序")

rep("static inline void si2cSclLow(int pin) { pinMode(pin, OUTPUT); digitalWrite(pin, LOW); }",
    "static inline void si2cSclLow(int pin) { digitalWrite(pin, LOW); pinMode(pin, OUTPUT); }",
    "SCL 低电平顺序")

p.write_text(t, encoding="utf-8")
print("done")
