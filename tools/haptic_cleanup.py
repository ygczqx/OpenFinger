import re
from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 删除测试相关的宏定义块
t = re.sub(
    r"\n// ===== 震动马达硬件自测模式 =====\n"
    r"// 置 1 时：上电后马达持续以固定占空比振动（忽略按键触发），\n"
    r"// 用来单独验证\"马达 / 接线 / PWM\"是否正常。验证完请改回 0。\n"
    r"#define OPENFINGER_HAPTIC_TEST_ALWAYS 1\n"
    r"// 自测模式下如果 haptic_pin 没配置，就用这个引脚\n"
    r"#define OPENFINGER_HAPTIC_TEST_PIN 7\n",
    "\n", t)

# 2) 删除 driveHapticIfNeeded 里的自测块
t = re.sub(
    r"#if OPENFINGER_HAPTIC_TEST_ALWAYS\n"
    r"  // 自测模式：不等配置，直接占用测试引脚并持续振动\n"
    r"  if \(hapticPin < 0\) \{\n"
    r"    hapticPin = OPENFINGER_HAPTIC_TEST_PIN;\n"
    r"    Serial\.printf\(\"HAPTIC self-test pin=%d duty=%d\\n\", hapticPin, OPENFINGER_HAPTIC_DUTY\);\n"
    r"  \}\n"
    r"#endif\n\n",
    "", t)

# 3) 删除 driveHapticIfNeeded 里"一直振动"的块
t = re.sub(
    r"#if OPENFINGER_HAPTIC_TEST_ALWAYS\n"
    r"  pressed = true;   // 自测模式：一直振动\n"
    r"#endif\n\n",
    "", t)

# 4) 删除 applyAdcConfig 里的自测初始化块
t = re.sub(
    r"#if OPENFINGER_HAPTIC_TEST_ALWAYS\n"
    r"  if \(hapticPin < 0\) \{\n"
    r"    hapticPin = OPENFINGER_HAPTIC_TEST_PIN;   // 自测模式：没配置就用测试引脚\n"
    r"  \}\n"
    r"#endif\n",
    "", t)

# 5) 删除启动打印
t = t.replace('    Serial.printf("HAPTIC pin=%d duty=%d test=%d\\n", hapticPin, OPENFINGER_HAPTIC_DUTY, OPENFINGER_HAPTIC_TEST_ALWAYS);\n', "")

p.write_text(t, encoding="utf-8")
print("残留 TEST 定义:", t.count("OPENFINGER_HAPTIC_TEST"))
print("残留 HAPTIC 打印:", t.count("Serial.printf(\"HAPTIC"))
