"""Restore the original timing constants (the offline-detection fix stays)."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")

reps = [
    ("    private static readonly TimeSpan DeviceRefreshInterval = TimeSpan.FromMilliseconds(1500);",
     "    private static readonly TimeSpan DeviceRefreshInterval = TimeSpan.FromSeconds(3);"),
    ("    private static readonly TimeSpan RuntimePresentFreshFor = TimeSpan.FromSeconds(2);",
     "    private static readonly TimeSpan RuntimePresentFreshFor = TimeSpan.FromSeconds(5);"),
    ("            && (DateTime.UtcNow - lastSeen) <= TimeSpan.FromMilliseconds(1500);",
     "            && (DateTime.UtcNow - lastSeen) <= TimeSpan.FromSeconds(3);"),
    ("    private static readonly TimeSpan SerialStatusCacheTtl = TimeSpan.FromSeconds(4);",
     "    private static readonly TimeSpan SerialStatusCacheTtl = TimeSpan.FromSeconds(60);"),
    ("    private static readonly TimeSpan SerialProbeInterval = TimeSpan.FromSeconds(3);",
     "    private static readonly TimeSpan SerialProbeInterval = TimeSpan.FromSeconds(20);"),
]
for old, new in reps:
    if t.count(old) != 1:
        raise SystemExit(f"anchor count={t.count(old)}: {old.strip()[:70]!r}")
    t = t.replace(old, new, 1)

# drop the now-stale comment added above SerialProbeInterval
t = t.replace(
    "    // 设备断电要尽快反映到 UI：串口心跳每 3 秒重探一次，缓存 4 秒过期，\n"
    "    // 避免\"Wi-Fi 已连接\"这个旧状态一直把设备 OR 成在线。\n",
    "",
    1,
)

p.write_text(t, encoding="utf-8")
print("timings restored")
