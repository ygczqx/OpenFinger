import re
from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 固定本地监听端口
m = re.search(r"^([ \t]*)udp\.begin\(0\);\s*$", t, re.M)
if not m:
    raise SystemExit("udp.begin(0) not found")
indent = m.group(1)
t = t[:m.start()] + indent + "udp.begin(OPENFINGER_UDP_CONTROL_PORT);   // 固定端口，接收 GUI 配置命令" + t[m.end():]
print("patched: udp.begin -> OPENFINGER_UDP_CONTROL_PORT")

# 2) 端口常量
anchor = "uint16_t hostUdpPort = 39001;"
if t.count(anchor) != 1:
    raise SystemExit("port anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + "\n// GUI 通过这个 UDP 端口下发配置命令（与上报端口分开，避免混流）\nstatic const uint16_t OPENFINGER_UDP_CONTROL_PORT = 39002;", 1)

# 3) loop() 里接收命令（用正则匹配 loop 开头）
m2 = re.search(r"void loop\(\) \{\n([ \t]*)pollSerial\(\);\n", t)
if not m2:
    raise SystemExit("loop anchor not found")
ind = m2.group(1)
func = '''// 接收 GUI 通过 UDP 下发的配置命令（与串口命令共用同一套解析）。
static void pollUdpControl() {
  int packetSize = udp.parsePacket();
  if (packetSize <= 0) {
    return;
  }

  char buf[512];
  int len = udp.read(buf, sizeof(buf) - 1);
  if (len <= 0) {
    return;
  }
  buf[len] = 0;

  IPAddress remoteIp = udp.remoteIP();
  uint16_t remotePort = udp.remotePort();

  String line(buf);
  line.trim();
  if (line.length() == 0) {
    return;
  }

  handleSerialLine(line);

  udp.beginPacket(remoteIp, remotePort);
  udp.print("OK ");
  udp.println(statusJson());
  udp.endPacket();
}

void loop() {
''' + ind + "pollSerial();\n" + ind + "pollUdpControl();\n"
t = t[:m2.start()] + func + t[m2.end():]
print("patched: loop() 增加 pollUdpControl()")

p.write_text(t, encoding="utf-8")
