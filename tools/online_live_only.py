from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

old = '''                // 只凭"曾经连上过 Wi-Fi"不能算在线：没有实时数据、也没接 USB 就是离线。
                var liveNow = wifiActive || usbConnected;
'''
new = '''                // 只凭"曾经连上过 Wi-Fi"或"USB 还在枚举"都不能算在线：
                // 判据统一为"有没有实时数据"，这样断电后首页和设备页显示一致。
                var liveNow = wifiActive;
'''
if t.count(old) != 1:
    raise SystemExit("liveNow count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old2 = "                    Online = wifiActive || usbConnected,\n"
if t.count(old2) != 1:
    raise SystemExit("online count=" + str(t.count(old2)))
t = t.replace(old2, "                    Online = wifiActive,\n", 1)

p.write_text(t, encoding="utf-8")
print("patched: Online/liveNow = wifiActive only")
