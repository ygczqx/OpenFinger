from pathlib import Path
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
s = b.read_text(encoding="utf-8")
old = '''                        $"rawLen={UdpRuntimeMonitor.LastHeartbeatRaw.Length} " +'''
new = '''                        $"rawLen={UdpRuntimeMonitor.LastHeartbeatRaw.Length} " +
                        $"hasKey={UdpRuntimeMonitor.LastHeartbeatRaw.Contains("chip_temp_c")} " +'''
if s.count(old) != 1:
    raise SystemExit("count=" + str(s.count(old)))
s = s.replace(old, new, 1)
b.write_text(s, encoding="utf-8")
print("patched: 记录是否含关键字")
