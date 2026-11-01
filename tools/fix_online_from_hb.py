from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

old = '''            if (string.IsNullOrWhiteSpace(device.StaIp) && !string.IsNullOrWhiteSpace(heartbeat.StaIp))
            {
                device.StaIp = heartbeat.StaIp!;
            }'''
new = '''            if (string.IsNullOrWhiteSpace(device.StaIp) && !string.IsNullOrWhiteSpace(heartbeat.StaIp))
            {
                device.StaIp = heartbeat.StaIp!;
            }

            // 有心跳就说明 Wi-Fi 在线：把在线状态补上（否则温度会因 Online=false 显示 "--"）
            if (IsSerialStatusWifiConnected(heartbeat) || !string.IsNullOrWhiteSpace(heartbeat.StaIp))
            {
                device.WifiConnected = true;
                device.Online = true;
            }

            if (IsSerialStatusStreaming(heartbeat))
            {
                device.WifiActive = true;
            }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 心跳存在时补充在线状态")
