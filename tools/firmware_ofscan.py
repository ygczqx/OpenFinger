import re
from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) OFSTATUS 里带上 RSSI
rep('  json += ",\\"wifi_connected\\":" + String(WiFi.status() == WL_CONNECTED ? "true" : "false");',
    '  json += ",\\"wifi_connected\\":" + String(WiFi.status() == WL_CONNECTED ? "true" : "false");\n'
    '  json += ",\\"wifi_rssi\\":" + String(WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : 0);',
    "statusJson wifi_rssi")

# 2) 处理 OFSCAN 命令（放在 OFPROV 之前）
anchor = '  if (line.startsWith("OFPROV ")) {'
if t.count(anchor) != 1:
    raise SystemExit("OFPROV anchor not found")

scan_handler = '''  if (line.startsWith("OFSCAN")) {
    // 扫描附近 Wi-Fi，打印 SSID / RSSI / 信道，用于判断"连不上"是不是信号问题
    const int16_t found = WiFi.scanNetworks();
    String out = "OFSCAN {\\"count\\":" + String(found) + ",\\"nets\\":[";
    for (int16_t i = 0; i < found; i++) {
      if (i > 0) out += ",";
      String ssid = WiFi.SSID(i);
      ssid.replace("\\\\", "\\\\\\\\");
      ssid.replace("\\"", "\\\\\\"");
      out += "{\\"ssid\\":\\"" + ssid + "\\",\\"rssi\\":" + String(WiFi.RSSI(i)) +
             ",\\"ch\\":" + String(WiFi.channel(i)) + "}";
    }
    out += "]}";
    Serial.println(out);
    setStatus(lastState, "Scan done: " + String(found) + " networks");
    return;
  }

'''

t = t.replace(anchor, scan_handler + anchor, 1)
print("patched: OFSCAN handler")

p.write_text(t, encoding="utf-8")
print("done")
