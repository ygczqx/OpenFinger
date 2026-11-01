from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "bool hostActive = false;"
new = "bool hostActive = true;   // 开机先按“在线”跑，15 秒没收到 GUI 包再转待机"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old2 = '''  udp.begin(OPENFINGER_UDP_CONTROL_PORT);   // 固定端口，接收 GUI 配置命令'''
new2 = '''  udp.begin(OPENFINGER_UDP_CONTROL_PORT);   // 固定端口，接收 GUI 配置命令
  lastHostUdpMs = millis();                 // 开机即开始计时，15 秒无 GUI 包则待机'''
if t.count(old2) != 1:
    raise SystemExit("setup count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: 开机默认在线 + 计时起点")
