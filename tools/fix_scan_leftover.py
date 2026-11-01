from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = '''#if OPENFINGER_IMU_ONLY
    hwBusBegin(pins[0], pins[1]);
#else
    Wire.end();
    pinMode(pins[0], INPUT_PULLUP);
    pinMode(pins[1], INPUT_PULLUP);
    Wire.begin(pins[0], pins[1], 50000);
    Wire.setTimeOut(30);
    delay(20);
#endif

    // 先看空闲电平：两线都应该被上拉为高；如果为低说明被拉死/短路
    pinMode(pins[0], INPUT_PULLUP);
    pinMode(pins[1], INPUT_PULLUP);
    delay(5);
    const int idleSda = digitalRead(pins[0]);
    const int idleScl = digitalRead(pins[1]);

    // 只探测 BMI160 可能的两个地址，避免长时间总线操作把设备卡住
    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]);'''
new = '''    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]);'''
if t.count(old) != 1:
    raise SystemExit("scan block count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 去掉不再存在的 hwBusBegin 声明
t = t.replace("static void hwBusBegin(int sda, int scl);\n", "", 1)
p.write_text(t, encoding="utf-8")
print("patched: 清理 OFIMUSCAN 里的硬件 I2C 残留")
