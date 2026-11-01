from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 定义改成外部链接
rep("static ImuAxisState g_imus[OPENFINGER_IMU_CHANNELS];\nstatic int g_imuCount = 0;\nstatic bool g_tcaPresent = false;",
    "static ImuAxisState g_imus[OPENFINGER_IMU_CHANNELS];\nint g_imuCount = 0;\nbool g_tcaPresent = false;",
    "改为外部链接")

# 顶部加前向声明
rep("static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length);",
'''static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length);

#if OPENFINGER_IMU_ONLY
extern int g_imuCount;
extern bool g_tcaPresent;
static void imuCalibrateBias();
#endif''',
    "前向声明")

p.write_text(t, encoding="utf-8")
print("done")
