from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

old = '''            var heartbeat = GetRecentHeartbeatStatus(device.Mac, device.DisplayName, device.StaIp, nowUtc);
            if (heartbeat is null)
            {
                continue;
            }'''
new = '''            var heartbeat = GetRecentHeartbeatStatus(device.Mac, device.DisplayName, device.StaIp, nowUtc);

            // 临时调试：把温度链路写到文件，方便定位
            try
            {
                var logPath = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "OpenFinger", "temp-debug.log");
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(logPath)!);
                if ((nowUtc - _lastTempDebugUtc).TotalSeconds >= 3)
                {
                    _lastTempDebugUtc = nowUtc;
                    System.IO.File.AppendAllText(logPath,
                        $"{nowUtc:HH:mm:ss} name={device.DisplayName} mac={device.Mac} ip={device.StaIp} " +
                        $"heartbeat={(heartbeat is null ? "null" : "ok")} " +
                        $"hbTemp={heartbeat?.ChipTempC} hbIp={heartbeat?.StaIp} " +
                        $"devTemp={device.ChipTempC} online={device.Online} wifiConn={device.WifiConnected}{Environment.NewLine}");
                }
            }
            catch
            {
            }

            if (heartbeat is null)
            {
                continue;
            }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 调试时间戳字段
old2 = "    private int _lastChipTempOverall = int.MinValue;"
new2 = "    private int _lastChipTempOverall = int.MinValue;\n    private DateTime _lastTempDebugUtc = DateTime.MinValue;"
if t.count(old2) != 1:
    raise SystemExit("field count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: 温度调试日志")
