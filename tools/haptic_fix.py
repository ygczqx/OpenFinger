from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 清理可能残留的残缺定义
import re
t = re.sub(r"\n// 按键或摇杆按下时，把震动反馈引脚拉高；松开拉低。\nstatic void driveHapticIfNeeded\(\) \{[^}]*\}\n", "\n", t)

# 确保有前向声明
if "static void driveHapticIfNeeded();" not in t:
    m = re.search(r"^([ \t]*)udp\.beginPacket\(hostIp, hostUdpPort\)", t, re.M)
    if not m:
        raise SystemExit("找不到发送处")
    idx = t.rfind("\nstatic void ", 0, m.start())
    t = t[:idx] + "\nstatic void driveHapticIfNeeded();" + t[idx:]

# 在文件末尾追加完整定义
if "static void driveHapticIfNeeded() {" not in t:
    t = t.rstrip() + '''

// 按键（A/B/系统键）或摇杆按下时，把震动反馈引脚拉高；松开拉低。
static void driveHapticIfNeeded() {
  if (hapticPin < 0) {
    return;
  }

  bool pressed = readButtonFlags() != 0;
  if (!pressed && joystickSwPin >= 0) {
    pressed = readJoystickSwitchFlag() == 1;
  }

  digitalWrite(hapticPin, pressed ? HIGH : LOW);
}
'''
    print("patched: 末尾追加 driveHapticIfNeeded 定义")

p.write_text(t, encoding="utf-8")
print("声明数:", t.count("static void driveHapticIfNeeded();"), " 定义数:", t.count("static void driveHapticIfNeeded() {"))
