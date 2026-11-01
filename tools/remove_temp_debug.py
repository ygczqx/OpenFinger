from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

start = t.find("            // 临时调试：把温度链路写到文件，方便定位")
end = t.find("            if (heartbeat is null)", start)
if start < 0 or end < 0:
    raise SystemExit("找不到调试日志块")
t = t[:start] + t[end:]

# 清掉调试字段
t = t.replace("    private DateTime _lastTempDebugUtc = DateTime.MinValue;\n", "")

p.write_text(t, encoding="utf-8")
print("patched: 移除临时调试日志代码")
