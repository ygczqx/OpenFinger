from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

# pollImu 移到 WiFi 判断之外，离线也采样（便于串口调试）
old = '''  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
    sendAdcFrame();
    pollImu();
  } else if (!identifyActive) {'''
new = '''  pollImu();

  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
    sendAdcFrame();
  } else if (!identifyActive) {'''
if t.count(old) != 1:
    raise SystemExit("loop anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: pollImu 移到 WiFi 判断之外")
