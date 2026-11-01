from pathlib import Path

# 1) 在 DiscoveryRuntime 里保存最近一条 OFHB 原文
p = Path("src/OpenFinger.Control/Core/DiscoveryRuntime.cs")
t = p.read_text(encoding="utf-8")
old = "    public event Action<string, SerialStatusDto>? HeartbeatReceived;"
new = """    public event Action<string, SerialStatusDto>? HeartbeatReceived;

    /// <summary>最近一条 OFHB 原文（调试用）。</summary>
    public static string LastHeartbeatRaw { get; private set; } = string.Empty;"""
if t.count(old) != 1:
    raise SystemExit("event count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old2 = "            HeartbeatReceived?.Invoke(sourceIp, heartbeat);"
new2 = """            LastHeartbeatRaw = text;
            HeartbeatReceived?.Invoke(sourceIp, heartbeat);"""
if t.count(old2) != 1:
    raise SystemExit("invoke count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: 记录最近 OFHB 原文")

# 2) 后端日志里带上原文尾部
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
s = b.read_text(encoding="utf-8")
old3 = '''                        $"devTemp={device.ChipTempC} online={device.Online} wifiConn={device.WifiConnected}{Environment.NewLine}");'''
new3 = '''                        $"devTemp={device.ChipTempC} online={device.Online} wifiConn={device.WifiConnected} " +
                        $"rawLen={UdpRuntimeMonitor.LastHeartbeatRaw.Length} " +
                        $"rawTail={(UdpRuntimeMonitor.LastHeartbeatRaw.Length > 150 ? UdpRuntimeMonitor.LastHeartbeatRaw[^150..] : UdpRuntimeMonitor.LastHeartbeatRaw)}{Environment.NewLine}");'''
if s.count(old3) != 1:
    raise SystemExit("log count=" + str(s.count(old3)))
s = s.replace(old3, new3, 1)
b.write_text(s, encoding="utf-8")
print("patched: 日志带原文尾部")
