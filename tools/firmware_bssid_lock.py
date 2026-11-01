from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) BSSID 存储 + 解析工具
rep('''String lastSsid;
String lastPassword;''',
'''String lastSsid;
String lastPassword;

// 可选：锁定某个 BSSID（同名 SSID 时强制连指定的那台 AP）
uint8_t lockedBssid[6] = {0, 0, 0, 0, 0, 0};
bool lockedBssidSet = false;

static bool parseBssid(const String& text, uint8_t out[6]) {
  int values[6];
  int count = 0;
  const char* s = text.c_str();
  char* end = nullptr;
  for (int i = 0; i < 6; i++) {
    long v = strtol(s, &end, 16);
    if (end == s) {
      return false;
    }
    values[count++] = (int)v;
    s = end;
    if (*s == ':' || *s == '-') {
      s++;
    }
  }
  if (count != 6) {
    return false;
  }
  for (int i = 0; i < 6; i++) {
    out[i] = (uint8_t)(values[i] & 0xFF);
  }
  return true;
}''',
    "BSSID 解析")

# 2) startWifiConnect 使用锁定 BSSID
rep('''  setStatus("connecting", "Connecting to " + pendingSSID);
  WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str());''',
'''  setStatus("connecting", "Connecting to " + pendingSSID);
  if (lockedBssidSet) {
    // 锁定 BSSID：同名 SSID 环境下强制连指定那台，避免抽到弱 AP
    WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str(), 0, lockedBssid, true);
  } else {
    WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str());
  }''',
    "startWifiConnect")

# 3) 重连时也用锁定 BSSID
rep('''    setStatus("connecting", "Reconnecting to " + lastSsid);
    WiFi.begin(lastSsid.c_str(), lastPassword.c_str());''',
'''    setStatus("connecting", "Reconnecting to " + lastSsid);
    if (lockedBssidSet) {
      WiFi.begin(lastSsid.c_str(), lastPassword.c_str(), 0, lockedBssid, true);
    } else {
      WiFi.begin(lastSsid.c_str(), lastPassword.c_str());
    }''',
    "重连")

# 4) OFPROV 支持 bssid= 参数
rep('''  String password = getParam(query, "password");''',
'''  String password = getParam(query, "password");
  String bssidText = getParam(query, "bssid");''',
    "OFPROV 解析 bssid")

rep('''  prefs.putString("ssid", ssid);''',
'''  if (bssidText.length() > 0) {
    if (parseBssid(bssidText, lockedBssid)) {
      lockedBssidSet = true;
    } else {
      lockedBssidSet = false;
      memset(lockedBssid, 0, sizeof(lockedBssid));
    }
  }

  prefs.putString("ssid", ssid);''',
    "OFPROV 应用 bssid")

# 5) 状态里回显锁定的 BSSID，方便确认
rep('''  json += ",\\"wifi_rssi\\":" + String(WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : 0);''',
'''  json += ",\\"wifi_rssi\\":" + String(WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : 0);
  json += ",\\"wifi_bssid_locked\\":" + String(lockedBssidSet ? "true" : "false");''',
    "状态回显")

p.write_text(t, encoding="utf-8")
print("done")
