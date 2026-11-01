import re
from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 前向声明（放在 sendPacket 之前）
if "static void driveHapticIfNeeded();" not in t:
    m = re.search(r"^([ \t]*)static void sendPacket\(|^[ \t]*void sendPacket\(", t, re.M)
    if not m:
        # 找 udp.beginPacket 所在的函数
        idx = t.find("udp.beginPacket(hostIp, hostUdpPort)")
        start = t.rfind("\nstatic void ", 0, idx)
        m = re.match(r"\n([ \t]*)static void", t[start:])
        decl = "\nstatic void driveHapticIfNeeded();\n"
        t = t[:start] + decl + t[start:]
        print("patched: 前向声明（插在发送函数前）")
    else:
        ind = m.group(1)
        t = t[:m.start()] + ind + "static void driveHapticIfNeeded();\n" + t[m.start():]
        print("patched: 前向声明（sendPacket 前）")
else:
    print("已存在前向声明")

# 2) 确认函数定义位置
i_def = t.find("static void driveHapticIfNeeded() {")
i_call = t.find("driveHapticIfNeeded();\n  String")
print("定义位置:", i_def, " 调用位置:", i_call)
p.write_text(t, encoding="utf-8")
