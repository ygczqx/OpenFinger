from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 重连前先硬复位 Wi-Fi 栈，避免状态机卡死（连续超时时很有效）
rep('''    setStatus("connecting", "Reconnecting to " + lastSsid);''',
'''    // 连续失败后状态机可能卡住：先关射频、重新进入 STA 模式再连
    if (wifiRetryCount >= 2) {
      WiFi.disconnect(true, false);
      delay(120);
      WiFi.mode(WIFI_STA);
      WiFi.setSleep(false);
    }

    setStatus("connecting", "Reconnecting to " + lastSsid);''',
    "硬复位重连")

p.write_text(t, encoding="utf-8")
print("done")
