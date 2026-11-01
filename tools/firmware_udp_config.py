from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# 1) 固定本地监听端口（原来是 0=随机，收不到主动发来的命令）
old = "      udp.begin(0);"
new = "      udp.begin(OPENFINGER_UDP_CONTROL_PORT);   // 固定端口，接收 GUI 发来的配置命令"
if t.count(old) != 1:
    raise SystemExit("begin count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 2) 端口常量
anchor = "uint16_t hostUdpPort = 39001;"
if t.count(anchor) != 1:
    raise SystemExit("port anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + "\n// GUI 通过这个 UDP 端口下发配置命令（与上报端口分开，避免混流）\nstatic const uint16_t OPENFINGER_UDP_CONTROL_PORT = 39002;", 1)

# 3) loop() 里接收命令
old_loop = "void loop() {\n  pollSerial();\n"
new_loop = '''// 接收 GUI 通过 UDP 下发的配置命令（与串口命令同一套解析逻辑）。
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
  udp.print(line.substring(0, line.indexOf(' ') > 0 ? line.indexOf(' ') : line.length()));
  udp.print(" ");
  udp.println(statusJson());
  udp.endPacket();
}

void loop() {
  pollSerial();
  pollUdpControl();
'''
if t.count(old_loop) != 1:
    raise SystemExit("loop count=" + str(t.count(old_loop)))
t = t.replace(old_loop, new_loop, 1)

p.write_text(t, encoding="utf-8")
print("patched: 固件新增 UDP 配置通道 (端口 39002)")
