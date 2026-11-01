from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = "  if (imuConfigChanged) { imuApplyConfig(); }"
new = '''  if (imuConfigChanged) {
#if OPENFINGER_IMU_ONLY
    imuOnlyInit();      // IMU 固件：按每颗自己的引脚重新初始化 6 路
#else
    imuApplyConfig();
#endif
  }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 运行时改引脚 -> imuOnlyInit")
