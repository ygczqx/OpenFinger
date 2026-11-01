import re
from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
# 在发送报文之前调用震动驱动
m = re.search(r"^([ \t]*)udp\.beginPacket\(hostIp, hostUdpPort\);[ \t]*$", t, re.M)
if not m:
    raise SystemExit("beginPacket not found")
ind = m.group(1)
if "driveHapticIfNeeded();" in t.split("udp.beginPacket(hostIp, hostUdpPort)")[0][-600:]:
    print("已存在调用")
else:
    t = t[:m.start()] + ind + "driveHapticIfNeeded();\n" + t[m.start():]
    p.write_text(t, encoding="utf-8")
    print("patched: 发送报文前调用 driveHapticIfNeeded()")
