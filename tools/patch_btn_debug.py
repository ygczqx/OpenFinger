from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")
anchor = "  char packet[160];\n"
if t.count(anchor) != 1:
    raise SystemExit(f"anchor count={t.count(anchor)}")
if "BTNDBG" in t:
    print("already patched")
    raise SystemExit(0)
dbg = """  // 调试：每秒打印一次三个按键引脚的实际状态（排查"按键不生效"）。
  static unsigned long lastButtonDebugMs = 0;
  if (now - lastButtonDebugMs >= 1000) {
    lastButtonDebugMs = now;
    Serial.printf(
      "BTNDBG sys=%d a=%d b=%d lvlSys=%d lvlA=%d lvlB=%d flags=%d\\n",
      buttonSystemPin, buttonAPin, buttonBPin,
      buttonSystemPin >= 0 ? digitalRead(buttonSystemPin) : -1,
      buttonAPin >= 0 ? digitalRead(buttonAPin) : -1,
      buttonBPin >= 0 ? digitalRead(buttonBPin) : -1,
      readButtonFlags());
  }

"""
p.write_text(t.replace(anchor, dbg + anchor, 1), encoding="utf-8")
print("debug print added")
