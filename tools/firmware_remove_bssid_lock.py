from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("removed:", label)


# 1) 变量 + 解析函数
rep('''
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
}''', "", "BSSID 变量与解析函数")

# 2) startWifiConnect 分支
rep('''  if (lockedBssidSet) {
    // 锁定 BSSID：同名 SSID 环境下强制连指定那台，避免抽到弱 AP
    WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str(), 0, lockedBssid, true);
  } else {
    WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str());
  }''',
    "  WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str());",
    "startWifiConnect")

# 3) 重连分支
rep('''    if (lockedBssidSet) {
      WiFi.begin(lastSsid.c_str(), lastPassword.c_str(), 0, lockedBssid, true);
    } else {
      WiFi.begin(lastSsid.c_str(), lastPassword.c_str());
    }''',
    "    WiFi.begin(lastSsid.c_str(), lastPassword.c_str());",
    "重连")

# 4) OFPROV 参数
rep('''  String bssidText = getParam(query, "bssid");
''', "", "OFPROV bssid 参数")

rep('''  if (bssidText.length() > 0) {
    if (parseBssid(bssidText, lockedBssid)) {
      lockedBssidSet = true;
    } else {
      lockedBssidSet = false;
      memset(lockedBssid, 0, sizeof(lockedBssid));
    }
  }

''', "", "OFPROV bssid 应用")

# 5) 状态字段
rep('''
  json += ",\\"wifi_bssid_locked\\":" + String(lockedBssidSet ? "true" : "false");''', "", "状态字段")

p.write_text(t, encoding="utf-8")

leftover = t.count("lockedBssid") + t.count("parseBssid")
print("残留 bssid 锁定代码:", leftover)
