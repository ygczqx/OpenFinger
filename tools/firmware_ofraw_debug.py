from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 原始值调试输出开关
rep("bool hapticTestRequested = false;   // GUI 调完强度时触发一次试震",
    "bool hapticTestRequested = false;   // GUI 调完强度时触发一次试震\n"
    "bool rawAdcDebug = false;           // 串口打印五指原始 ADC（OFRAW 1 打开 / OFRAW 0 关闭）",
    "调试开关")

# 2) 命令：OFRAW 1 / OFRAW 0
rep('  if (line.startsWith("OFSCAN")) {',
    '''  if (line.startsWith("OFRAW")) {
    rawAdcDebug = line.indexOf(" 0") < 0 && line.indexOf("=0") < 0;
    Serial.printf("OFRAW debug=%d\\n", rawAdcDebug ? 1 : 0);
    return;
  }

  if (line.startsWith("OFSCAN")) {''',
    "OFRAW 命令")

# 3) 上报时按需打印原始值（每 6 帧一次，避免刷屏）
rep('''  char packet[160];''',
'''  if (rawAdcDebug && (adcSeq % 6) == 0) {
    Serial.printf("OFRAW,%d,%d,%d,%d,%d\\n", raw[0], raw[1], raw[2], raw[3], raw[4]);
  }

  char packet[160];''',
    "打印原始值")

p.write_text(t, encoding="utf-8")
print("done")
