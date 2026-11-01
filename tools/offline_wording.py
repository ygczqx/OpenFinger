from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 设备页 Wi-Fi 状态：不再区分"已连接"，只要没有实时数据就是离线
rep('WifiStatus = device.WifiActive ? "Wi-Fi 在线" : device.WifiConnected ? "Wi-Fi 已连接" : "Wi-Fi 未连接",',
    'WifiStatus = device.WifiActive ? "Wi-Fi 在线" : "Wi-Fi 离线",',
    "wifi-status")

# 2) 首页单只手的连接徽章：离线时显示"连接断开"
rep('''        var connection = device.Online && device.WifiStatus.Contains("在线", StringComparison.OrdinalIgnoreCase)
            ? new StatusBadge("实时在线", UiTone.Success)
            : IsDeviceConnected(device)
                ? new StatusBadge("已连接", UiTone.Info)
                : new StatusBadge("离线", UiTone.Neutral);''',
    '''        // 连接状态只看"有没有实时数据"：离线就是"连接断开"，不再用陈旧记录说"已连接"。
        var connection = device.Online && device.WifiStatus.Contains("在线", StringComparison.OrdinalIgnoreCase)
            ? new StatusBadge("实时在线", UiTone.Success)
            : device.Online
                ? new StatusBadge("已连接", UiTone.Info)
                : new StatusBadge("连接断开", UiTone.Warning);''',
    "home-connection-badge")

# 3) 首页整体设备通信徽章
rep('''        var deviceCommBadge = anyOnline
            ? new StatusBadge("实时在线", UiTone.Success)
            : anyConnected
                ? new StatusBadge("已连接", UiTone.Info)
                : new StatusBadge("未检测到设备", UiTone.Neutral);''',
    '''        var deviceCommBadge = anyOnline
            ? new StatusBadge("实时在线", UiTone.Success)
            : anyConnected
                ? new StatusBadge("连接断开", UiTone.Warning)
                : new StatusBadge("未检测到设备", UiTone.Neutral);''',
    "home-comm-badge")

# 4) 状态兜底链里的文案
rep('''        if (device.WifiConnected)
        {
            return "Wi-Fi 已连接";
        }''',
    '''        if (device.WifiConnected)
        {
            return "Wi-Fi 离线";
        }''',
    "fallback-text")

p.write_text(t, encoding="utf-8")
print("done")
