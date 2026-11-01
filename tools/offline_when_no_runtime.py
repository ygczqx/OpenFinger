"""A saved device that is not live must show as offline, not "connected to Wi-Fi"."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")

old = """                var detailMessage = cachedStatus is not null
                    ? BuildDeviceMessage(cachedStatus, wifiConnected, wifiActive)
                    : wifiConnected
                        ? "已连接到 Wi-Fi，等待运行时数据"
                        : usbConnected
                            ? "USB 已连接，可写入配置"
                            : "已记录设备";
"""
new = """                // 只凭"曾经连上过 Wi-Fi"不能算在线：没有实时数据、也没接 USB 就是离线。
                var liveNow = wifiActive || usbConnected;
                var detailMessage = !liveNow
                    ? "设备离线（断电或未连接）"
                    : cachedStatus is not null
                        ? BuildDeviceMessage(cachedStatus, wifiConnected, wifiActive)
                        : wifiConnected
                            ? "已连接到 Wi-Fi，等待运行时数据"
                            : usbConnected
                                ? "USB 已连接，可写入配置"
                                : "已记录设备";
"""
if t.count(old) != 1:
    raise SystemExit(f"detail anchor count={t.count(old)}")
t = t.replace(old, new, 1)

# the same branch's Online flag must follow liveness too
old_online = "                    Online = wifiConnected || wifiActive || usbConnected,\n"
if t.count(old_online) != 1:
    raise SystemExit(f"online anchor count={t.count(old_online)}")
t = t.replace(old_online, "                    Online = wifiActive || usbConnected,\n", 1)

p.write_text(t, encoding="utf-8")
print("saved-device offline display patched")
