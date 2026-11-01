from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

old = '''      out += "{\\"ssid\\":\\"" + ssid + "\\",\\"rssi\\":" + String(WiFi.RSSI(i)) +
             ",\\"ch\\":" + String(WiFi.channel(i)) + "}";'''
new = '''      String bssid = WiFi.BSSIDstr(i);
      out += "{\\"ssid\\":\\"" + ssid + "\\",\\"bssid\\":\\"" + bssid + "\\",\\"rssi\\":" + String(WiFi.RSSI(i)) +
             ",\\"ch\\":" + String(WiFi.channel(i)) + ",\\"enc\\":" + String((int)WiFi.encryptionType(i)) + "}";'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: OFSCAN 增加 bssid / enc")
