from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 修标定日志（多传了一个参数）
rep('''      Serial.printf("IMU: slot%d bias %.4f %.4f %.4f rad/s\\n", ch,
                    slot, s->gbias[0], s->gbias[1], s->gbias[2]);''',
'''      Serial.printf("IMU: slot%d bias %.4f %.4f %.4f rad/s\\n", slot,
                    s->gbias[0], s->gbias[1], s->gbias[2]);''', "标定日志参数")

# 2) 把 IMU 通道数/映射的声明提到顶部（applyAdcConfig 在模块之前就会用到）
rep('''#if OPENFINGER_IMU_ONLY
extern int g_imuCount;
extern bool g_tcaPresent;
static void imuCalibrateBias();
#endif''',
'''#ifndef OPENFINGER_IMU_MUX
#define OPENFINGER_IMU_MUX 0
#endif
#ifndef OPENFINGER_IMU_CHANNELS
#define OPENFINGER_IMU_CHANNELS 6
#endif

#if OPENFINGER_IMU_ONLY
extern int g_imuCount;
extern bool g_tcaPresent;
extern int g_imuChannelMap[OPENFINGER_IMU_CHANNELS];
static void imuCalibrateBias();
#endif''', "顶部声明")

# 3) 删掉模块里重复的宏定义
rep('''#ifndef OPENFINGER_IMU_MUX
#define OPENFINGER_IMU_MUX 0      // 1 = 用 TCA9548A 多路复用（6 路）
#endif
#ifndef OPENFINGER_IMU_CHANNELS
#define OPENFINGER_IMU_CHANNELS 6 // 0=手背参考, 1..5=拇指..小指
#endif
''', "", "删除重复宏")

p.write_text(t, encoding="utf-8")
print("done")
