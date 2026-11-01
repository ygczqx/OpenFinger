from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = '''    // 只探测 BMI160 可能的两个地址，避免长时间总线操作把设备卡住
    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]) + " ack=[";'''
new = '''    // 先看空闲电平：两线都应该被上拉为高；如果为低说明被拉死/短路
    pinMode(pins[0], INPUT_PULLUP);
    pinMode(pins[1], INPUT_PULLUP);
    delay(5);
    const int idleSda = digitalRead(pins[0]);
    const int idleScl = digitalRead(pins[1]);

    // 只探测 BMI160 可能的两个地址，避免长时间总线操作把设备卡住
    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]) +
                 " idle(sda=" + String(idleSda) + ",scl=" + String(idleScl) + ") ack=[";'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 扫描前打印空闲电平")
